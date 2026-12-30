using Microsoft.AspNetCore.DataProtection;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Help_Desk.Services;

// Separate from the host's cookie/antiforgery key ring and legacy mailbox credentials.
public sealed class OutlookSecretProtection
{
    private readonly Lazy<IDataProtectionProvider> provider;

    public OutlookSecretProtection(IWebHostEnvironment environment, IConfiguration configuration,
        ILogger<OutlookSecretProtection> logger)
    {
        var configuredPath = configuration["CredentialProtection:KeyDirectory"];
        var path = string.IsNullOrWhiteSpace(configuredPath)
            ? Path.Combine(environment.ContentRootPath, "App_Data", "Security", "OutlookKeys")
            : Path.GetFullPath(configuredPath, environment.ContentRootPath);

        provider = new Lazy<IDataProtectionProvider>(() => {
            if (!OperatingSystem.IsWindows())
                throw new PlatformNotSupportedException("Outlook credential key storage requires Windows DPAPI.");

            var directory = CreateKeyDirectory(path);
            var persistent = DataProtectionProvider.Create(directory, builder => {
                builder.SetApplicationName("AitsHelpDesk.OutlookCredentials.v1");
                if (OperatingSystem.IsWindows())
                    builder.ProtectKeysWithDpapi(protectToLocalMachine: true);
            });
            logger.LogInformation("Outlook credentials use persistent machine-protected keys in {KeyDirectory}.", path);
            return persistent;
        });
    }

    public IDataProtector CreateProtector(string tenantId, string clientId) =>
        provider.Value.CreateProtector("AitsHelpDesk.OutlookClientSecret.v1", tenantId, clientId);

    [SupportedOSPlatform("windows")]
    private static DirectoryInfo CreateKeyDirectory(string path)
    {
        var directory = new DirectoryInfo(path);
        if (directory.Exists) return directory; // Existing stores are provisioned by the server administrator.

        var permissions = new DirectorySecurity();
        permissions.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        var currentUser = WindowsIdentity.GetCurrent().User
            ?? throw new InvalidOperationException("The Windows application identity could not be determined.");
        foreach (var identity in new[] { currentUser,
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) }) {
            permissions.AddAccessRule(new FileSystemAccessRule(identity, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
        }
        directory.Create(permissions);
        return directory;
    }
}
