using Help_Desk.Models;
using Help_Desk.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Help_Desk.Controllers;

[Authorize(Roles = "Admin")]
public sealed class GstSettingsController(IConfiguration configuration, GstSettingsStore store, GstCredentialStore credentials) : Controller
{
    [HttpGet]
    public IActionResult Index()
    {
        var model = new GstSettingsViewModel {
            BaseUrl = configuration["GstLookup:BaseUrl"] ?? GetBaseUrl(configuration["GstLookup:ApiUrl"])
        };
        try {
            model.HasApiKey = !string.IsNullOrWhiteSpace(configuration["GstLookup:ApiKey"] ?? credentials.ReadApiKey());
            model.HasSecretKey = !string.IsNullOrWhiteSpace(configuration["GstLookup:SecretKey"] ?? credentials.ReadSecretKey());
        }
        catch (System.Security.Cryptography.CryptographicException) { model.HasApiKey = false; }
        return View(model);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public IActionResult Index([Bind("BaseUrl,ApiKey,SecretKey")] GstSettingsViewModel model)
    {
        model.BaseUrl = model.BaseUrl?.Trim().TrimEnd('/') ?? "";
        try {
            model.HasApiKey = !string.IsNullOrWhiteSpace(configuration["GstLookup:ApiKey"] ?? credentials.ReadApiKey());
            model.HasSecretKey = !string.IsNullOrWhiteSpace(configuration["GstLookup:SecretKey"] ?? credentials.ReadSecretKey());
        } catch (System.Security.Cryptography.CryptographicException) { model.HasApiKey = model.HasSecretKey = false; }
        if (!Uri.TryCreate(model.BaseUrl, UriKind.Absolute, out var apiUri)
            || (apiUri.Scheme != Uri.UriSchemeHttps && apiUri.Scheme != Uri.UriSchemeHttp))
            ModelState.AddModelError(nameof(model.BaseUrl), "Enter a full http or https base URL.");
        if (!model.HasApiKey && string.IsNullOrWhiteSpace(model.ApiKey))
            ModelState.AddModelError(nameof(model.ApiKey), "Enter the API key to connect the GST lookup service.");
        if (ModelState.IsValid) {
            try {
                store.Save(model);
                TempData["Message"] = "GST settings saved. API credentials are stored protected on this server.";
                return RedirectToAction(nameof(Index));
            } catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException) {
                ModelState.AddModelError("", "GST settings could not be saved. Check application storage access and try again.");
            }
        }
        var errors = ModelState[nameof(model.ApiKey)]?.Errors.Select(error => error.ErrorMessage).ToList() ?? [];
        var secretErrors = ModelState[nameof(model.SecretKey)]?.Errors.Select(error => error.ErrorMessage).ToList() ?? [];
        model.ApiKey = null;
        model.SecretKey = null;
        ModelState.Remove(nameof(model.ApiKey)); ModelState.Remove(nameof(model.SecretKey));
        foreach (var error in errors) ModelState.AddModelError(nameof(model.ApiKey), error);
        foreach (var error in secretErrors) ModelState.AddModelError(nameof(model.SecretKey), error);
        return View(model);
    }
     
    private static string GetBaseUrl(string? apiUrl)
    {
        if (!string.IsNullOrWhiteSpace(apiUrl) && Uri.TryCreate(apiUrl.Replace("{gstin}", "sample", StringComparison.OrdinalIgnoreCase), UriKind.Absolute, out var oldUrl))
            return oldUrl.GetLeftPart(UriPartial.Authority);
        return "https://vcipl.frappe.cloud";
    }
}
