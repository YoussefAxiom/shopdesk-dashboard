using Microsoft.EntityFrameworkCore;
using ShopDesk.Dashboard.Data;
using ShopDesk.Dashboard.Domain;

namespace ShopDesk.Dashboard.Services;

public sealed record OrderLine(Guid ProductId, int Quantity);

public sealed record CreateOrderResult(Order? Order, string? Error);

/// <summary>
/// The one place that moves stock. Stock leaves when an order is created and comes
/// back only when that same order is cancelled, so the two can never drift apart.
/// </summary>
public sealed class OrderService
{
    private readonly DashboardDbContext _db;
    private readonly ShopClock _clock;

    public OrderService(DashboardDbContext db, ShopClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<CreateOrderResult> CreateAsync(
        string customerName,
        string customerPhone,
        IReadOnlyList<OrderLine> lines,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        if (lines.Count == 0)
        {
            return new CreateOrderResult(null, "An order needs at least one line.");
        }

        var ids = lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await _db.Products.Where(p => ids.Contains(p.Id) && p.IsActive).ToListAsync(ct);

        foreach (var line in lines)
        {
            var product = products.SingleOrDefault(p => p.Id == line.ProductId);
            if (product is null)
            {
                return new CreateOrderResult(null, "One of the products is no longer available.");
            }

            if (line.Quantity <= 0)
            {
                return new CreateOrderResult(null, "Quantities must be positive.");
            }

            if (product.StockQuantity < line.Quantity)
            {
                return new CreateOrderResult(null, $"Not enough stock for {product.Name}.");
            }
        }

        var order = new Order
        {
            OrderNumber = $"ORD-{now:yyyyMMddHHmmss}-{Random.Shared.Next(1000, 9999)}",
            CustomerName = customerName.Trim(),
            CustomerPhone = customerPhone.Trim(),
            Status = OrderStatus.Pending,
            CreatedAt = now,
            StockDeducted = true
        };

        foreach (var line in lines)
        {
            var product = products.Single(p => p.Id == line.ProductId);
            product.StockQuantity -= line.Quantity;
            order.Items.Add(new OrderItem
            {
                ProductId = product.Id,
                ProductName = product.Name,
                UnitPrice = product.Price,
                Quantity = line.Quantity
            });
        }

        order.Total = Money.Round(order.Items.Sum(i => i.LineTotal));
        _db.Orders.Add(order);
        await _db.SaveChangesAsync(ct);
        return new CreateOrderResult(order, null);
    }

    /// <summary>
    /// Moves an order to <paramref name="target"/> if the state machine allows it.
    /// Cancelling puts the stock back only for orders that took it, and only once.
    /// </summary>
    public async Task<string?> ChangeStatusAsync(Order order, OrderStatus target, CancellationToken ct = default)
    {
        if (!OrderStatusTransitions.CanTransition(order.Status, target))
        {
            return $"An order cannot move from {order.Status} to {target}.";
        }

        if (target == OrderStatus.Cancelled && order.StockDeducted)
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

            order.StockDeducted = false;
        }

        order.Status = target;
        order.Version++;
        return null;
    }
}
