using System.Text.Json;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Caching.Memory;

namespace Help_Desk.Services;

public sealed class GstLookup(IHttpClientFactory clients, IConfiguration configuration, IMemoryCache cache, GstCredentialStore credentialStore)
{
    public async Task<GstLookupResult> FindLegalNameAsync(string gstin, CancellationToken cancellationToken)
    {
        if (cache.TryGetValue<GstLookupResult>("gstin-legal-name:" + gstin, out var cached) && cached is not null)
            return cached;
        var key = configuration["GstLookup:ApiKey"];
        var secretKey = configuration["GstLookup:SecretKey"];
        try {
            if (string.IsNullOrWhiteSpace(key)) key = credentialStore.ReadApiKey();
            if (string.IsNullOrWhiteSpace(secretKey)) secretKey = credentialStore.ReadSecretKey();
        } catch (System.Security.Cryptography.CryptographicException) { }
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(secretKey))
            return new(false, null, "Frappe GST lookup is not configured yet. An administrator must configure both API credentials in GST Settings.");

        var baseUrl = configuration["GstLookup:BaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl)) {
            var legacyUrl = configuration["GstLookup:ApiUrl"];
            baseUrl = !string.IsNullOrWhiteSpace(legacyUrl) && Uri.TryCreate(legacyUrl.Replace("{gstin}", "sample", StringComparison.OrdinalIgnoreCase), UriKind.Absolute, out var oldUrl)
                ? oldUrl.GetLeftPart(UriPartial.Authority)
                : "https://vcipl.frappe.cloud";
        }
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var siteUri) ||
            (siteUri.Scheme != Uri.UriSchemeHttps && siteUri.Scheme != Uri.UriSchemeHttp))
            return new(false, null, "The GST API URL is invalid. Check GST Settings.");
        var method = configuration["GstLookup:ERPNextGSTMethod"];
        if (string.IsNullOrWhiteSpace(method)) method = "/api/method/india_compliance.gst_india.utils.gstin_info.get_gstin_info";
        if (!method.StartsWith('/')) method = "/" + method;
        var requestUri = new Uri(siteUri.GetLeftPart(UriPartial.Authority).TrimEnd('/') + method);
        using var request = new HttpRequestMessage(HttpMethod.Post, requestUri);
        request.Headers.Authorization = new AuthenticationHeaderValue("token", key + ":" + secretKey);
        request.Content = new StringContent(JsonSerializer.Serialize(new { gstin, doc = new { }, throw_error = true }), Encoding.UTF8, "application/json");
        try {
            using var response = await clients.CreateClient("gst-lookup").SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
                return new(false, null, response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden
                    ? "Frappe authentication failed. Check the API key and secret in GST Settings."
                    : "Frappe could not fetch GST details. Check the India Compliance app and GST lookup method.");
            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            using var payload = JsonDocument.Parse(responseBody);
            var root = payload.RootElement;
            JsonElement data = default;
            if (root.TryGetProperty("message", out var message)) {
                if (message.ValueKind == JsonValueKind.Object && message.TryGetProperty("data", out var nestedData)) data = nestedData;
                else data = message;
            }
            if (data.ValueKind != JsonValueKind.Object && root.TryGetProperty("data", out var rootData)) data = rootData;
            var name = ReadString(data, "legal_name", "legalName", "business_name");
            if (string.IsNullOrWhiteSpace(name))
                return new(false, null, "Frappe returned no registered business name for this GSTIN.");

            var result = new GstLookupResult(true, name, null);
            cache.Set("gstin-legal-name:" + gstin, result, TimeSpan.FromDays(30));
            return result;
        } catch (JsonException) {
            return new(false, null, "Frappe returned an invalid response. Check the site URL and GST lookup method.");
        } catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested) {
            return new(false, null, "Frappe GST lookup timed out. Try again in a moment.");
        } catch (HttpRequestException) {
            return new(false, null, "The GST service could not be reached. Check the Base URL and try again.");
        }
    }

    private static string? ReadString(JsonElement element, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;
        foreach (var name in names)
            if (element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()))
                return value.GetString()!.Trim();
        return null;
    }
}

public sealed record GstLookupResult(bool Found, string? LegalName, string? Error);
