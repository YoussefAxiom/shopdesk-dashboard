using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ShopDesk.Dashboard.Models;
using ShopDesk.Dashboard.Services;

namespace ShopDesk.Dashboard.Controllers;

[Authorize]
public class HomeController : Controller
{
    private readonly ReportingService _reporting;
    private readonly ShopClock _clock;

    public HomeController(ReportingService reporting, ShopClock clock)
    {
        _reporting = reporting;
        _clock = clock;
    }

    public async Task<IActionResult> Index(CancellationToken ct)
    {
        // One instant for the whole page, so every number describes the same moment.
        var now = _clock.ToShop(DateTimeOffset.UtcNow);

        var model = new DashboardViewModel
        {
            Kpis = await _reporting.GetKpisAsync(now, ct),
            Revenue = await _reporting.GetRevenueByDayAsync(14, now, ct),
            TopProducts = await _reporting.GetTopProductsAsync(5, now, ReportingService.RevenueWindowDays, ct),
            LowStock = await _reporting.GetLowStockAsync(6, ct),
            RecentOrders = await _reporting.GetRecentOrdersAsync(8, ct)
        };

        return View(model);
    }

    [AllowAnonymous]
    public IActionResult Error() => View();
}
