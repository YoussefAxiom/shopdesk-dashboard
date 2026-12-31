using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ShopDesk.Dashboard.Models;
using ShopDesk.Dashboard.Services;

namespace ShopDesk.Dashboard.Controllers;

[Authorize]
public class HomeController : Controller
{
    private readonly ReportingService _reporting;

    public HomeController(ReportingService reporting) => _reporting = reporting;

    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;

        var model = new DashboardViewModel
        {
            Kpis = await _reporting.GetKpisAsync(now, ct),
            Revenue = await _reporting.GetRevenueByDayAsync(14, now, ct),
            TopProducts = await _reporting.GetTopProductsAsync(5, ct),
            LowStock = await _reporting.GetLowStockAsync(6, ct),
            RecentOrders = await _reporting.GetRecentOrdersAsync(8, ct)
        };

        return View(model);
    }

    [AllowAnonymous]
    public IActionResult Error() => View();
}
