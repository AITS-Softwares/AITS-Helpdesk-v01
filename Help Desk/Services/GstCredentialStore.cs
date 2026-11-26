using Microsoft.AspNetCore.DataProtection;

namespace Help_Desk.Services;

public sealed class GstCredentialStore(IDataProtectionProvider provider, IWebHostEnvironment environment)
{
    private string CredentialPath(string name) => Path.Combine(environment.ContentRootPath, "App_Data", "ApiSettings", "Gst", $"gst-{name}.protected");
    private IDataProtector Protector(string name) => provider.CreateProtector(name == "api-key" ? "AitsHelpDesk.GstApiKey.v1" : "AitsHelpDesk.GstSecretKey.v1");

    public void SaveApiKey(string apiKey) => Save("api-key", apiKey);
    public void SaveSecretKey(string secretKey) => Save("secret-key", secretKey);

    private void Save(string name, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new InvalidOperationException("A GST credential is required.");
        var path = CredentialPath(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, Protector(name).Protect(value.Trim()));
        File.Move(temporary, path, true);
    }

    private string? Read(string name)
    {
        var path = CredentialPath(name);
        return File.Exists(path) ? Protector(name).Unprotect(File.ReadAllText(path)) : null;
    }
    public string? ReadApiKey() => Read("api-key");
    public string? ReadSecretKey() => Read("secret-key");
}
