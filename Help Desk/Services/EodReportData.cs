using Help_Desk.Data;
using Help_Desk.Models;
using Microsoft.EntityFrameworkCore;

namespace Help_Desk.Services;

public class EodReportData(HelpDeskDbContext db)
{
    public async Task<EodTicketReportViewModel> BuildAsync(string? search = null, int? clientId = null,
        int? assigneeId = null, TicketPriority? priority = null, DateOnly? createdFrom = null, DateOnly? createdTo = null,
        CancellationToken cancellationToken = default)
    {
        var tickets = db.Tickets.AsNoTracking().Where(ticket => ticket.Status == TicketStatus.Open || ticket.Status == TicketStatus.InProgress);
        if (!string.IsNullOrWhiteSpace(search)) {
            var term = search.Trim();
            var ticketId = int.TryParse(term.TrimStart('#'), out var id) ? id : 0;
            tickets = tickets.Where(ticket => ticket.Id == ticketId || ticket.Title.Contains(term) || ticket.Description.Contains(term) ||
                ticket.Client!.Name.Contains(term) || (ticket.Assignee != null && ticket.Assignee.Name.Contains(term)));
        }
        if (clientId.HasValue) tickets = tickets.Where(ticket => ticket.ClientId == clientId.Value);
        if (assigneeId.HasValue) tickets = tickets.Where(ticket => ticket.AssigneeId == assigneeId.Value);
        if (priority.HasValue) tickets = tickets.Where(ticket => ticket.Priority == priority.Value);
        if (createdFrom.HasValue) {
            var start = createdFrom.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            tickets = tickets.Where(ticket => ticket.CreatedAt >= start);
        }
        if (createdTo.HasValue) {
            var end = createdTo.Value.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            tickets = tickets.Where(ticket => ticket.CreatedAt < end);
        }

        return new EodTicketReportViewModel {
            Tickets = await tickets.Include(ticket => ticket.Client).Include(ticket => ticket.Requester)
                .Include(ticket => ticket.Assignee).OrderByDescending(ticket => ticket.Priority).ThenBy(ticket => ticket.CreatedAt).ToListAsync(cancellationToken),
            Clients = await db.Companies.AsNoTracking().OrderBy(client => client.Name).ToListAsync(cancellationToken),
            Agents = await db.AitsStaff.AsNoTracking().Where(agent => agent.IsActive).OrderBy(agent => agent.Name).ToListAsync(cancellationToken),
            Search = search, ClientId = clientId, AssigneeId = assigneeId, Priority = priority,
            CreatedFrom = createdFrom, CreatedTo = createdTo
        };
    }
}
