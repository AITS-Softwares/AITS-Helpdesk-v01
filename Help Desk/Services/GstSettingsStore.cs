using System.Text.Json.Nodes;
using Help_Desk.Models;

namespace Help_Desk.Services;

public sealed class GstSettingsStore(IWebHostEnvironment environment, IConfiguration configuration, GstCredentialStore credentials)
{
    private readonly object gate = new();

    public void Save(GstSettingsViewModel model)
    {
        lock (gate) {
            var path = Path.Combine(environment.ContentRootPath, "App_Data", "ApiSettings", "Gst", "gst.local.json");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var root = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path))!.AsObject() : new JsonObject();
            root["GstLookup"] = new JsonObject { ["BaseUrl"] = model.BaseUrl };
            if (!string.IsNullOrWhiteSpace(model.ApiKey)) credentials.SaveApiKey(model.ApiKey);
            if (!string.IsNullOrWhiteSpace(model.SecretKey)) credentials.SaveSecretKey(model.SecretKey);
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                File.WriteAllText(temporary, root.ToJsonString(new() { WriteIndented = true }));
                File.Move(temporary, path, true);
            } finally { if (File.Exists(temporary)) File.Delete(temporary); }
            if (configuration is IConfigurationRoot configurable) configurable.Reload();
        }
    }
}
