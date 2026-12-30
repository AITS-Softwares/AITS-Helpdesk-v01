using System.Text.Json.Nodes;
namespace Help_Desk.Services;
public class EmailSettingsStore(IWebHostEnvironment environment, IConfiguration configuration, EmailCredentialStore credentials)
{
    private readonly object gate = new();
    public TicketEmailOptions ReadProfile(string provider) =>
        configuration.GetSection($"EmailProfiles:{provider}").Get<TicketEmailOptions>() ?? new();

    private static bool MatchingId(JsonNode? saved, string? submitted) =>
        Guid.TryParse(saved?.GetValue<string>(), out var savedId) && Guid.TryParse(submitted, out var submittedId) && savedId == submittedId;

    public void Save(Help_Desk.Models.EmailSettingsViewModel model)
    {
        lock (gate) {
            var path = Path.Combine(environment.ContentRootPath, "App_Data", "AppSettings", "email.local.json");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var root = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path))!.AsObject() : new JsonObject();
            var profiles = root["EmailProfiles"] as JsonObject;
            if (profiles is null) {
                profiles = new JsonObject();
                root["EmailProfiles"] = profiles;
            }
            if (root["Email"] is JsonObject previous) {
                var previousProvider = previous["Provider"]?.GetValue<string>() == "Outlook" ? "Outlook" : "Gmail";
                var snapshot = (JsonObject)previous.DeepClone();
                snapshot.Remove("Password");
                profiles[previousProvider] = snapshot;
            }

            var email = root["Email"] as JsonObject ?? new JsonObject();
            var savedProfile = profiles[model.Provider] as JsonObject;
            email["Provider"] = model.Provider;
            email["TenantId"] = model.TenantId ?? "";
            email["ClientId"] = model.ClientId ?? "";
            if (model.IsOutlook) {
                if (model.ClientSecret is { Length: > 0 } secret) {
                    email["ProtectedClientSecret"] = credentials.ProtectOutlookSecret(model.TenantId!, model.ClientId!, secret);
                } else {
                    var savedSecret = savedProfile?["ProtectedClientSecret"]?.GetValue<string>();
                    if (string.IsNullOrWhiteSpace(savedSecret)
                        || !MatchingId(savedProfile?["TenantId"], model.TenantId)
                        || !MatchingId(savedProfile?["ClientId"], model.ClientId))
                        throw new InvalidOperationException("The saved Outlook credentials changed. Re-enter the client secret.");
                    var readableSecret = credentials.ReadOutlookSecret(new TicketEmailOptions {
                        TenantId = model.TenantId, ClientId = model.ClientId, ProtectedClientSecret = savedSecret
                    });
                    if (string.IsNullOrWhiteSpace(readableSecret))
                        throw new InvalidOperationException("The saved Outlook credential could not be read. Re-enter the client secret.");
                    email["ProtectedClientSecret"] = credentials.ProtectOutlookSecret(model.TenantId!, model.ClientId!, readableSecret);
                }
            } else {
                email.Remove("ProtectedClientSecret");
            }
            email["FetchIntervalSeconds"] = model.FetchIntervalSeconds;
            root["Email"] = email;
            email["Enabled"] = model.Enabled; email["Host"] = model.Host; email["Port"] = model.Port;
            email["IncomingEnabled"] = model.IncomingEnabled; email["IncomingHost"] = model.IncomingHost;
            email["IncomingPort"] = model.IncomingPort; email["SupportAddress"] = model.SupportAddress ?? "";
            email["UserName"] = model.UserName; email["FromAddress"] = model.FromAddress;
            email["FromName"] = model.FromName; email["PublicBaseUrl"] = model.PublicBaseUrl ?? "";
            // Passwords are protected separately; never serialize a submitted password into JSON.
            if (!string.IsNullOrEmpty(model.Password)) credentials.Save(model.Password);
            email.Remove("Password");
            profiles[model.Provider] = email.DeepClone();
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                File.WriteAllText(temporary, root.ToJsonString(new() { WriteIndented = true }));
                File.Move(temporary, path, true);
            } finally { if (File.Exists(temporary)) File.Delete(temporary); }
            if (configuration is IConfigurationRoot configurable) configurable.Reload();
        }
    }
}
