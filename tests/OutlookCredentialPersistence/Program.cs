using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Help_Desk.Controllers;
using Help_Desk.Models;
using Help_Desk.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

if (!OperatingSystem.IsWindows()) {
    Console.WriteLine("These checks require Windows DPAPI.");
    return;
}

const string tenant = "11111111-1111-1111-1111-111111111111";
const string client = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";
const string secret = "test-only-Outlook-value";
var checks = 0;
void Check(bool result, string message) {
    if (!result) throw new InvalidOperationException("FAILED: " + message);
    checks++;
    Console.WriteLine("PASS: " + message);
}
void Fails<T>(Action action, string message) where T : Exception {
    try { action(); }
    catch (T) { Check(true, message); return; }
    throw new InvalidOperationException("FAILED: " + message);
}

EmailSettingsViewModel Outlook(string? value = null) => new() {
    Provider = "Outlook", TenantId = tenant, ClientId = client, ClientSecret = value,
    UserName = "support@example.test", FromAddress = "support@example.test",
    SupportAddress = "support@example.test", Host = "smtp.office365.com", Port = 587,
    IncomingHost = "outlook.office365.com", IncomingPort = 993,
    Enabled = true, IncomingEnabled = true
};
ConfigurationManager Config(string app, string? keys = null) {
    var config = new ConfigurationManager();
    config.SetBasePath(app);
    config.AddJsonFile("App_Data/AppSettings/email.local.json", optional: true);
    if (keys is not null)
        config.AddInMemoryCollection(new Dictionary<string, string?> { ["CredentialProtection:KeyDirectory"] = keys });
    return config;
}
EmailCredentialStore Credentials(TestEnvironment environment, IConfiguration config, IDataProtectionProvider legacy) =>
    new(legacy, environment, new OutlookSecretProtection(environment, config, NullLogger<OutlookSecretProtection>.Instance));
TicketEmailOptions ReadSettings(string path) => JsonNode.Parse(File.ReadAllText(path))!["Email"]!.Deserialize<TicketEmailOptions>()!;

// Run a second OS process to verify that no in-memory key or cached token is needed.
if (args.Length == 2 && args[0] == "read") {
    var environment = new TestEnvironment(args[1]);
    using var config = Config(environment.ContentRootPath);
    var credentials = Credentials(environment, config, new EphemeralDataProtectionProvider());
    Check(credentials.ReadOutlookSecret(ReadSettings(Path.Combine(args[1], "App_Data", "AppSettings", "email.local.json"))) == secret,
        "secret readable in a fresh process with a different legacy provider");
    return;
}

