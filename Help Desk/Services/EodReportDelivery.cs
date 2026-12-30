using System.Net.Mail;
using System.Net.Mime;
using System.Text;
using Help_Desk.Data;
using Help_Desk.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Help_Desk.Services;

public class EodReportDelivery(HelpDeskDbContext db, EodReportData reports, IOptionsMonitor<TicketEmailOptions> emailOptions,
    SupportMailboxTransport mailbox)
{
    public async Task SendIfDueAsync(CancellationToken cancellationToken)
    {
        if (!emailOptions.CurrentValue.Enabled) return;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync("DECLARE @result int; EXEC @result = sys.sp_getapplock @Resource=N'Aits.EodReportDelivery', @LockMode=N'Exclusive', @LockOwner=N'Transaction', @LockTimeout=10000; IF @result < 0 THROW 51000, 'EOD report delivery is busy.', 1;", cancellationToken);
        var settings = await db.Set<EodReportSettings>().SingleOrDefaultAsync(setting => setting.Id == 1, cancellationToken);
        if (settings is null || !settings.Enabled) return;

        var indiaNow = TicketTiming.ToIndiaTime(DateTime.UtcNow);
        var reportDate = DateOnly.FromDateTime(indiaNow);
        if (settings.LastSentOn == reportDate || indiaNow.TimeOfDay < settings.SendTime.ToTimeSpan()) return;
        var recipients = ParseRecipients(settings.RecipientEmails);
        if (recipients.Count == 0) return;

        var report = await reports.BuildAsync(cancellationToken: cancellationToken);
        await SendAsync(report, reportDate, recipients, cancellationToken);
        settings.LastSentOn = reportDate;
        settings.LastSentAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task SendAsync(EodTicketReportViewModel report, DateOnly reportDate, IReadOnlyCollection<string> recipients, CancellationToken cancellationToken)
    {
        var settings = emailOptions.CurrentValue;
        var from = string.IsNullOrWhiteSpace(settings.FromAddress) ? settings.UserName : settings.FromAddress;
        if (!MailAddress.TryCreate(from, out var sender)) throw new InvalidOperationException("A valid sender address is required for EOD report delivery.");

        using var message = new MailMessage { From = new MailAddress(sender.Address, settings.FromName), Subject = $"EOD Support Report — {reportDate:dd MMM yyyy}", Body = RenderText(report, reportDate), IsBodyHtml = false };
        foreach (var recipient in recipients) message.To.Add(recipient);
        message.AlternateViews.Add(TicketEmailHtml.CreateView(RenderHtml(report, reportDate)));
        var csv = new Attachment(new MemoryStream(Encoding.UTF8.GetBytes(RenderCsv(report))), new ContentType("text/csv") { Name = $"eod-support-report-{reportDate:yyyy-MM-dd}.csv" });
        message.Attachments.Add(csv);

        await mailbox.SendAsync(settings, message, cancellationToken);
    }

    public static List<string> ParseRecipients(string? value) => (value ?? "").Split(['\r', '\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(email => MailAddress.TryCreate(email, out var address) ? address.Address : null).Where(email => email is not null)
        .Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public static string RenderCsv(EodTicketReportViewModel report)
    {
        static string Q(string? value) => '"' + (value ?? "").Replace("\"", "\"\"") + '"';
        var csv = new StringBuilder("Ticket,Status,Priority,Support level,Customer,Requester,Requester email,Assigned agent,Created IST,Last updated IST,Resolution due IST,Age\r\n");
        foreach (var ticket in report.Tickets) csv.AppendJoin(',', Q($"#{ticket.Id:D4}"), Q(ticket.Status.ToString()), Q(ticket.Priority.ToString()), Q(ticket.SupportLevel.ToString()),
            Q(ticket.Client?.Name), Q(ticket.Requester?.Name), Q(ticket.Requester?.Email), Q(ticket.Assignee?.Name),
            Q(TicketTiming.ToIndiaTime(ticket.CreatedAt).ToString("dd MMM yyyy hh:mm tt")), Q(TicketTiming.ToIndiaTime(ticket.UpdatedAt).ToString("dd MMM yyyy hh:mm tt")),
            Q(TicketTiming.ToIndiaTime(TicketTiming.DueAt(ticket)).ToString("dd MMM yyyy hh:mm tt")), Q(TicketTiming.Duration(DateTime.UtcNow - ticket.CreatedAt))).Append("\r\n");
        return csv.ToString();
    }

    private static string RenderText(EodTicketReportViewModel report, DateOnly date) => $"AITS Helpdesk EOD Support Report — {date:dd MMM yyyy}\n\nOpen tickets: {report.Tickets.Count(ticket => ticket.Status == TicketStatus.Open)}\nIn progress: {report.Tickets.Count(ticket => ticket.Status == TicketStatus.InProgress)}\nTotal active: {report.Tickets.Count}\n\nA CSV file with the full ticket list is attached.";

    private static string RenderHtml(EodTicketReportViewModel report, DateOnly date)
    {
        var open = report.Tickets.Count(ticket => ticket.Status == TicketStatus.Open);
        var progress = report.Tickets.Count(ticket => ticket.Status == TicketStatus.InProgress);
        var details = new List<(string Label, string Value)> { ("Open tickets", open.ToString()), ("In progress", progress.ToString()), ("Total active", report.Tickets.Count.ToString()), ("Generated (IST)", TicketTiming.ToIndiaTime(DateTime.UtcNow).ToString("dd MMM yyyy, hh:mm tt")) };
        return TicketEmailHtml.Render("End-of-day support report", "This report includes all open and in-progress tickets at the scheduled end-of-day time. The complete ticket list is attached as a CSV file.", details, footer: $"Report date: {date:dd MMM yyyy} · AITS Support Workspace");
    }
}
