using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShopDesk.Dashboard.Data;
using ShopDesk.Dashboard.Domain;
using ShopDesk.Dashboard.Models;
using ShopDesk.Dashboard.Services;

namespace ShopDesk.Dashboard.Controllers;

[Authorize]
public class OrdersController : Controller
{
    /// <summary>One page of orders. A shop with years of orders must not load them all.</summary>
    public const int PageSize = 25;

    private readonly DashboardDbContext _db;
    private readonly OrderService _orders;

    public OrdersController(DashboardDbContext db, OrderService orders)
    {
        _db = db;
        _orders = orders;
    }

    public async Task<IActionResult> Index(string? status, int page = 1, CancellationToken ct = default)
    {
        OrderStatus? filter = null;
        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<OrderStatus>(status, ignoreCase: true, out var parsed))
        {
            filter = parsed;
        }

        var query = _db.Orders.AsNoTracking().Include(o => o.Items).AsQueryable();
        if (filter is not null)
        {
            query = query.Where(o => o.Status == filter);
        }

        var total = await query.CountAsync(ct);
        var pages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
        var current = Math.Clamp(page, 1, pages);

        var orders = await query
            .OrderByDescending(o => o.CreatedAt)
            .Skip((current - 1) * PageSize)
            .Take(PageSize)
            .ToListAsync(ct);

        var pending = await _db.Orders.CountAsync(o => o.Status == OrderStatus.Pending, ct);

        return View(new OrdersIndexViewModel
        {
            Status = filter,
            Orders = orders,
            Pending = pending,
            Page = current,
            Pages = pages,
            Total = total
        });
    }

    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        var order = await _db.Orders.AsNoTracking().Include(o => o.Items).SingleOrDefaultAsync(o => o.Id == id, ct);
        return order is null ? NotFound() : View(order);
    }

    [HttpPost]
    [Authorize(Policy = Policies.CanWrite)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangeStatus(Guid id, string status, CancellationToken ct)
    {
        if (!Enum.TryParse<OrderStatus>(status, ignoreCase: true, out var target))
        {
            TempData["Error"] = "Unknown order status.";
            return RedirectToAction(nameof(Details), new { id });
        }

        var order = await _db.Orders.Include(o => o.Items).SingleOrDefaultAsync(o => o.Id == id, ct);
        if (order is null)
        {
            return NotFound();
        }

        var error = await _orders.ChangeStatusAsync(order, target, ct);
        if (error is not null)
        {
            TempData["Error"] = error;
            return RedirectToAction(nameof(Details), new { id });
        }

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            TempData["Error"] = $"Order {order.OrderNumber} was changed by someone else. Reload and try again.";
            return RedirectToAction(nameof(Details), new { id });
        }

        TempData["Message"] = $"Order {order.OrderNumber} is now {target}.";
        return RedirectToAction(nameof(Details), new { id });
    }
}
