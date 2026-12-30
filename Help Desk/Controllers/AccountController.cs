using System.Net;
using System.Security.Claims;
using Help_Desk.Data;
using Help_Desk.Models;
using Help_Desk.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Help_Desk.Controllers;

public class AccountController(HelpDeskDbContext db, IPasswordHasher<DeskAccount> hasher, JwtService jwt) : Controller
{
    private bool IsLocal => HttpContext.Connection.RemoteIpAddress is { } address && IPAddress.IsLoopback(address);
    private async Task LoginOptions() => ViewBag.CanSetup = IsLocal && !await db.Accounts.AnyAsync(a => a.Role == AccountRole.Admin);

    [AllowAnonymous, HttpGet]
    public IActionResult Login(string? returnUrl) => RedirectToAction(nameof(AitsLogin), new { returnUrl });
    // Administrators and agents sign in through the internal account portal.
    [AllowAnonymous, HttpGet]
    public IActionResult AdminLogin(string? returnUrl) => RedirectToAction(nameof(AitsLogin), new { returnUrl });
    [AllowAnonymous, HttpGet]
    public async Task<IActionResult> AitsLogin(string? returnUrl)
    {
        await LoginOptions(); return View("Login", new LoginViewModel { Area = LoginArea.Aits, ReturnUrl = returnUrl });
    }
    [AllowAnonymous, HttpGet]
    public IActionResult CustomerLogin(string? returnUrl) => View("Login", new LoginViewModel { Area = LoginArea.Client, ReturnUrl = returnUrl });
    [AllowAnonymous, HttpPost, ValidateAntiForgeryToken, EnableRateLimiting("auth")]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        if (!Enum.IsDefined(model.Area)) return RedirectToAction(nameof(AitsLogin), new { returnUrl = model.ReturnUrl });
        if (!ModelState.IsValid) { await LoginOptions(); return View(model); }
        var email = model.Email.Trim();
        var account = await db.AccountsWithUsers.SingleOrDefaultAsync(a => a.Email == email);
        var valid = false;
        var isPrimaryCustomerEmail = model.Area != LoginArea.Client ||
            (account is ClientAccount clientAccount && clientAccount.ClientUser?.ClientId is int clientId &&
                await db.Companies.AnyAsync(customer => customer.Id == clientId && customer.Email == email));
        if (account is not null && (account.LockoutUntil is null || account.LockoutUntil <= DateTime.UtcNow))
        {
            var verification = hasher.VerifyHashedPassword(account, account.PasswordHash, model.Password);
            var correctArea = model.Area == LoginArea.Client
                ? account.Role == AccountRole.ClientUser && isPrimaryCustomerEmail
                : account.Role is AccountRole.Admin or AccountRole.AitsUser;
            valid = verification != PasswordVerificationResult.Failed && correctArea && account.IsApproved && account.IsActive &&
                (account is not InternalAccount || account.Role == AccountRole.Admin || account.DeskUser is AitsStaffUser { IsActive: true });
            if (valid)
            {
                account.FailedAttempts = 0; account.LockoutUntil = null;
                if (verification == PasswordVerificationResult.SuccessRehashNeeded) account.PasswordHash = hasher.HashPassword(account, model.Password);
            }
            else
            {
                account.FailedAttempts++;
                if (account.FailedAttempts >= 5) { account.LockoutUntil = DateTime.UtcNow.AddMinutes(15); account.FailedAttempts = 0; }
            }
            await db.SaveChangesAsync();
        }
        if (!valid)
        {
            ModelState.AddModelError("", model.Area == LoginArea.Client
                ? "Unable to sign in. Check your primary customer user email and password, and make sure the account is active."
                : "Unable to sign in. Check your email, password and login page. AITS accounts must be active and approved.");
            if (model.Area == LoginArea.Aits) await LoginOptions();
            return View("Login", model);
        }
        jwt.SetCookie(HttpContext, account!);
        return !string.IsNullOrEmpty(model.ReturnUrl) && Url.IsLocalUrl(model.ReturnUrl)
            ? LocalRedirect(model.ReturnUrl) : RedirectToAction("Index", "Home");
    }
    [AllowAnonymous, HttpGet]
    public IActionResult Signup() => NotFound();
    [AllowAnonymous, HttpPost, ValidateAntiForgeryToken, EnableRateLimiting("auth")]
    public IActionResult Signup(SignupViewModel model) => NotFound();
    [AllowAnonymous, HttpGet]
    public async Task<IActionResult> AitsSignup()
    {
        await LoginOptions(); return View(new StaffSignupViewModel());
    }
    [AllowAnonymous, HttpPost, ValidateAntiForgeryToken, EnableRateLimiting("auth")]
    public async Task<IActionResult> AitsSignup(StaffSignupViewModel model)
    {
        model.Email = model.Email?.Trim() ?? "";
        if (await db.Accounts.AnyAsync(a => a.Email == model.Email) || await db.Users.AnyAsync(u => u.Email == model.Email))
            ModelState.AddModelError("Email", "This email is already registered or has a directory record. Contact your AITS admin to enable access.");
        if (ModelState.IsValid)
        {
            var person = new AitsStaffUser { Name = model.Name.Trim(), Email = model.Email, Department = model.Department.Trim(), UserType = UserType.AitsStaff };
            var account = new InternalAccount { Name = person.Name, Email = person.Email, Staff = person, Role = AccountRole.AitsUser, IsApproved = false };
            account.PasswordHash = hasher.HashPassword(account, model.Password);
            db.Accounts.Add(account);
            try {
                await db.SaveChangesAsync();
                TempData["Message"] = "AITS registration received. An admin must approve your account before you can sign in.";
                return RedirectToAction(nameof(AitsLogin));
            }
            catch (DbUpdateException) { ModelState.AddModelError("", "Unable to register. This email may already be in use."); }
        }
        await LoginOptions(); return View(model);
    }
    [Authorize(Roles = "Admin"), HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Approve(int id)
    {
        var account = await db.Accounts.FindAsync(id);
        if (account is null || account.Role != AccountRole.AitsUser) return NotFound();
        account.IsApproved = true;
        account.SecurityStamp = Guid.NewGuid();
        await db.SaveChangesAsync();
        TempData["Message"] = "AITS staff account approved. The user can now sign in.";
        return RedirectToAction(nameof(Index));
    }
    [AllowAnonymous, HttpGet]
    public async Task<IActionResult> Setup()
    {
        if (!IsLocal || await db.Accounts.AnyAsync(a => a.Role == AccountRole.Admin)) return NotFound();
        return View(new SetupAdminViewModel());
    }
    [AllowAnonymous, HttpPost, ValidateAntiForgeryToken, EnableRateLimiting("auth")]
    public async Task<IActionResult> Setup(SetupAdminViewModel model)
    {
        if (!IsLocal || await db.Accounts.AnyAsync(a => a.Role == AccountRole.Admin)) return NotFound();
        if (!ModelState.IsValid) return View(model);
        await using var transaction = await db.Database.BeginTransactionAsync();
        // Serialize first-admin setup even if two requests arrive together.
        await db.Database.ExecuteSqlRawAsync("DECLARE @result int; EXEC @result = sys.sp_getapplock @Resource=N'Aits.FirstAdmin', @LockMode=N'Exclusive', @LockOwner=N'Transaction', @LockTimeout=5000; IF @result < 0 THROW 51000, 'Admin setup is busy. Try again.', 1;");
        if (await db.Accounts.AnyAsync(a => a.Role == AccountRole.Admin)) return NotFound();
        var account = new InternalAccount { Name = model.Name.Trim(), Email = model.Email.Trim(), Role = AccountRole.Admin };
        account.PasswordHash = hasher.HashPassword(account, model.Password);
        db.Accounts.Add(account);
        try { await db.SaveChangesAsync(); await transaction.CommitAsync(); }
        catch (DbUpdateException) { ModelState.AddModelError("", "Unable to create the admin account. The email may already be registered."); return View(model); }
        TempData["Message"] = "Admin account created. Use AITS sign in to continue.";
        return RedirectToAction(nameof(AitsLogin));
    }
    [Authorize(Roles = "Admin"), HttpGet]
    public IActionResult CreateAdmin() => View(new SetupAdminViewModel());

    [Authorize(Roles = "Admin"), HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateAdmin(SetupAdminViewModel model)
    {
        model.Name = model.Name?.Trim() ?? "";
        model.Email = model.Email?.Trim() ?? "";
        if (await db.Accounts.AnyAsync(a => a.Email == model.Email) || await db.Users.AnyAsync(u => u.Email == model.Email))
            ModelState.AddModelError("Email", "This email is already registered or has a directory record.");
        if (!ModelState.IsValid) return View(model);

        var account = new InternalAccount { Name = model.Name, Email = model.Email, Role = AccountRole.Admin };
        account.PasswordHash = hasher.HashPassword(account, model.Password);
        db.Accounts.Add(account);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { ModelState.AddModelError("", "Unable to create the administrator. The email may already be registered."); return View(model); }
        TempData["Message"] = "Administrator account created. They can sign in at AITS sign in.";
        return RedirectToAction(nameof(Index));
    }

    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Index(bool clients = false, int? clientId = null, string? name = null, string? email = null, string? role = null)
    {
        if (clients) return RedirectToAction(nameof(Index));
        ViewBag.ClientAccounts = false;
        ViewBag.ClientId = null;
        ViewBag.Companies = await db.Companies.AsNoTracking().OrderBy(company => company.Name).ToListAsync();
        ViewBag.FilterCustomerId = clientId;
        ViewBag.FilterName = name?.Trim() ?? "";
        ViewBag.FilterEmail = email?.Trim() ?? "";
        ViewBag.FilterRole = role?.Trim().ToLowerInvariant() ?? "";
        ViewBag.DirectoryUsers = await db.Users.AsNoTracking().Include(u => u.Client)
            .Where(u => u.UserType == UserType.AitsStaff)
            .OrderBy(u => u.Name).ToListAsync();
        var memberships = await db.CustomerAgents.AsNoTracking().Include(m => m.Client).ToListAsync();
        ViewBag.StaffSupportLevels = memberships.ToDictionary(m => (m.StaffId, m.ClientId), m => m.SupportLevel);
        ViewBag.StaffCustomers = memberships.GroupBy(m => m.StaffId).ToDictionary(g => g.Key, g => g.Select(m => m.Client!.Name).Distinct().OrderBy(name => name).ToList());

        var requests = new List<PasswordResetRequestItem>();
        if (User.IsInRole("Admin")) {
            var accounts = await db.Accounts.AsNoTracking().Where(a => a.Role != AccountRole.ClientUser).Select(a => new { a.Id, a.Email, a.DeskUserId }).ToListAsync();
            var pending = await db.PasswordResetRequests.AsNoTracking().Where(r => r.CompletedAt == null).OrderBy(r => r.RequestedAt).ToListAsync();
            requests = pending.Select(r => { var account = accounts.FirstOrDefault(a => string.Equals(a.Email, r.Email, StringComparison.OrdinalIgnoreCase)); return new PasswordResetRequestItem { RequestId = r.Id, Email = r.Email, RequestedAt = r.RequestedAt, AccountId = account?.Id, DeskUserId = account?.DeskUserId }; }).ToList();
        }
        ViewBag.PasswordResetRequests = requests;
        return View(await db.AccountsWithUsers.AsNoTracking().Where(a => a is InternalAccount).OrderBy(a => a.Name).ToListAsync());
    }
    [AllowAnonymous, HttpGet]
    public IActionResult ForgotPassword(LoginArea loginArea = LoginArea.Aits) => View(new ForgotPasswordViewModel { LoginArea = Enum.IsDefined(loginArea) ? loginArea : LoginArea.Aits });
    [AllowAnonymous, HttpPost, ValidateAntiForgeryToken, EnableRateLimiting("auth")]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model)
    {
        model.Email = model.Email?.Trim() ?? "";
        if (!Enum.IsDefined(model.LoginArea)) model.LoginArea = LoginArea.Aits;
        if (!ModelState.IsValid) return View(model);
        var matchingAccount = model.LoginArea == LoginArea.Aits
            ? await db.Accounts.AnyAsync(a => a.Email == model.Email && a.Role != AccountRole.ClientUser)
            : await db.ClientAccounts.AnyAsync(a => a.Email == model.Email && a.ClientUser != null &&
                db.Companies.Any(customer => customer.Id == a.ClientUser.ClientId && customer.Email == model.Email));
        if (matchingAccount && !await db.PasswordResetRequests.AnyAsync(r => r.Email == model.Email && r.CompletedAt == null)) {
            db.PasswordResetRequests.Add(new PasswordResetRequest { Email = model.Email });
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateException) { /* A concurrent request may already be pending. Keep the public response identical. */ }
        }
        TempData["Message"] = model.LoginArea == LoginArea.Client
            ? "If a customer account matches this primary email, your reset request is available for Admin review. Contact your customer administrator to verify your identity."
            : "If an account matches this email, your reset request is available for Admin review. Contact your Admin to verify your identity and arrange a new password.";
        return RedirectToAction(nameof(ForgotPassword), new { loginArea = model.LoginArea });
    }
    [Authorize(Roles = "Admin"), HttpGet]
    public async Task<IActionResult> ResetPassword(int id)
    {
        var account = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id);
        if (account is null) return NotFound();
        var model = new AdminResetPasswordViewModel { Account = account };
        return View(model);
    }
    [Authorize(Roles = "Admin"), HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetPassword(int id, [Bind("Password,ConfirmPassword")] AdminResetPasswordViewModel model)
    {
        var account = await db.Accounts.SingleOrDefaultAsync(a => a.Id == id);
        if (account is null) return NotFound();
        model.Account = account;
        if (!ModelState.IsValid) return View(model);
        account.PasswordHash = hasher.HashPassword(account, model.Password);
        account.SecurityStamp = Guid.NewGuid();
        account.FailedAttempts = 0; account.LockoutUntil = null;
        var requests = await db.PasswordResetRequests.Where(r => r.Email == account.Email && r.CompletedAt == null).ToListAsync();
        var adminId = int.Parse(User.FindFirstValue("sub")!);
        foreach (var request in requests) { request.CompletedAt = DateTime.UtcNow; request.CompletedByAccountId = adminId; }
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { ModelState.AddModelError("", "The password could not be reset. Reload and try again."); return View(model); }
        if (account.Id == adminId) {
            Response.Cookies.Delete(JwtService.CookieName, new CookieOptions { Path = "/", Secure = Request.IsHttps, SameSite = SameSiteMode.Strict });
            TempData["Message"] = "Your password was reset. Sign in with your new password.";
            return RedirectToAction(nameof(AitsLogin));
        }
        TempData["Message"] = "Password reset. Existing sessions were revoked. Share the new password securely with the verified user.";
        return account is ClientAccount ? RedirectToAction("Index", "Clients") : RedirectToAction(nameof(Index));
    }
    [Authorize(Roles = "Admin"), HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DismissResetRequest(int id)
    {
        var request = await db.PasswordResetRequests.SingleOrDefaultAsync(r => r.Id == id && r.CompletedAt == null);
        if (request is null) return NotFound();
        request.CompletedAt = DateTime.UtcNow;
        request.CompletedByAccountId = int.Parse(User.FindFirstValue("sub")!);
        await db.SaveChangesAsync();
        TempData["Message"] = "Reset request dismissed. The account password was not changed.";
        return RedirectToAction(nameof(Index));
    }
    [Authorize(Roles = "Admin"), HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SetActive(int id, [FromForm] bool? isActive)
    {
        if (!ModelState.IsValid || !isActive.HasValue) return BadRequest("Choose Activate or Deactivate. No account status was changed.");
        var account = await db.AccountsWithUsers.SingleOrDefaultAsync(a => a.Id == id);
        if (account is null || account is not (InternalAccount or ClientAccount)) return NotFound();
        if (account.Role == AccountRole.Admin) return BadRequest("Administrator accounts cannot be deactivated here.");
        if (account is ClientAccount clientAccount && (clientAccount.ClientUser is null ||
            !await db.Companies.AnyAsync(customer => customer.Id == clientAccount.ClientUser.ClientId && customer.Email == clientAccount.Email))) return NotFound();
        account.IsActive = isActive.Value;
        account.SecurityStamp = Guid.NewGuid();
        if (account.DeskUser is AitsStaffUser staff) staff.IsActive = isActive.Value;
        try {
            await db.SaveChangesAsync();
            TempData["Message"] = account is ClientAccount
                ? (isActive.Value ? "Customer sign-in enabled for the primary email." : "Customer sign-in disabled. Existing sessions are blocked.")
                : (isActive.Value ? "Account activated. The user can sign in if approved." : "Account deactivated. Sign-in and existing sessions are blocked.");
        } catch (DbUpdateException) { TempData["Error"] = "Account status could not be saved. Refresh and try again."; }
        return account is ClientAccount ? RedirectToAction("Index", "Clients") : RedirectToAction(nameof(Index));
    }
    [Authorize(Roles = "Admin"), HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAdministrator(int id)
    {
        var account = await db.InternalAccounts.SingleOrDefaultAsync(a => a.Id == id && a.Role == AccountRole.Admin);
        if (account is null) return NotFound();
        var currentId = int.Parse(User.FindFirstValue("sub")!);
        if (account.Id == currentId) {
            TempData["Error"] = "You cannot delete the administrator account you are currently using.";
            return RedirectToAction(nameof(Index));
        }
        if (await db.InternalAccounts.CountAsync(a => a.Role == AccountRole.Admin) <= 1) {
            TempData["Error"] = "The last administrator account cannot be deleted. Create another administrator first.";
            return RedirectToAction(nameof(Index));
        }
        foreach (var request in await db.PasswordResetRequests.Where(r => r.CompletedByAccountId == id).ToListAsync())
            request.CompletedByAccountId = null;
        db.InternalAccounts.Remove(account);
        try { await db.SaveChangesAsync(); TempData["Message"] = "Administrator account deleted."; }
        catch (DbUpdateException) { TempData["Error"] = "Administrator account could not be deleted because it is still in use."; }
        return RedirectToAction(nameof(Index));
    }
    private async Task<List<DeskUser>> AvailableUsers() => await db.Users.AsNoTracking().Where(u => u.UserType == UserType.AitsStaff && !db.Accounts.Any(a => a.DeskUserId == u.Id)).OrderBy(u => u.Name).ToListAsync();
    [Authorize(Roles = "Admin"), HttpGet]
    public async Task<IActionResult> Create(int? userId)
    {
        if (userId.HasValue) {
            var person = await db.Users.AsNoTracking().Include(u => u.Client).SingleOrDefaultAsync(u => u.Id == userId);
            if (person is not AitsStaffUser) return NotFound();
            return View(new ProvisionAccountViewModel {
                Staff = person is AitsStaffUser, DeskUserId = person.Id, SelectedUser = person,
                AlreadyEnabled = await db.Accounts.AnyAsync(a => a.DeskUserId == person.Id || a.Email == person.Email),
                IsReset = await db.Accounts.AnyAsync(a => a.DeskUserId == person.Id)
            });
        }
        return View(new ProvisionAccountViewModel { Staff = true, Users = await AvailableUsers() });
    }
    [Authorize(Roles = "Admin"), HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create([FromQuery] int? userId, [Bind("DeskUserId,Password,ConfirmPassword")] ProvisionAccountViewModel model)
    {
        // A direct Enable sign-in link fixes the target in the URL. Ignore a changed hidden field.
        if (userId.HasValue) { model.DeskUserId = userId.Value; ModelState.Remove(nameof(model.DeskUserId)); }
        var person = await db.Users.Include(u => u.Client).SingleOrDefaultAsync(u => u.Id == model.DeskUserId);
        if (person is not AitsStaffUser) return NotFound();
        model.SelectedUser = person;
        model.Staff = person is AitsStaffUser;
        ModelState.Remove(nameof(model.Staff));
        var existingAccount = await db.Accounts.SingleOrDefaultAsync(a => a.DeskUserId == person.Id);
        model.AlreadyEnabled = existingAccount is not null || await db.Accounts.AnyAsync(a => a.Email == person.Email);
        model.IsReset = existingAccount is not null;
        if (model.AlreadyEnabled && existingAccount is null) ModelState.AddModelError("", "This email already has a sign-in account.");
        if (ModelState.IsValid)
        {
            var account = existingAccount ?? new InternalAccount { Role = AccountRole.AitsUser };
            account.Name = person.Name; account.Email = person.Email; account.DeskUserId = person.Id;
            account.IsActive = person is not AitsStaffUser staffUser || staffUser.IsActive;
            account.PasswordHash = hasher.HashPassword(account, model.Password);
            account.SecurityStamp = Guid.NewGuid(); account.FailedAttempts = 0; account.LockoutUntil = null;
            if (existingAccount is null) db.Accounts.Add(account);
            var requests = await db.PasswordResetRequests.Where(r => r.Email == account.Email && r.CompletedAt == null).ToListAsync();
            var adminId = int.Parse(User.FindFirstValue("sub")!);
            foreach (var request in requests) { request.CompletedAt = DateTime.UtcNow; request.CompletedByAccountId = adminId; }
            try { await db.SaveChangesAsync(); TempData["Message"] = model.IsReset ? "Agent password reset successfully." : "Agent sign-in account created."; return RedirectToAction(nameof(Index)); }
            catch (DbUpdateException) { ModelState.AddModelError("", "This user or email already has an account. Reload and try again."); }
        }
        return View(model);
    }
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        if (int.TryParse(User.FindFirstValue("sub"), out var id) && await db.Accounts.FindAsync(id) is { } account)
        {
            account.SecurityStamp = Guid.NewGuid(); await db.SaveChangesAsync();
        }
        Response.Cookies.Delete(JwtService.CookieName, new CookieOptions { Path = "/", Secure = Request.IsHttps, SameSite = SameSiteMode.Strict });
        return RedirectToAction(nameof(Login));
    }
    [HttpGet]
    public IActionResult Me() => Json(new { name = User.Identity?.Name, role = User.FindFirstValue("role"), userId = User.FindFirstValue("desk_user_id"), companyId = User.FindFirstValue("company_id") });
    [AllowAnonymous]
    public IActionResult Denied() { Response.StatusCode = 403; return View(); }
}
