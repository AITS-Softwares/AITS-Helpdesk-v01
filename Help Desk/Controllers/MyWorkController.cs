using Help_Desk.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace Help_Desk.Controllers;
[Authorize(Roles = "AitsUser")]
public class MyWorkController(CurrentAccess access) : Controller
{
    public async Task<IActionResult> Index(int? companyId)
    {
        var list = await access.TicketCompanies.AsNoTracking().OrderBy(customer => customer.Name).ToListAsync();
        ViewBag.Companies = list;
        ViewBag.CompanyId = companyId;
        return View(companyId.HasValue ? list.Where(customer => customer.Id == companyId).ToList() : list);
    }
}
