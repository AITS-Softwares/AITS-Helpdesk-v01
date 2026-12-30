# Outlook credential persistence on Windows / IIS

Outlook client secrets remain encrypted in `App_Data/AppSettings/email.local.json`.
New Outlook encryption keys are stored in `App_Data/Security/OutlookKeys` and protected
using Windows machine-scoped DPAPI. A fixed application name keeps this credential
format independent of the application's installation path. Gmail credentials,
GST credentials, authentication, and antiforgery retain their existing protection.

The application creates a new key directory with access limited to its Windows
identity, local Administrators, and SYSTEM. An already-existing directory keeps its
administrator-configured permissions. The app needs write access to the containing
`App_Data/Security` directory to create a new key store.

## Deploy and activate

1. Back up the production `App_Data` folder. Publish the updated application while
   preserving production `App_Data`; do not replace it with local development data.
2. Keep `App_Data/Security/OutlookKeys` across deployments, app-pool recycles, and
   server restarts. Do not delete older key files when they expire: they are still
   used to read previously encrypted data.
3. Start the application through its normal IIS application pool. In the deployed
   site's **Email Settings → Outlook**, verify the mailbox, tenant, and client ID.
4. Save once with the client-secret field blank. A readable legacy secret is
   migrated to the persistent key store. If the page reports that the old secret
   cannot be read, enter a valid original client-secret **Value** once and save.
   Missing legacy keys cannot be recovered by this change. The tenant/client IDs
   do not need to change.
5. Reopen Outlook settings. It should say **Leave blank to keep the saved secret**.
   Recycle the application pool and reopen the page to verify this remains true.
   Then test the actual incoming and outgoing mailbox workflows.

If access fails, the server administrator should grant the actual application-pool
identity access to the Outlook key folder and preserve its restricted permissions.
For a new folder, let IIS create it rather than first creating it from a different
Windows account. Logs identify credential-reading and key-folder access failures
without including the secret value. A changed application-pool identity needs its
own folder permission grant.

For deployments that replace the entire application directory, set an absolute,
server-managed folder in `CredentialProtection:KeyDirectory` (or the environment
variable `CredentialProtection__KeyDirectory`). Provision this folder with access
only for the application identity, Administrators, and SYSTEM, and preserve it with
the settings file. Do not change an existing key location without retaining its
keys. Relative configured paths are resolved against the application's content root.

Machine-protected keys are tied to the Windows server. Copying production JSON
alone to another computer will not make its secret readable there. Configure each
environment separately. Server migration / multiple-server hosting needs a separate
key-management plan. Entra secret expiry, missing Exchange permissions, and mailbox
connectivity are separate from encryption persistence.

## Regression checks

Run from the repository root on Windows:

```powershell
dotnet run --project tests/OutlookCredentialPersistence/OutlookCredentialPersistence.csproj
```

The checks use generated test credentials in disposable folders. They test fresh
process reads, key encryption, saved-secret retention, legacy migration, provider
switching, tenant/client mismatch, and unreadable-secret recovery. No production
configuration, database, or mailbox is used.

Microsoft documentation:

- [Configure Data Protection](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/overview?view=aspnetcore-8.0)
- [DPAPI key encryption](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/implementation/key-encryption-at-rest?view=aspnetcore-8.0)
