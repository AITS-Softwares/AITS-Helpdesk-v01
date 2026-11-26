using System.Net;
using System.Net.Http.Json;
using System.Net.Mail;
using System.Text.Json.Serialization;
using Help_Desk.Models;
using MailKit.Net.Imap;
using MailKit.Security;
using Microsoft.Extensions.Caching.Memory;
using MimeKit;

namespace Help_Desk.Services;

public sealed class SupportMailboxTransport(EmailCredentialStore credentials, IHttpClientFactory httpClients, IMemoryCache cache)
{
    public async Task SendAsync(TicketEmailOptions settings, MailMessage message, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));

        if (settings.IsOutlook) {
            using var smtp = new MailKit.Net.Smtp.SmtpClient();
            var token = await GetOutlookTokenAsync(settings, timeout.Token);
            await smtp.ConnectAsync(EmailSettingsViewModel.OutlookSmtpHost, 587, SecureSocketOptions.StartTls, timeout.Token);
            await smtp.AuthenticateAsync(new SaslMechanismOAuth2(settings.UserName, token), timeout.Token);
            var mime = MimeMessage.CreateFromMailMessage(message);
            if (message.Headers["Message-ID"] is { Length: > 0 } messageId)
                mime.MessageId = messageId.Trim('<', '>');
            await smtp.SendAsync(mime, timeout.Token);
            return;
        }

        var password = settings.Password ?? credentials.Read();
        if (string.IsNullOrWhiteSpace(settings.Host) || string.IsNullOrWhiteSpace(settings.UserName) || string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("SMTP credentials are not configured.");

        using var passwordSmtp = new SmtpClient(settings.Host, settings.Port) {
            EnableSsl = true, UseDefaultCredentials = false, Credentials = new NetworkCredential(settings.UserName, password)
        };
        await passwordSmtp.SendMailAsync(message, timeout.Token);
    }

    public async Task ConnectInboxAsync(TicketEmailOptions settings, ImapClient client, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        if (settings.IsOutlook) {
            var token = await GetOutlookTokenAsync(settings, timeout.Token);
            await client.ConnectAsync(EmailSettingsViewModel.OutlookImapHost, 993, SecureSocketOptions.SslOnConnect, timeout.Token);
            await client.AuthenticateAsync(new SaslMechanismOAuth2(settings.UserName, token), timeout.Token);
            return;
        }

        var password = settings.Password ?? credentials.Read();
        if (string.IsNullOrWhiteSpace(password) || string.IsNullOrWhiteSpace(settings.UserName) || string.IsNullOrWhiteSpace(settings.IncomingHost))
            throw new InvalidOperationException("Incoming mailbox credentials are not configured.");

        var socket = settings.IncomingPort == 993 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
        await client.ConnectAsync(settings.IncomingHost, settings.IncomingPort, socket, timeout.Token);
        await client.AuthenticateAsync(settings.UserName, password, timeout.Token);
    }

    private async Task<string> GetOutlookTokenAsync(TicketEmailOptions settings, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(settings.TenantId, out var tenantId) || !Guid.TryParse(settings.ClientId, out var clientId)
            || string.IsNullOrWhiteSpace(settings.UserName) || string.IsNullOrWhiteSpace(settings.ProtectedClientSecret))
            throw new InvalidOperationException("Outlook OAuth settings are incomplete.");

        var cacheKey = (tenantId, clientId, settings.ProtectedClientSecret);
        if (cache.TryGetValue<string>(cacheKey, out var cachedToken) && cachedToken is not null)
            return cachedToken;

        var secret = credentials.ReadOutlookSecret(settings);
        if (string.IsNullOrWhiteSpace(secret)) throw new InvalidOperationException("Outlook client secret is missing.");

        using var request = new FormUrlEncodedContent(new Dictionary<string, string> {
            ["client_id"] = clientId.ToString(),
            ["client_secret"] = secret,
            ["scope"] = "https://outlook.office365.com/.default",
            ["grant_type"] = "client_credentials"
        });
        using var http = httpClients.CreateClient("outlook-oauth");
        using var response = await http.PostAsync($"https://login.microsoftonline.com/{tenantId:D}/oauth2/v2.0/token", request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var token = await response.Content.ReadFromJsonAsync<OutlookToken>(cancellationToken);
        if (string.IsNullOrWhiteSpace(token?.AccessToken))
            throw new InvalidOperationException("Microsoft Entra did not return an Outlook access token.");

        if (token.ExpiresIn > 60)
            cache.Set(cacheKey, token.AccessToken, TimeSpan.FromSeconds(token.ExpiresIn - 60));
        return token.AccessToken;
    }

    private sealed record OutlookToken(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
}
