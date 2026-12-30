using Microsoft.AspNetCore.Authorization;
using Help_Desk.Data;
using Help_Desk.Models;
using Help_Desk.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;

namespace Help_Desk.Controllers;

// Customers are supported by AITS.
[Authorize(Roles = "Admin")]
public class ClientsController(HelpDeskDbContext db, DeskStore store, GstLookup gstLookup, IPasswordHasher<DeskAccount> hasher) : Controller
{
    [HttpGet]
    public async Task<IActionResult> LookupGst(string? gstin, CancellationToken cancellationToken)
    {
        gstin = gstin?.Trim().ToUpperInvariant();
        if (gstin is null || !System.Text.RegularExpressions.Regex.IsMatch(gstin, @"^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$"))
            return BadRequest(new { error = "Enter a valid 15-character GSTIN first." });
        var result = await gstLookup.FindLegalNameAsync(gstin, cancellationToken);
        return result.Found ? Json(new { legalName = result.LegalName }) : StatusCode(503, new { error = result.Error });
    }

    public async Task<IActionResult> Index()
    {
        var data = store.Read();
        data.Clients = data.Clients.OrderByDescending(customer => customer.Id).ToList();
        var customerAccounts = await db.ClientAccounts.AsNoTracking().Include(account => account.ClientUser).ToListAsync();
        ViewBag.CustomerLoginAccounts = customerAccounts
            .Where(account => account.ClientUser is not null && data.Clients.Any(customer => customer.Id == account.ClientUser.ClientId &&
                string.Equals(customer.Email, account.Email, StringComparison.OrdinalIgnoreCase)))
            .GroupBy(account => account.ClientUser!.ClientId!.Value)
            .ToDictionary(group => group.Key, group => group.First());
        var customerAccountRows = await db.ClientAccounts.AsNoTracking().Select(account => new { account.Id, account.Email }).ToListAsync();
        var pendingCustomerRequests = await db.PasswordResetRequests.AsNoTracking()
            .Where(request => request.CompletedAt == null).OrderBy(request => request.RequestedAt).ToListAsync();
        ViewBag.CustomerPasswordResetRequests = pendingCustomerRequests
            .Select(request => new PasswordResetRequestItem {
                RequestId = request.Id,
                Email = request.Email,
                RequestedAt = request.RequestedAt,
                AccountId = customerAccountRows.FirstOrDefault(account => string.Equals(account.Email, request.Email, StringComparison.OrdinalIgnoreCase))?.Id
            })
            .Where(request => request.AccountId.HasValue)
            .ToList();
        ViewBag.Agents = await db.AitsStaff.AsNoTracking().Where(staff => staff.IsActive).OrderBy(staff => staff.Name).ToListAsync();
        var memberships = await db.CustomerAgents.AsNoTracking().ToListAsync();
        ViewBag.TeamAssignments = memberships
            .GroupBy(membership => membership.ClientId)
            .ToDictionary(group => group.Key, group => group
                .GroupBy(membership => membership.SupportLevel)
                .ToDictionary(level => level.Key, level => level.Select(membership => membership.StaffId).Distinct().OrderBy(id => id).ToList()));
        return View(data);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> AssignAgents(int clientId, int[]? staffIds)
    {
        if (!await db.Companies.AnyAsync(customer => customer.Id == clientId)) return NotFound();
        var selectedIds = (staffIds ?? []).Distinct().ToList();
        if (selectedIds.Count != (staffIds?.Length ?? 0)) {
            TempData["Error"] = "An agent can only be selected once.";
            return RedirectToAction(nameof(Index));
        }
        if (selectedIds.Count > 0 && await db.AitsStaff.CountAsync(staff => selectedIds.Contains(staff.Id) && staff.IsActive) != selectedIds.Count) {
            TempData["Error"] = "Choose active agents only. Reload the page and try again.";
            return RedirectToAction(nameof(Index));
        }
        var current = await db.CustomerAgents.Where(assignment => assignment.ClientId == clientId).ToListAsync();
        db.CustomerAgents.RemoveRange(current);
        foreach (var staffId in selectedIds) db.CustomerAgents.Add(new CustomerAgent { ClientId = clientId, StaffId = staffId });
        try {
            await db.SaveChangesAsync();
            TempData["Message"] = "Customer agent assignments saved.";
        }
        catch (DbUpdateException) { TempData["Error"] = "Customer agent assignments could not be saved. Reload and try again."; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveAssignedAgents(int clientId, int[]? staffIds)
    {
        if (!await db.Companies.AnyAsync(customer => customer.Id == clientId)) return NotFound();
        var selectedIds = (staffIds ?? []).Distinct().ToList();
        if (selectedIds.Count != (staffIds?.Length ?? 0) || (selectedIds.Count > 0 && await db.AitsStaff.CountAsync(staff => selectedIds.Contains(staff.Id) && staff.IsActive) != selectedIds.Count))
            return BadRequest(new { message = "Choose active agents only." });
        var current = await db.CustomerAgents.Where(assignment => assignment.ClientId == clientId).ToListAsync();
        var currentIds = current.Select(assignment => assignment.StaffId).ToHashSet();
        db.CustomerAgents.RemoveRange(current.Where(assignment => !selectedIds.Contains(assignment.StaffId)));
        db.CustomerAgents.AddRange(selectedIds.Where(staffId => !currentIds.Contains(staffId))
            .Select(staffId => new CustomerAgent { ClientId = clientId, StaffId = staffId }));
        await db.SaveChangesAsync();
        return Json(new { message = "Saved" });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveL1Agents(int clientId, int? staffId)
    {
        if (!await db.Companies.AnyAsync(customer => customer.Id == clientId)) return NotFound();
        if (staffId.HasValue && !await db.AitsStaff.AnyAsync(staff => staff.Id == staffId.Value && staff.IsActive))
            return BadRequest(new { message = "Choose active agents only." });
        var current = await db.CustomerAgents.Where(membership => membership.ClientId == clientId).ToListAsync();
        db.CustomerAgents.RemoveRange(current.Where(membership => membership.SupportLevel == SupportLevel.L1 && membership.StaffId != staffId));
        if (staffId.HasValue) {
            db.CustomerAgents.RemoveRange(current.Where(membership => membership.StaffId == staffId.Value && membership.SupportLevel != SupportLevel.L1));
            if (!current.Any(membership => membership.StaffId == staffId.Value && membership.SupportLevel == SupportLevel.L1))
                db.CustomerAgents.Add(new CustomerAgent { ClientId = clientId, StaffId = staffId.Value, SupportLevel = SupportLevel.L1 });
        }
        await db.SaveChangesAsync();
        return Json(new { message = "Saved" });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSupportTeam(int clientId, int? l1StaffId, int? l2StaffId, int? l3StaffId)
    {
        if (!await db.Companies.AnyAsync(customer => customer.Id == clientId)) return NotFound();
        var selected = new Dictionary<SupportLevel, List<int>> {
            [SupportLevel.L1] = l1StaffId.HasValue ? [l1StaffId.Value] : [],
            [SupportLevel.L2] = l2StaffId.HasValue ? [l2StaffId.Value] : [],
            [SupportLevel.L3] = l3StaffId.HasValue ? [l3StaffId.Value] : []
        };
        var selectedIds = selected.Values.SelectMany(ids => ids).Distinct().ToList();
        if (selectedIds.Count != selected.Values.Sum(ids => ids.Count))
            return BadRequest(new { message = "Choose different agents for each support level." });
        if (selectedIds.Count > 0 && await db.AitsStaff.CountAsync(staff => selectedIds.Contains(staff.Id) && staff.IsActive) != selectedIds.Count)
            return BadRequest(new { message = "Choose active agents only." });

        var current = await db.CustomerAgents.Where(membership => membership.ClientId == clientId).ToListAsync();
        var desired = selected.SelectMany(level => level.Value.Select(staffId => (StaffId: staffId, Level: level.Key))).ToDictionary(assignment => assignment.StaffId, assignment => assignment.Level);
        db.CustomerAgents.RemoveRange(current.Where(membership => !desired.ContainsKey(membership.StaffId)));
        foreach (var membership in current) {
            if (desired.TryGetValue(membership.StaffId, out var level))
                membership.SupportLevel = level;
        }
        var existingKeys = current.Select(membership => membership.StaffId).ToHashSet();
        foreach (var assignment in desired.Where(assignment => !existingKeys.Contains(assignment.Key)))
            db.CustomerAgents.Add(new CustomerAgent { ClientId = clientId, StaffId = assignment.Key, SupportLevel = assignment.Value });
        await db.SaveChangesAsync();
        return Json(new { message = "Support team saved" });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> AssignTeam(int clientId, int[]? l1StaffIds, int[]? l2StaffIds, int[]? l3StaffIds, bool returnToDetails = false)
    {
        if (!await db.Companies.AnyAsync(customer => customer.Id == clientId)) return NotFound();
        var selected = new Dictionary<SupportLevel, List<int>> {
            [SupportLevel.L1] = (l1StaffIds ?? []).Distinct().ToList(),
            [SupportLevel.L2] = (l2StaffIds ?? []).Distinct().ToList(),
            [SupportLevel.L3] = (l3StaffIds ?? []).Distinct().ToList()
        };
        var submittedCount = (l1StaffIds?.Length ?? 0) + (l2StaffIds?.Length ?? 0) + (l3StaffIds?.Length ?? 0);
        var selectedIds = selected.Values.SelectMany(ids => ids).Distinct().ToList();
        if (submittedCount != selectedIds.Count) {
            TempData["Error"] = "Choose a different agent for each support level.";
            return RedirectToAction(nameof(Index));
        }
        if (selectedIds.Count > 0 && await db.AitsStaff.CountAsync(staff => selectedIds.Contains(staff.Id) && staff.IsActive) != selectedIds.Count) {
            TempData["Error"] = "Choose active agents only. Reload the page and try again.";
            return RedirectToAction(nameof(Index));
        }
        var desired = selected.SelectMany(assignment => assignment.Value.Select(staffId => (StaffId: staffId, Level: assignment.Key))).ToDictionary(assignment => assignment.StaffId, assignment => assignment.Level);
        var currentMemberships = await db.CustomerAgents.Where(membership => membership.ClientId == clientId).ToListAsync();
        db.CustomerAgents.RemoveRange(currentMemberships.Where(membership => !desired.ContainsKey(membership.StaffId)));
        foreach (var membership in currentMemberships) {
            if (desired.TryGetValue(membership.StaffId, out var level))
                membership.SupportLevel = level;
        }
        var currentKeys = currentMemberships.Select(membership => membership.StaffId).ToHashSet();
        foreach (var assignment in desired.Where(assignment => !currentKeys.Contains(assignment.Key)))
            db.CustomerAgents.Add(new CustomerAgent { ClientId = clientId, StaffId = assignment.Key, SupportLevel = assignment.Value });
        try {
            await db.SaveChangesAsync();
            TempData["Message"] = "L1, L2, and L3 agent assignments saved for this customer.";
        }
        catch (DbUpdateException) { TempData["Error"] = "Agent assignments could not be saved. Reload and try again."; }
        return returnToDetails ? RedirectToAction(nameof(Details), new { id = clientId }) : RedirectToAction(nameof(Index));
    }
    [Authorize(Roles = "Admin")]
    public IActionResult Create() { ViewBag.HasPrimaryLoginAccount = false; return View("Edit", new Client()); }
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Edit(int id)
    {
        var company = await db.Companies.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id);
        ViewBag.HasPrimaryLoginAccount = company is not null && await db.ClientAccounts.AsNoTracking().AnyAsync(account =>
            account.Email == company.Email && account.ClientUser != null && account.ClientUser.ClientId == id);
        return company is null ? NotFound() : View(company);
    }
    public async Task<IActionResult> Details(int id)
    {
        if (!await db.Companies.AnyAsync(c => c.Id == id)) return NotFound();
        ViewBag.ClientId = id;
        ViewBag.Agents = await db.AitsStaff.AsNoTracking().Where(staff => staff.IsActive).OrderBy(staff => staff.Name).ToListAsync();
        ViewBag.TeamAssignments = await db.CustomerAgents.AsNoTracking().Where(membership => membership.ClientId == id).ToListAsync();
        return View(store.Read());
    }
    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Admin")]
    public async Task<IActionResult> Save([Bind("Id,Name,Email,EmailDomains,Phone,GstNumber,CustomerPassword,ConfirmCustomerPassword")] Client company)
    {
        var existing = company.Id == 0 ? null : await db.Companies.FindAsync(company.Id);
        if (company.Id != 0 && existing is null) return NotFound();
        company.Name = company.Name?.Trim() ?? "";
        company.Email = company.Email?.Trim() ?? "";
        var hasPasswordInput = !string.IsNullOrEmpty(company.CustomerPassword) || !string.IsNullOrEmpty(company.ConfirmCustomerPassword);
        if (hasPasswordInput && (string.IsNullOrEmpty(company.CustomerPassword) || company.CustomerPassword.Length < 8 || company.CustomerPassword.Length > 128))
            ModelState.AddModelError("CustomerPassword", "Enter a password between 8 and 128 characters.");
        if (hasPasswordInput && company.CustomerPassword != company.ConfirmCustomerPassword)
            ModelState.AddModelError("ConfirmCustomerPassword", "The passwords do not match.");
        var domainPattern = @"^(?=.{1,253}$)(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}$";
        var validEmail = new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(company.Email);
        if (!validEmail) ModelState.AddModelError("Email", "Enter a valid primary email address. Add any extra email addresses or domains below.");
        var emailRules = (company.EmailDomains ?? "").Split(['\r', '\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(d => d.Trim().TrimStart('@').ToLowerInvariant()).Where(d => d.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (emailRules.Count == 0) ModelState.AddModelError("EmailDomains", "Enter at least one email address or domain for ticket creation.");
        var invalidRule = emailRules.FirstOrDefault(rule => rule.Contains('@')
            ? !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(rule)
            : !System.Text.RegularExpressions.Regex.IsMatch(rule, domainPattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant));
        if (invalidRule is not null) ModelState.AddModelError("EmailDomains", $"'{invalidRule}' is not a valid email address or domain.");
        if (emailRules.Any(CustomerEmailRules.IsSharedDomain))
            ModelState.AddModelError("EmailDomains", CustomerEmailRules.SharedDomainWarning);
        company.EmailDomains = string.Join("\n", emailRules);
        company.Phone = company.Phone?.Trim();
        company.GstNumber = string.IsNullOrWhiteSpace(company.GstNumber) ? null : company.GstNumber.Trim().ToUpperInvariant();
        if (company.GstNumber is not null && !System.Text.RegularExpressions.Regex.IsMatch(company.GstNumber, @"^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$", System.Text.RegularExpressions.RegexOptions.CultureInvariant))
            ModelState.AddModelError("GstNumber", "Enter a valid 15-character GSTIN (for example, 27ABCDE1234F1Z5).");
        if (await db.Companies.AnyAsync(c => c.Id != company.Id && c.Name == company.Name))
            ModelState.AddModelError("Name", "A customer with this name already exists.");

        var primaryUser = existing is null ? null : await db.ClientUsers
            .SingleOrDefaultAsync(user => user.ClientId == existing.Id && user.Email == existing.Email);
        var primaryLogin = existing is null ? null : await db.ClientAccounts.Include(account => account.ClientUser)
            .SingleOrDefaultAsync(account => account.ClientUser != null && account.ClientUser.ClientId == existing.Id &&
                (account.ClientUser.Email == existing.Email || account.Email == existing.Email));
        var primaryLoginAccountId = primaryLogin?.Id ?? 0;
        var primaryLoginUserId = primaryLogin?.DeskUserId ?? primaryUser?.Id ?? 0;
        if (await db.Accounts.AnyAsync(account => account.Email == company.Email && account.Id != primaryLoginAccountId))
            ModelState.AddModelError("Email", "This primary email is already used by another sign-in account.");
        if (await db.Users.AnyAsync(user => user.Email == company.Email && user.Id != primaryLoginUserId))
            ModelState.AddModelError("Email", "This primary email is already assigned to another user.");
        if (!ModelState.IsValid) {
            ViewBag.HasPrimaryLoginAccount = primaryLogin is not null;
            return View("Edit", company);
        }
        var entity = existing ?? company;
        if (existing is null) {
            db.Companies.Add(entity);
        }
        else { existing.Name = company.Name; existing.Email = company.Email; existing.EmailDomains = company.EmailDomains; existing.Phone = company.Phone; existing.GstNumber = company.GstNumber; }
        if (primaryLogin is not null) {
            primaryLogin.Name = company.Name;
            primaryLogin.Email = company.Email;
            primaryLogin.ClientUser!.Name = company.Name;
            primaryLogin.ClientUser.Email = company.Email;
            if (hasPasswordInput) {
                primaryLogin.PasswordHash = hasher.HashPassword(primaryLogin, company.CustomerPassword!);
                primaryLogin.SecurityStamp = Guid.NewGuid();
                primaryLogin.FailedAttempts = 0; primaryLogin.LockoutUntil = null;
            }
        }
        else if (hasPasswordInput) {
            var person = primaryUser ?? new ClientDeskUser { Name = company.Name, Email = company.Email, Department = "Customer", Client = entity };
            person.Name = company.Name; person.Email = company.Email;
            if (existing is not null) person.ClientId = existing.Id;
            var account = new ClientAccount { Name = company.Name, Email = company.Email, ClientUser = person };
            account.PasswordHash = hasher.HashPassword(account, company.CustomerPassword!);
            if (primaryUser is null) db.ClientUsers.Add(person);
            db.ClientAccounts.Add(account);
        }
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { ModelState.AddModelError("", "Unable to save. The customer may already exist or have changed. Reload and try again."); ViewBag.HasPrimaryLoginAccount = primaryLogin is not null; return View("Edit", company); }
        TempData["Message"] = "Customer saved successfully.";
        return RedirectToAction(nameof(Details), new { id = entity.Id });
    }
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Delete(int id)
    {
        var company = await db.Companies.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id);
        if (company is not null) {
            ViewBag.LinkedUserCount = await db.ClientUsers.CountAsync(user => user.ClientId == id);
            ViewBag.LinkedTicketCount = await db.Tickets.CountAsync(ticket => ticket.ClientId == id);
            ViewBag.AssignedAgentCount = await db.CustomerAgents.CountAsync(membership => membership.ClientId == id);
        }
        return company is null ? NotFound() : View(company);
    }
    [HttpPost, ActionName("Delete"), ValidateAntiForgeryToken, Authorize(Roles = "Admin")]
    public async Task<IActionResult> DeleteConfirmed(int id)
    {
        var company = await db.Companies.FindAsync(id);
        if (company is null) return NotFound();
        var users = await db.ClientUsers.Where(user => user.ClientId == id).ToListAsync();
        var userIds = users.Select(user => user.Id).ToList();
        var tickets = await db.Tickets.Where(ticket => ticket.ClientId == id).ToListAsync();
        var ticketIds = tickets.Select(ticket => ticket.Id).ToList();

        // Remove ticket children explicitly so SQL Server's NO ACTION reply-attachment
        // relationship does not conflict with the ticket's other cascading relationships.
        db.TicketAttachments.RemoveRange(await db.TicketAttachments.Where(item => ticketIds.Contains(item.TicketId)).ToListAsync());
        db.Comments.RemoveRange(await db.Comments.Where(item => ticketIds.Contains(item.TicketId)).ToListAsync());
        db.TicketActivities.RemoveRange(await db.TicketActivities.Where(item => ticketIds.Contains(item.TicketId)).ToListAsync());
        db.TicketEscalations.RemoveRange(await db.TicketEscalations.Where(item => ticketIds.Contains(item.TicketId)).ToListAsync());
        db.TicketEmailNotifications.RemoveRange(await db.TicketEmailNotifications.Where(item => ticketIds.Contains(item.TicketId)).ToListAsync());
        db.TicketPhotos.RemoveRange(await db.TicketPhotos.Where(item => ticketIds.Contains(item.TicketId)).ToListAsync());
        db.Tickets.RemoveRange(tickets);

        db.CustomerAgents.RemoveRange(await db.CustomerAgents.Where(assignment => assignment.ClientId == id).ToListAsync());
        db.ClientAccounts.RemoveRange(await db.ClientAccounts.Where(account => account.DeskUserId.HasValue && userIds.Contains(account.DeskUserId.Value)).ToListAsync());
        db.ClientUsers.RemoveRange(users);
        db.Companies.Remove(company);
        try { await db.SaveChangesAsync(); TempData["Message"] = "Customer deleted."; }
        catch (DbUpdateException) { TempData["Error"] = "The company could not be deleted because it is still in use."; }
        return RedirectToAction(nameof(Index));
    }
}
