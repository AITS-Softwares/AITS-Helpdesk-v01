using System.Net.Mail;
using Help_Desk.Data;
using Help_Desk.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Help_Desk.Services;

public class TicketCreatedEmails(HelpDeskDbContext db, IOptionsMonitor<TicketEmailOptions> options)
{
    public async Task<int> QueueAsync(Ticket ticket, TicketEmailKind kind = TicketEmailKind.Created, bool includeCustomerConfirmation = false)
    {
        if (!options.CurrentValue.Enabled) return 0;
        var targetLevel = ticket.SupportLevel;
        var recipients = await db.CustomerAgents.AsNoTracking()
            .Where(m => m.ClientId == ticket.ClientId && m.SupportLevel == targetLevel && m.Staff!.IsActive &&
                db.InternalAccounts.Any(a => a.DeskUserId == m.StaffId && a.Role == AccountRole.AitsUser && a.IsApproved && a.IsActive && a.Email == m.Staff.Email))
            .Select(m => new { m.StaffId, m.Staff!.Email }).ToListAsync();
        var queued = 0;
        foreach (var recipient in recipients.DistinctBy(r => r.Email.Trim(), StringComparer.OrdinalIgnoreCase)) {
            if (!MailAddress.TryCreate(recipient.Email.Trim(), out var address)) continue;
            if (ticket.Id > 0 && await db.TicketEmailNotifications.AnyAsync(n => n.TicketId == ticket.Id && n.StaffId == recipient.StaffId && n.Kind == kind && n.TargetLevel == targetLevel)) continue;
            db.TicketEmailNotifications.Add(new TicketEmailNotification {
                Kind = kind, AlertDueAt = kind == TicketEmailKind.AutoEscalated ? DateTime.UtcNow : DateTime.MinValue,
                TargetLevel = targetLevel, Ticket = ticket, StaffId = recipient.StaffId, CompanyId = ticket.ClientId,
                RecipientEmail = address.Address
            });
            queued++;
        }
        if (kind == TicketEmailKind.Created && includeCustomerConfirmation &&
            MailAddress.TryCreate(ticket.Requester?.Email?.Trim(), out var customerAddress) && customerAddress is not null) {
            db.TicketEmailNotifications.Add(new TicketEmailNotification {
                Kind = TicketEmailKind.CustomerCreated,
                TargetLevel = targetLevel,
                Ticket = ticket,
                CompanyId = ticket.ClientId,
                RecipientEmail = customerAddress.Address
            });
        }
        return queued;
    }
}

