using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShopDesk.Dashboard.Data;
using ShopDesk.Dashboard.Domain;
using ShopDesk.Dashboard.Models;

namespace ShopDesk.Dashboard.Controllers;

[Authorize]
public class OrdersController : Controller
{
    private readonly DashboardDbContext _db;

    public OrdersController(DashboardDbContext db) => _db = db;

    public async Task<IActionResult> Index(string? status, CancellationToken ct)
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

        var orders = await query.OrderByDescending(o => o.CreatedAt).Take(100).ToListAsync(ct);
        var pending = await _db.Orders.CountAsync(o => o.Status == OrderStatus.Pending, ct);

        return View(new OrdersIndexViewModel { Status = filter, Orders = orders, Pending = pending });
    }

    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        var order = await _db.Orders.AsNoTracking().Include(o => o.Items).SingleOrDefaultAsync(o => o.Id == id, ct);
        return order is null ? NotFound() : View(order);
    }

    [HttpPost]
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

        if (!OrderStatusTransitions.CanTransition(order.Status, target))
        {
            TempData["Error"] = $"An order cannot move from {order.Status} to {target}.";
            return RedirectToAction(nameof(Details), new { id });
        }

        if (target == OrderStatus.Cancelled)
        {
            var productIds = order.Items.Select(i => i.ProductId).ToList();
            var products = await _db.Products.Where(p => productIds.Contains(p.Id)).ToListAsync(ct);
            foreach (var item in order.Items)
            {
                var product = products.SingleOrDefault(p => p.Id == item.ProductId);
                if (product is not null)
                {
                    product.StockQuantity += item.Quantity;
                }
            }
        }

        order.Status = target;
        await _db.SaveChangesAsync(ct);

        TempData["Message"] = $"Order {order.OrderNumber} is now {target}.";
        return RedirectToAction(nameof(Details), new { id });
    }
}
