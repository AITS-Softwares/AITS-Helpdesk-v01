using Microsoft.AspNetCore.DataProtection;

namespace Help_Desk.Services;

public class EmailCredentialStore(IDataProtectionProvider provider, IWebHostEnvironment environment)
{
    private string CredentialPath => Path.Combine(environment.ContentRootPath, "App_Data", "Security", "Email", "smtp-password.protected");
    private IDataProtector Protector => provider.CreateProtector("AitsHelpDesk.SmtpPassword.v1");

    public string ProtectOutlookSecret(string tenantId, string clientId, string secret) =>
        OutlookProtector(tenantId, clientId).Protect(secret);

    public string? ReadOutlookSecret(TicketEmailOptions settings)
    {
        if (string.IsNullOrWhiteSpace(settings.ProtectedClientSecret)
            || !Guid.TryParse(settings.TenantId, out var tenantId)
            || !Guid.TryParse(settings.ClientId, out var clientId))
            return null;

        return OutlookProtector(tenantId.ToString(), clientId.ToString()).Unprotect(settings.ProtectedClientSecret);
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