var testParent = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "tmp"));
var root = Path.Combine(testParent, "outlook-keys-check-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try {
    var app = Path.Combine(root, "app");
    Directory.CreateDirectory(app);
    var environment = new TestEnvironment(app);
    using var config = Config(app);
    var legacy = new EphemeralDataProtectionProvider();
    var credentials = Credentials(environment, config, legacy);
    var store = new EmailSettingsStore(environment, config, credentials);
    var path = Path.Combine(app, "App_Data", "AppSettings", "email.local.json");

    store.Save(Outlook(secret));
    var saved = ReadSettings(path);
    Check(saved.ProtectedClientSecret != secret && !File.ReadAllText(path).Contains(secret), "settings contain ciphertext only");
    Check(credentials.ReadOutlookSecret(saved) == secret, "new Outlook credential is readable");
    var keys = Path.Combine(app, "App_Data", "Security", "OutlookKeys");
    Check(Directory.GetFiles(keys, "key-*.xml").Length > 0, "keys persisted under App_Data");
    Check(Directory.GetFiles(keys, "key-*.xml").All(file => XDocument.Load(file).Descendants().Any(element =>
        element.Name.LocalName == "encryptedSecret" && (element.Attribute("decryptorType")?.Value.Contains("DpapiXmlDecryptor") ?? false))),
        "persisted keys encrypted using Windows DPAPI");
    var restarted = Credentials(environment, config, new EphemeralDataProtectionProvider());
    Check(restarted.ReadOutlookSecret(saved) == secret, "new provider instance reads existing secret");

    var process = new ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
    process.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
    process.ArgumentList.Add("read"); process.ArgumentList.Add(app);
    using (var child = Process.Start(process)!) {
        var stdout = child.StandardOutput.ReadToEnd();
        var stderr = child.StandardError.ReadToEnd();
        child.WaitForExit();
        Check(child.ExitCode == 0, "fresh OS process reads persisted credential");
    }

    var moved = Path.Combine(root, "moved-app"); Directory.CreateDirectory(moved);
    using (var movedConfig = Config(moved, keys)) {
        var movedCredentials = Credentials(new TestEnvironment(moved), movedConfig, new EphemeralDataProtectionProvider());
        Check(movedCredentials.ReadOutlookSecret(saved) == secret, "stable application name supports changed content root with retained key directory");
    }
    var uppercase = credentials.ProtectOutlookSecret(tenant.ToUpperInvariant(), client.ToUpperInvariant(), secret);
    Check(credentials.ReadOutlookSecret(new() { TenantId = tenant, ClientId = client, ProtectedClientSecret = uppercase }) == secret,
        "GUID casing normalized before protection");
    Check(credentials.ReadOutlookSecret(new()) is null, "missing credential returns null");
    Fails<CryptographicException>(() => credentials.ReadOutlookSecret(new() {
        TenantId = Guid.NewGuid().ToString(), ClientId = client, ProtectedClientSecret = saved.ProtectedClientSecret
    }), "changed tenant cannot read another tenant's saved secret");

    store.Save(Outlook());
    Check(restarted.ReadOutlookSecret(ReadSettings(path)) == secret, "blank field keeps the saved secret on settings save");
    var gmail = new EmailSettingsViewModel { Provider = "Gmail", UserName = "gmail@example.test", FromAddress = "gmail@example.test" };
    store.Save(gmail);
    Check(store.ReadProfile("Outlook").ProtectedClientSecret is { Length: > 0 }, "switching to Gmail preserves Outlook profile");
    store.Save(Outlook());
    Check(restarted.ReadOutlookSecret(ReadSettings(path)) == secret, "switching back to Outlook needs no secret re-entry");

    var oldCipher = legacy.CreateProtector("AitsHelpDesk.OutlookClientSecret.v1", tenant, client).Protect(secret);
    var old = new TicketEmailOptions { Provider = "Outlook", TenantId = tenant, ClientId = client, ProtectedClientSecret = oldCipher };
    Check(credentials.ReadOutlookSecret(old) == secret, "legacy host-protected secret remains readable");
    File.WriteAllText(path, JsonSerializer.Serialize(new { Email = old, EmailProfiles = new { Outlook = old } }));
    ((IConfigurationRoot)config).Reload(); store.Save(Outlook());
    Check(restarted.ReadOutlookSecret(ReadSettings(path)) == secret, "settings save migrates legacy ciphertext to persistent keys");

    var before = File.ReadAllText(path);
    var changed = Outlook(); changed.ClientId = Guid.NewGuid().ToString();
    Fails<InvalidOperationException>(() => store.Save(changed), "changing client ID requires an explicit secret");
    Check(File.ReadAllText(path) == before, "rejected save leaves settings file unchanged");
    var broken = ReadSettings(path); broken.ProtectedClientSecret = "unreadable-test-payload";
    File.WriteAllText(path, JsonSerializer.Serialize(new { Email = broken, EmailProfiles = new { Outlook = broken } }));
    ((IConfigurationRoot)config).Reload(); before = File.ReadAllText(path);
    Fails<CryptographicException>(() => store.Save(Outlook()), "unreadable ciphertext cannot be silently retained on save");
    Check(File.ReadAllText(path) == before, "failed migration leaves the original file intact");
    var controller = new EmailSettingsController(new Monitor(broken), store, credentials, NullLogger<EmailSettingsController>.Instance);
    var result = (ViewResult)controller.Index("Outlook");
    Check(!((EmailSettingsViewModel)result.Model!).HasClientSecret && controller.ViewData["OutlookCredentialWarning"] is string,
        "unreadable secret displays a clear warning without crashing settings");
    store.Save(Outlook(secret));
    Check(restarted.ReadOutlookSecret(ReadSettings(path)) == secret, "explicit secret re-entry recovers unreadable saved settings");

    credentials.Save("test-only-Gmail-password");
    Check(credentials.Read() == "test-only-Gmail-password", "Gmail credential protection remains unchanged");
    Console.WriteLine($"Completed {checks} checks. No real credentials or mail services were used.");
}
finally {
    if (Path.GetFullPath(root).StartsWith(testParent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        Directory.Delete(root, recursive: true);
}

sealed class TestEnvironment(string root) : IWebHostEnvironment
{
    public string ApplicationName { get; set; } = "OutlookCredentialPersistenceTests";
    public string EnvironmentName { get; set; } = "Development";
    public string ContentRootPath { get; set; } = root;
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    public string WebRootPath { get; set; } = Path.Combine(root, "wwwroot");
    public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
}
sealed class Monitor(TicketEmailOptions value) : IOptionsMonitor<TicketEmailOptions>
{
    public TicketEmailOptions CurrentValue => value;
    public TicketEmailOptions Get(string? name) => value;
    public IDisposable? OnChange(Action<TicketEmailOptions, string?> listener) => null;
}
