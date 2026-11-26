using System.ComponentModel.DataAnnotations;

namespace Help_Desk.Models;

public sealed class GstSettingsViewModel
{
    [Required, StringLength(500)]
    public string BaseUrl { get; set; } = "https://vcipl.frappe.cloud";
    [StringLength(500)]
    public string? ApiKey { get; set; }
    [StringLength(500)]
    public string? SecretKey { get; set; }
    public bool HasApiKey { get; set; }
    public bool HasSecretKey { get; set; }
}
