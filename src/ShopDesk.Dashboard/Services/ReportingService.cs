using Microsoft.EntityFrameworkCore;
using ShopDesk.Dashboard.Data;
using ShopDesk.Dashboard.Domain;

namespace ShopDesk.Dashboard.Services;

public sealed record KpiSummary(
    decimal RevenueLast30Days,
    int OrdersLast30Days,
    int OrdersToday,
    int PendingOrders,
    int LowStockCount,
    decimal AverageOrderValue);

public sealed record DailyRevenue(DateOnly Day, decimal Revenue, int Orders);

public sealed record TopProduct(Guid ProductId, string Name, int UnitsSold, decimal Revenue);

/// <summary>
/// The numbers behind the dashboard, kept out of the controllers so they can be
/// tested directly and reused by a future export.
/// </summary>
public sealed class ReportingService
{
    private readonly DashboardDbContext _db;

    public ReportingService(DashboardDbContext db) => _db = db;

    public async Task<KpiSummary> GetKpisAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        var since = now.AddDays(-30);
        var today = new DateOnly(now.Year, now.Month, now.Day);

        var recent = await _db.Orders.AsNoTracking()
            .Where(o => o.CreatedAt >= since && o.Status != OrderStatus.Cancelled)
            .Select(o => new { o.CreatedAt, o.Total, o.Status })
            .ToListAsync(ct);

        var lowStock = await _db.Products.AsNoTracking()
            .CountAsync(p => p.IsActive && p.StockQuantity <= p.LowStockThreshold, ct);

        var pending = await _db.Orders.AsNoTracking().CountAsync(o => o.Status == OrderStatus.Pending, ct);

        var ordersToday = recent.Count(o => DateOnly.FromDateTime(o.CreatedAt.UtcDateTime) == today);
        var revenue = recent.Sum(o => o.Total);

        return new KpiSummary(
            RevenueLast30Days: revenue,
            OrdersLast30Days: recent.Count,
            OrdersToday: ordersToday,
            PendingOrders: pending,
            LowStockCount: lowStock,
            AverageOrderValue: recent.Count == 0 ? 0m : decimal.Round(revenue / recent.Count, 2));
    }

    /// <summary>
    /// Revenue per day for the last <paramref name="days"/> days, including days with
    /// no orders so the chart has an honest, gap-free timeline.
    /// </summary>
    public async Task<IReadOnlyList<DailyRevenue>> GetRevenueByDayAsync(int days, DateTimeOffset now, CancellationToken ct = default)
    {
        var since = now.AddDays(-(days - 1)).Date;
        var from = new DateTimeOffset(since, TimeSpan.Zero);

        var orders = await _db.Orders.AsNoTracking()
            .Where(o => o.CreatedAt >= from && o.Status != OrderStatus.Cancelled)
            .Select(o => new { o.CreatedAt, o.Total })
            .ToListAsync(ct);

        var byDay = orders
            .GroupBy(o => DateOnly.FromDateTime(o.CreatedAt.UtcDateTime))
            .ToDictionary(g => g.Key, g => (Revenue: g.Sum(x => x.Total), Count: g.Count()));

        var result = new List<DailyRevenue>(days);
        for (var offset = days - 1; offset >= 0; offset--)
        {
            var day = DateOnly.FromDateTime(now.UtcDateTime).AddDays(-offset);
            byDay.TryGetValue(day, out var bucket);
            result.Add(new DailyRevenue(day, bucket.Revenue, bucket.Count));
        }

        return result;
    }

    public async Task<IReadOnlyList<TopProduct>> GetTopProductsAsync(int take, CancellationToken ct = default)
    {
        var rows = await _db.OrderItems.AsNoTracking()
            .Where(i => i.Order!.Status != OrderStatus.Cancelled)
            .Select(i => new { i.ProductId, i.ProductName, i.Quantity, i.UnitPrice })
            .ToListAsync(ct);

        return rows
            .GroupBy(r => new { r.ProductId, r.ProductName })
            .Select(g => new TopProduct(g.Key.ProductId, g.Key.ProductName, g.Sum(x => x.Quantity), g.Sum(x => x.Quantity * x.UnitPrice)))
            .OrderByDescending(p => p.Revenue)
            .Take(take)
            .ToList();
    }

    public async Task<IReadOnlyList<Product>> GetLowStockAsync(int take, CancellationToken ct = default) =>
        await _db.Products.AsNoTracking()
            .Where(p => p.IsActive && p.StockQuantity <= p.LowStockThreshold)
            .OrderBy(p => p.StockQuantity)
            .Take(take)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<Order>> GetRecentOrdersAsync(int take, CancellationToken ct = default) =>
        await _db.Orders.AsNoTracking()
            .Include(o => o.Items)
            .OrderByDescending(o => o.CreatedAt)
            .Take(take)
            .ToListAsync(ct);
}
