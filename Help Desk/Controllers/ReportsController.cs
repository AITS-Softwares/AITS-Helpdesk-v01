using System.Text;
using Help_Desk.Data;
using Help_Desk.Models;
using Help_Desk.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Help_Desk.Controllers;

[Authorize(Roles = "Admin")]
public class ReportsController(HelpDeskDbContext db, EodReportData reports) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? search, int? clientId, int? assigneeId, TicketPriority? priority,
        DateOnly? createdFrom, DateOnly? createdTo, CancellationToken cancellationToken)
        => View(await reports.BuildAsync(search, clientId, assigneeId, priority, createdFrom, createdTo, cancellationToken));

    [HttpGet]
    public async Task<IActionResult> Export(string? search, int? clientId, int? assigneeId, TicketPriority? priority,
        DateOnly? createdFrom, DateOnly? createdTo, CancellationToken cancellationToken)
    {
        var report = await reports.BuildAsync(search, clientId, assigneeId, priority, createdFrom, createdTo, cancellationToken);
        return File(Encoding.UTF8.GetBytes(EodReportDelivery.RenderCsv(report)), "text/csv", $"eod-support-report-{DateTime.UtcNow:yyyy-MM-dd}.csv");
    }

    [HttpGet]
    public async Task<IActionResult> Settings(CancellationToken cancellationToken)
    {
        var settings = await db.Set<EodReportSettings>().AsNoTracking().SingleOrDefaultAsync(item => item.Id == 1, cancellationToken) ?? new EodReportSettings();
        return View(new EodReportSettingsViewModel { Enabled = settings.Enabled, RecipientEmails = settings.RecipientEmails, SendTime = settings.SendTime, LastSentAt = settings.LastSentAt });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Settings(EodReportSettingsViewModel model, CancellationToken cancellationToken)
    {
        model.RecipientEmails ??= "";
        var recipients = EodReportDelivery.ParseRecipients(model.RecipientEmails);
        var submitted = model.RecipientEmails.Split(['\r', '\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (submitted.Length != recipients.Count) ModelState.AddModelError(nameof(model.RecipientEmails), "Enter valid email addresses separated by commas, semicolons, or new lines.");
        if (model.Enabled && recipients.Count == 0) ModelState.AddModelError(nameof(model.RecipientEmails), "Add at least one recipient before enabling daily delivery.");
        if (!ModelState.IsValid) return View(model);

        var settings = await db.Set<EodReportSettings>().SingleOrDefaultAsync(item => item.Id == 1, cancellationToken);
        if (settings is null) { settings = new EodReportSettings(); db.Add(settings); }
        settings.Enabled = model.Enabled;
        settings.RecipientEmails = string.Join("; ", recipients);
        settings.SendTime = model.SendTime;
        await db.SaveChangesAsync(cancellationToken);
        TempData["Message"] = "EOD report delivery settings saved.";
        return RedirectToAction(nameof(Settings));
    }
}
