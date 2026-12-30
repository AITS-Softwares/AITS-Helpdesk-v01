namespace Help_Desk.Models;

public static class CustomerEmailRules
{
    public static IReadOnlyList<string> SharedDomains { get; } = Array.AsReadOnly(new[] {
        "gmail.com", "googlemail.com", "outlook.com", "hotmail.com", "hotmail.co.uk",
        "live.com", "msn.com", "yahoo.com", "yahoo.co.uk", "yahoo.co.in", "ymail.com",
        "rocketmail.com", "icloud.com", "me.com", "mac.com", "aol.com", "proton.me",
        "protonmail.com", "mail.com", "gmx.com", "gmx.net", "zoho.com", "rediffmail.com"
    });

    public const string SharedDomainWarning = "This is a shared email provider. Enter the customer's full email address instead (for example, person@gmail.com).";

    public static bool IsSharedDomain(string rule) => SharedDomains.Contains(rule, StringComparer.OrdinalIgnoreCase);
}
