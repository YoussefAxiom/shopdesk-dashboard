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
    /// <summary>The window every "last 30 days" number on the dashboard covers.</summary>
    public const int RevenueWindowDays = 30;

    private readonly DashboardDbContext _db;
    private readonly ShopClock _clock;

    public ReportingService(DashboardDbContext db, ShopClock clock)
    {
        _db = db;
        _clock = clock;
    }

    /// <summary>
    /// Money counts as revenue only once it has been paid for. A pending order is a
    /// promise, and a cancelled one never happened, so neither is revenue.
    /// </summary>
    public static bool CountsAsRevenue(OrderStatus status) =>
        status is OrderStatus.Paid or OrderStatus.Shipped;

    public async Task<KpiSummary> GetKpisAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        // The window is the shop's last 30 calendar days, today included.
        var since = _clock.StartOfWindow(now, RevenueWindowDays);
        var today = _clock.DateOf(now);

        var recent = await _db.Orders.AsNoTracking()
            .Where(o => o.CreatedAt >= since && o.Status != OrderStatus.Cancelled)
            .Select(o => new { o.CreatedAt, o.Total, o.Status })
            .ToListAsync(ct);

        var lowStock = await _db.Products.AsNoTracking()
            .CountAsync(p => p.IsActive && p.StockQuantity <= p.LowStockThreshold, ct);

        var pending = await _db.Orders.AsNoTracking().CountAsync(o => o.Status == OrderStatus.Pending, ct);

        var ordersToday = recent.Count(o => _clock.DateOf(o.CreatedAt) == today);
        var revenueOrders = recent.Where(o => CountsAsRevenue(o.Status)).ToList();
        var revenue = revenueOrders.Sum(o => o.Total);

        return new KpiSummary(
            RevenueLast30Days: revenue,
            OrdersLast30Days: recent.Count,
            OrdersToday: ordersToday,
            PendingOrders: pending,
            LowStockCount: lowStock,
            AverageOrderValue: revenueOrders.Count == 0
                ? 0m
                : Money.Round(revenue / revenueOrders.Count));
    }

    /// <summary>
    /// Revenue per shop day for the last <paramref name="days"/> days, including days with
    /// no orders so the chart has an honest, gap-free timeline.
    /// </summary>
    public async Task<IReadOnlyList<DailyRevenue>> GetRevenueByDayAsync(int days, DateTimeOffset now, CancellationToken ct = default)
    {
        if (days < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(days), "The window must cover at least one day.");
        }

        var from = _clock.StartOfWindow(now, days);

        var orders = await _db.Orders.AsNoTracking()
            .Where(o => o.CreatedAt >= from && o.Status != OrderStatus.Cancelled)
            .Select(o => new { o.CreatedAt, o.Total, o.Status })
            .ToListAsync(ct);

        var byDay = orders
            .Where(o => CountsAsRevenue(o.Status))
            .GroupBy(o => _clock.DateOf(o.CreatedAt))
            .ToDictionary(g => g.Key, g => (Revenue: g.Sum(x => x.Total), Count: g.Count()));

        var today = _clock.DateOf(now);
        var result = new List<DailyRevenue>(days);
        for (var offset = days - 1; offset >= 0; offset--)
        {
            var day = today.AddDays(-offset);
            byDay.TryGetValue(day, out var bucket);
            result.Add(new DailyRevenue(day, bucket.Revenue, bucket.Count));
        }

        return result;
    }

    /// <summary>
    /// Best sellers over a window, not all time: an old hit should not outrank what the
    /// shop is actually selling now.
    /// </summary>
    public async Task<IReadOnlyList<TopProduct>> GetTopProductsAsync(
        int take,
        DateTimeOffset now,
        int windowDays = RevenueWindowDays,
        CancellationToken ct = default)
    {
        var from = _clock.StartOfWindow(now, windowDays);

        var rows = await _db.OrderItems.AsNoTracking()
            .Where(i => i.Order!.CreatedAt >= from && i.Order.Status != OrderStatus.Cancelled)
            .Select(i => new { i.ProductId, i.ProductName, i.Quantity, i.UnitPrice, i.Order!.Status })
            .ToListAsync(ct);

        return rows
            .Where(r => CountsAsRevenue(r.Status))
            .GroupBy(r => new { r.ProductId, r.ProductName })
            .Select(g => new TopProduct(
                g.Key.ProductId,
                g.Key.ProductName,
                g.Sum(x => x.Quantity),
                Money.Round(g.Sum(x => x.Quantity * x.UnitPrice))))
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
