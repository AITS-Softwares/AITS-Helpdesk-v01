using Microsoft.AspNetCore.DataProtection;
using System.Security.Cryptography;

namespace Help_Desk.Services;

public class EmailCredentialStore(IDataProtectionProvider provider, IWebHostEnvironment environment,
    OutlookSecretProtection outlookProtection)
{
    private string CredentialPath => Path.Combine(environment.ContentRootPath, "App_Data", "Security", "Email", "smtp-password.protected");
    private IDataProtector Protector => provider.CreateProtector("AitsHelpDesk.SmtpPassword.v1");

    public string ProtectOutlookSecret(string tenantId, string clientId, string secret) =>
        outlookProtection.CreateProtector(Guid.Parse(tenantId).ToString(), Guid.Parse(clientId).ToString()).Protect(secret);

    public string? ReadOutlookSecret(TicketEmailOptions settings)
    {
        if (string.IsNullOrWhiteSpace(settings.ProtectedClientSecret)
            || !Guid.TryParse(settings.TenantId, out var tenantId)
            || !Guid.TryParse(settings.ClientId, out var clientId))
            return null;

        try {
            return outlookProtection.CreateProtector(tenantId.ToString(), clientId.ToString()).Unprotect(settings.ProtectedClientSecret);
        }
        catch (CryptographicException) {
            // Keep previously saved credentials readable while their original host keys exist.
            // EmailSettingsStore migrates them to persistent storage on the next settings save.
            return OutlookProtector(tenantId.ToString(), clientId.ToString()).Unprotect(settings.ProtectedClientSecret);
        }
    }

    private IDataProtector OutlookProtector(string tenantId, string clientId) =>
        provider.CreateProtector("AitsHelpDesk.OutlookClientSecret.v1", tenantId, clientId);

    public void Save(string password)
    {
        if (string.IsNullOrWhiteSpace(password)) throw new InvalidOperationException("An SMTP password is required.");
        Directory.CreateDirectory(Path.GetDirectoryName(CredentialPath)!);
        var temporary = CredentialPath + ".tmp";
        File.WriteAllText(temporary, Protector.Protect(password));
        File.Move(temporary, CredentialPath, true);
    }

    public string? Read() => File.Exists(CredentialPath) ? Protector.Unprotect(File.ReadAllText(CredentialPath)) : null;
}
