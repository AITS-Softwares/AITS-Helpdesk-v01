using System.Security.Cryptography;
using Help_Desk.Models;
using Help_Desk.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Help_Desk.Controllers;

[Authorize(Roles = "Admin")]
public class EmailSettingsController(IOptionsMonitor<TicketEmailOptions> options, EmailSettingsStore store,
    EmailCredentialStore credentials, ILogger<EmailSettingsController> logger) : Controller
{
    [HttpGet]
    public IActionResult Index(string? provider)
    {
        var active = options.CurrentValue;
        var activeProvider = active.IsOutlook ? "Outlook" : "Gmail";
        provider = provider is "Gmail" or "Outlook" ? provider : activeProvider;
        var settings = provider == activeProvider ? active : store.ReadProfile(provider);
        var model = new EmailSettingsViewModel {
            Provider = provider, Enabled = settings.Enabled, IncomingEnabled = settings.IncomingEnabled,
            Host = settings.Host, Port = settings.Port, IncomingHost = settings.IncomingHost, IncomingPort = settings.IncomingPort,
            SupportAddress = string.IsNullOrWhiteSpace(settings.SupportAddress) ? settings.FromAddress : settings.SupportAddress,
            UserName = settings.UserName, FromAddress = settings.FromAddress, FromName = settings.FromName,
            PublicBaseUrl = settings.PublicBaseUrl, HasPassword = provider == "Gmail" && HasPassword(),
            TenantId = settings.TenantId, ClientId = settings.ClientId,
            FetchIntervalSeconds = Math.Clamp(settings.FetchIntervalSeconds, 5, 3600),
            HasClientSecret = provider == "Outlook" && HasOutlookSecret(settings, settings.TenantId, settings.ClientId)
        };
        if (model.IsOutlook) ApplyOutlookServers(model);
        return View(model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public IActionResult Index([Bind("Provider,Enabled,Host,Port,IncomingEnabled,IncomingHost,IncomingPort,SupportAddress,UserName,FromAddress,FromName,Password,PublicBaseUrl,TenantId,ClientId,ClientSecret,FetchIntervalSeconds")] EmailSettingsViewModel model)
    {
        if (model.Provider is not ("Gmail" or "Outlook")) return BadRequest();

        model.UserName = model.UserName?.Trim() ?? "";
        model.Password = string.IsNullOrWhiteSpace(model.Password) ? null : model.Password;
        model.ClientSecret = string.IsNullOrWhiteSpace(model.ClientSecret) ? null : model.ClientSecret.Trim();
        model.PublicBaseUrl = model.PublicBaseUrl?.Trim();

        if (model.IsOutlook) {
            ApplyOutlookServers(model);
            model.FromAddress = model.UserName;
            model.SupportAddress = model.UserName;
            model.Password = null;
            foreach (var key in new[] { nameof(model.Host), nameof(model.Port), nameof(model.IncomingHost), nameof(model.IncomingPort), nameof(model.FromAddress), nameof(model.SupportAddress), nameof(model.Password) })
                ModelState.Remove(key);

            var saved = options.CurrentValue.IsOutlook ? options.CurrentValue : store.ReadProfile("Outlook");
            model.TenantId = ValidateId(model.TenantId, nameof(model.TenantId), "Directory (tenant) ID");
            model.ClientId = ValidateId(model.ClientId, nameof(model.ClientId), "Application (client) ID");
            model.HasClientSecret = HasOutlookSecret(saved, model.TenantId, model.ClientId);
            if (model.ClientSecret is null && !model.HasClientSecret)
                ModelState.AddModelError(nameof(model.ClientSecret), "Enter the Outlook client secret value.");
        } else {
            model.TenantId = model.ClientId = model.ClientSecret = null;
            ModelState.Remove(nameof(model.TenantId));
            ModelState.Remove(nameof(model.ClientId));
            ModelState.Remove(nameof(model.ClientSecret));
            model.Host = model.Host?.Trim() ?? "";
            model.IncomingHost = model.IncomingHost?.Trim() ?? "";
            model.FromAddress = model.FromAddress?.Trim() ?? "";
            model.SupportAddress = string.IsNullOrWhiteSpace(model.SupportAddress) ? model.FromAddress : model.SupportAddress.Trim();
            model.HasPassword = HasPassword();

            if (Uri.CheckHostName(model.Host) == UriHostNameType.Unknown)
                ModelState.AddModelError(nameof(model.Host), "Enter an SMTP hostname, such as smtp.gmail.com.");
            if (model.IncomingEnabled && Uri.CheckHostName(model.IncomingHost) == UriHostNameType.Unknown)
                ModelState.AddModelError(nameof(model.IncomingHost), "Enter an IMAP hostname, such as imap.gmail.com.");
            if (string.IsNullOrWhiteSpace(model.FromAddress))
                ModelState.AddModelError(nameof(model.FromAddress), "Enter a sender email address.");
            if (model.Host.Equals("smtp.gmail.com", StringComparison.OrdinalIgnoreCase) && model.Password is not null)
                model.Password = string.Concat(model.Password.Where(c => !char.IsWhiteSpace(c)));
            if ((model.Enabled || model.IncomingEnabled) && !model.HasPassword && model.Password is null)
                ModelState.AddModelError(nameof(model.Password), "Enter a mailbox app password before enabling email.");
            if (model.Password is not null && !string.IsNullOrEmpty(options.CurrentValue.Password))
                ModelState.AddModelError(nameof(model.Password), "The SMTP password is managed by environment configuration. Update it there before using this password field.");
        }

        if (!string.IsNullOrWhiteSpace(model.PublicBaseUrl) && (!Uri.TryCreate(model.PublicBaseUrl, UriKind.Absolute, out var url)
            || (url.Scheme != "https" && url.Scheme != "http") || !string.IsNullOrEmpty(url.UserInfo) || !string.IsNullOrEmpty(url.Query) || !string.IsNullOrEmpty(url.Fragment)))
            ModelState.AddModelError(nameof(model.PublicBaseUrl), "Enter a full http or https helpdesk URL without credentials, query parameters or fragments.");

        if (ModelState.IsValid) {
            try {
                store.Save(model);
                TempData["Message"] = $"{model.Provider} email settings saved.";
                return RedirectToAction(nameof(Index), new { provider = model.Provider });
            } catch (InvalidOperationException) {
                ModelState.AddModelError("", "The email settings could not be saved. Re-enter the mailbox credential and try again.");
            } catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException or System.Text.Json.JsonException) {
                ModelState.AddModelError("", "Settings could not be saved. Check application storage access and try again.");
            }
        }

        model.Password = model.ClientSecret = null;
        foreach (var key in new[] { nameof(model.Password), nameof(model.ClientSecret) }) {
            var errors = ModelState[key]?.Errors.Select(error => error.ErrorMessage).ToList() ?? [];
            ModelState.Remove(key);
            foreach (var error in errors)
                ModelState.AddModelError("", error);
        }
        return View(model);
    }

    private string? ValidateId(string? value, string key, string label)
    {
        if (Guid.TryParse(value, out var id) && id != Guid.Empty) return id.ToString();
        ModelState.AddModelError(key, $"Enter a valid Microsoft Entra {label}.");
        return null;
    }

    private bool HasPassword()
    {
        try { return !string.IsNullOrWhiteSpace(options.CurrentValue.Password ?? credentials.Read()); }
        catch (CryptographicException) { return false; }
    }

    private bool HasOutlookSecret(TicketEmailOptions settings, string? tenantId, string? clientId)
    {
        if (!Guid.TryParse(tenantId, out var tenant) || !Guid.TryParse(settings.TenantId, out var savedTenant) || tenant != savedTenant
            || !Guid.TryParse(clientId, out var client) || !Guid.TryParse(settings.ClientId, out var savedClient) || client != savedClient)
            return false;

        try { return !string.IsNullOrWhiteSpace(credentials.ReadOutlookSecret(settings)); }
        catch (Exception error) when (error is CryptographicException or IOException or UnauthorizedAccessException) {
            logger.LogWarning("Saved Outlook credential could not be read ({ErrorType}). Check the Outlook key folder and its permissions.", error.GetType().Name);
            ViewData["OutlookCredentialWarning"] = "The saved Outlook secret could not be read. Check access to the Outlook encryption-key folder. If the original keys are unavailable, enter the secret value once and save it again on this server.";
            return false;
        }
    }

    private static void ApplyOutlookServers(EmailSettingsViewModel model)
    {
        model.Host = EmailSettingsViewModel.OutlookSmtpHost;
        model.Port = 587;
        model.IncomingHost = EmailSettingsViewModel.OutlookImapHost;
        model.IncomingPort = 993;
    }
}
