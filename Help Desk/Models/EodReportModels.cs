using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;

namespace Help_Desk.Models;

public class EodReportSettings
{
    public int Id { get; set; } = 1;
    public bool Enabled { get; set; }
    [Required, StringLength(2000)] public string RecipientEmails { get; set; } = "";
    public TimeOnly SendTime { get; set; } = new(18, 0);
    public DateOnly? LastSentOn { get; set; }
    public DateTime? LastSentAt { get; set; }

}

public class EodReportSettingsViewModel
{
    public bool Enabled { get; set; }
    [Required(ErrorMessage = "Add at least one recipient email address.")]
    [StringLength(2000)] public string RecipientEmails { get; set; } = "";
    [Required] public TimeOnly SendTime { get; set; } = new(18, 0);
    [ValidateNever] public DateTime? LastSentAt { get; set; }
}

public class EodTicketReportViewModel
{
    public List<Ticket> Tickets { get; set; } = [];
    public List<Client> Clients { get; set; } = [];
    public List<AitsStaffUser> Agents { get; set; } = [];
    public string? Search { get; set; }
    public int? ClientId { get; set; }
    public int? AssigneeId { get; set; }
    public TicketPriority? Priority { get; set; }
    public DateOnly? CreatedFrom { get; set; }
    public DateOnly? CreatedTo { get; set; }
    public DateTime GeneratedAt { get; set; } = DateTime.UtcNow;
}
