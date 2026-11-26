namespace Help_Desk.Services;

public class TicketEmailOptions
{
    public string Provider { get; set; } = "Gmail";
    public bool IsOutlook => string.Equals(Provider, "Outlook", StringComparison.OrdinalIgnoreCase);
    public string? TenantId { get; set; }
    public string? ClientId { get; set; }
    public string? ProtectedClientSecret { get; set; }
    public int FetchIntervalSeconds { get; set; } = 30;
    public bool Enabled { get; set; }
    public bool IncomingEnabled { get; set; }
    public string IncomingHost { get; set; } = "imap.gmail.com";
    public int IncomingPort { get; set; } = 993;
    public string SupportAddress { get; set; } = "";
    public string Host { get; set; } = "smtp.gmail.com";
    public int Port { get; set; } = 587;
    public string UserName { get; set; } = "";
    public string FromAddress { get; set; } = "";
    public string FromName { get; set; } = "AITS Helpdesk";
    public string? Password { get; set; }
    public string PublicBaseUrl { get; set; } = "";
    public string Transport { get; set; } = "Smtp";
    public int PollSeconds { get; set; } = 10;
    public int MaxAttempts { get; set; } = 5;
}
