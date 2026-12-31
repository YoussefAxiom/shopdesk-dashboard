using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ShopDesk.Dashboard.Data;
using ShopDesk.Dashboard.Domain;
using ShopDesk.Dashboard.Services;

namespace ShopDesk.Dashboard.Tests;

/// <summary>
/// The rules the review asked for, each one pinned by a test so it cannot quietly
/// change back: what counts as revenue, which days the window covers, whose clock
/// decides "today", and how money rounds.
/// </summary>
public class ReportingRulesTests : IClassFixture<DashboardFactory>
{
    private readonly DashboardFactory _factory;

    public ReportingRulesTests(DashboardFactory factory) => _factory = factory;

    private static Order Paid(decimal total, DateTimeOffset at) => new()
    {
        OrderNumber = $"T-{Guid.NewGuid():N}"[..12],
        CustomerName = "Test",
        CustomerPhone = "000",
        Status = OrderStatus.Paid,
        Total = total,
        CreatedAt = at
    };

    [Fact]
    public async Task Pending_orders_are_not_counted_as_revenue()
    {
        var now = new DateTimeOffset(2026, 12, 31, 9, 0, 0, TimeSpan.Zero);

        var kpis = await _factory.InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<DashboardDbContext>();
            db.OrderItems.RemoveRange(db.OrderItems);
            db.Orders.RemoveRange(db.Orders);
            await db.SaveChangesAsync();

            db.Orders.Add(Paid(100m, now.AddHours(-2)));
            var pending = Paid(999m, now.AddHours(-1));
            pending.Status = OrderStatus.Pending;
            db.Orders.Add(pending);
            await db.SaveChangesAsync();

            return await services.GetRequiredService<ReportingService>().GetKpisAsync(now);
        });

        Assert.Equal(100m, kpis.RevenueLast30Days);
        Assert.Equal(2, kpis.OrdersLast30Days);
    }

    [Fact]
    public async Task The_window_is_thirty_shop_days_including_today()
    {
        var now = new DateTimeOffset(2026, 12, 31, 9, 0, 0, TimeSpan.Zero);

        var kpis = await _factory.InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<DashboardDbContext>();
            db.OrderItems.RemoveRange(db.OrderItems);
            db.Orders.RemoveRange(db.Orders);
            await db.SaveChangesAsync();

            db.Orders.Add(Paid(100m, now.AddDays(-29)));
            db.Orders.Add(Paid(200m, now.AddDays(-30)));
            await db.SaveChangesAsync();

            return await services.GetRequiredService<ReportingService>().GetKpisAsync(now);
        });

        Assert.Equal(100m, kpis.RevenueLast30Days);
    }

    [Fact]
    public async Task Orders_today_follows_the_shop_timezone_not_utc()
    {
        // 22:30 UTC on the 31st is 00:30 on the 1st in Cairo (UTC+2).
        var orderTime = new DateTimeOffset(2026, 12, 31, 22, 30, 0, TimeSpan.Zero);
        var now = new DateTimeOffset(2026, 12, 31, 23, 0, 0, TimeSpan.Zero);

        var kpis = await _factory.InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<DashboardDbContext>();
            db.OrderItems.RemoveRange(db.OrderItems);
            db.Orders.RemoveRange(db.Orders);
            await db.SaveChangesAsync();

            db.Orders.Add(Paid(50m, orderTime));
            await db.SaveChangesAsync();

            return await services.GetRequiredService<ReportingService>().GetKpisAsync(now);
        });

        Assert.Equal(1, kpis.OrdersToday);
    }

    [Fact]
    public async Task Best_sellers_ignore_orders_outside_the_window()
    {
        var now = new DateTimeOffset(2026, 12, 31, 9, 0, 0, TimeSpan.Zero);

        var top = await _factory.InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<DashboardDbContext>();
            db.OrderItems.RemoveRange(db.OrderItems);
            db.Orders.RemoveRange(db.Orders);
            await db.SaveChangesAsync();

            var product = await db.Products.FirstAsync();
            var old = Paid(500m, now.AddDays(-90));
            old.Items.Add(new OrderItem { ProductId = product.Id, ProductName = product.Name, UnitPrice = 10m, Quantity = 40 });
            var recent = Paid(10m, now.AddDays(-1));
            recent.Items.Add(new OrderItem { ProductId = product.Id, ProductName = product.Name, UnitPrice = 10m, Quantity = 1 });
            db.Orders.AddRange(old, recent);
            await db.SaveChangesAsync();

            return await services.GetRequiredService<ReportingService>().GetTopProductsAsync(5, now);
        });

        var line = Assert.Single(top);
        Assert.Equal(1, line.UnitsSold);
    }

    [Theory]
    [InlineData("10.005", "10.01")]
    [InlineData("10.004", "10.00")]
    [InlineData("0.125", "0.13")]
    public void Money_rounds_half_away_from_zero(string input, string expected)
    {
        Assert.Equal(decimal.Parse(expected), Money.Round(decimal.Parse(input)));
    }
}

public class StockTests : IClassFixture<DashboardFactory>
{
    private readonly DashboardFactory _factory;

    public StockTests(DashboardFactory factory) => _factory = factory;

    /// <summary>A product of this test's own, so the tests in this class cannot affect each other.</summary>
    private static Product NewProduct(int stock) => new()
    {
        Sku = $"STK-{Guid.NewGuid():N}"[..12].ToUpperInvariant(),
        Name = "Stock test product",
        Price = 10m,
        StockQuantity = stock,
        LowStockThreshold = 1
    };

    [Fact]
    public async Task Creating_an_order_takes_stock_out()
    {
        var (stockBefore, stockAfter, deducted) = await _factory.InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<DashboardDbContext>();
            var orders = services.GetRequiredService<OrderService>();
            var product = NewProduct(10);
            db.Products.Add(product);
            await db.SaveChangesAsync();
            var before = product.StockQuantity;

            var result = await orders.CreateAsync("Test Buyer", "0100", new[]
            {
                new OrderLine(product.Id, 3)
            }, DateTimeOffset.UtcNow);

            Assert.NotNull(result.Order);
            var after = await db.Products.Where(p => p.Id == product.Id).Select(p => p.StockQuantity).SingleAsync();
            return (before, after, result.Order!.StockDeducted);
        });

        Assert.Equal(stockBefore - 3, stockAfter);
        Assert.True(deducted);
    }

    [Fact]
    public async Task Cancelling_puts_the_stock_back_exactly_once()
    {
        var (before, afterFirstCancel, afterSecondCancel) = await _factory.InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<DashboardDbContext>();
            var orders = services.GetRequiredService<OrderService>();
            var product = NewProduct(10);
            db.Products.Add(product);
            await db.SaveChangesAsync();
            var before = product.StockQuantity;

            var created = await orders.CreateAsync("Test Buyer", "0100", new[] { new OrderLine(product.Id, 2) }, DateTimeOffset.UtcNow);
            Assert.True(created.Order is not null, created.Error);
            var order = created.Order!;

            Assert.Null(await orders.ChangeStatusAsync(order, OrderStatus.Cancelled));
            await db.SaveChangesAsync();
            var afterFirst = await db.Products.Where(p => p.Id == product.Id).Select(p => p.StockQuantity).SingleAsync();

            // A second cancel is refused by the state machine, so stock cannot come back twice.
            var second = await orders.ChangeStatusAsync(order, OrderStatus.Cancelled);
            await db.SaveChangesAsync();
            var afterSecond = await db.Products.Where(p => p.Id == product.Id).Select(p => p.StockQuantity).SingleAsync();

            Assert.NotNull(second);
            return (before, afterFirst, afterSecond);
        });

        Assert.Equal(before, afterFirstCancel);
        Assert.Equal(before, afterSecondCancel);
    }

    [Fact]
    public async Task Cancelling_an_order_that_never_took_stock_does_not_invent_inventory()
    {
        var (before, after) = await _factory.InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<DashboardDbContext>();
            var orders = services.GetRequiredService<OrderService>();
            var product = NewProduct(10);
            db.Products.Add(product);
            await db.SaveChangesAsync();
            var before = product.StockQuantity;

            // Seeded orders were imported, not created here, so StockDeducted is false.
            var order = new Order
            {
                OrderNumber = $"T-{Guid.NewGuid():N}"[..12],
                CustomerName = "Imported",
                CustomerPhone = "000",
                Status = OrderStatus.Pending,
                Total = 10m
            };
            order.Items.Add(new OrderItem { ProductId = product.Id, ProductName = product.Name, UnitPrice = 5m, Quantity = 2 });
            db.Orders.Add(order);
            await db.SaveChangesAsync();

            Assert.Null(await orders.ChangeStatusAsync(order, OrderStatus.Cancelled));
            await db.SaveChangesAsync();

            return (before, await db.Products.Where(p => p.Id == product.Id).Select(p => p.StockQuantity).SingleAsync());
        });

        Assert.Equal(before, after);
    }
}

public class OrderPagingTests : IClassFixture<DashboardFactory>
{
    private readonly DashboardFactory _factory;

    public OrderPagingTests(DashboardFactory factory) => _factory = factory;

    [Fact]
    public async Task Orders_are_paged_instead_of_truncated()
    {
        var client = await _factory.SignInAsync(Seed.AdminEmail, Seed.AdminPassword);

        var first = await client.GetAsync("/Orders?page=1");
        var second = await client.GetAsync("/Orders?page=2");

        Assert.Equal(System.Net.HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.OK, second.StatusCode);

        var firstHtml = await first.Content.ReadAsStringAsync();
        var secondHtml = await second.Content.ReadAsStringAsync();

        Assert.Contains("page 1 of", firstHtml);
        Assert.Contains("page 2 of", secondHtml);
        Assert.NotEqual(firstHtml, secondHtml);
    }
}

public class LoginLockoutTests : IClassFixture<DashboardFactory>
{
    private readonly DashboardFactory _factory;

    public LoginLockoutTests(DashboardFactory factory) => _factory = factory;

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account_for_a_while()
    {
        var client = _factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

        var email = "nobody@shopdesk.local";
        System.Net.HttpStatusCode last = System.Net.HttpStatusCode.OK;

        for (var attempt = 0; attempt < LoginThrottle.MaxFailures; attempt++)
        {
            var token = await client.GetAntiforgeryTokenAsync("/Account/Login");
            var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Email"] = email,
                ["Password"] = "wrong-password",
                ["__RequestVerificationToken"] = token
            }));
            last = response.StatusCode;
        }

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, last);

        // The next attempt is refused without even looking at the password.
        var lockToken = await client.GetAntiforgeryTokenAsync("/Account/Login");
        var locked = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = email,
            ["Password"] = "wrong-password",
            ["__RequestVerificationToken"] = lockToken
        }));

        Assert.Equal(System.Net.HttpStatusCode.TooManyRequests, locked.StatusCode);
        var html = await locked.Content.ReadAsStringAsync();
        Assert.Contains("Too many failed attempts", html);
    }
}

/// <summary>
/// The public demo account: it can look at every page and change nothing.
/// </summary>
public class ViewerRoleTests : IClassFixture<DashboardFactory>
{
    private readonly DashboardFactory _factory;

    public ViewerRoleTests(DashboardFactory factory) => _factory = factory;

    private const string DemoPassword = "Demo#12345";

    [Fact]
    public async Task The_demo_account_can_read_the_dashboard_products_and_orders()
    {
        var client = await _factory.SignInAsync(Seed.DemoEmail, DemoPassword);

        foreach (var url in new[] { "/", "/Products", "/Orders" })
        {
            var response = await client.GetAsync(url);
            Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        }
    }

    [Fact]
    public async Task The_demo_account_cannot_create_a_product()
    {
        var client = await _factory.SignInAsync(Seed.DemoEmail, DemoPassword);
        var token = await client.GetAntiforgeryTokenAsync("/Products/Create");

        var response = await client.PostAsync("/Products/Create", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Sku"] = "VIEW-001",
            ["Name"] = "Should not exist",
            ["Price"] = "5",
            ["StockQuantity"] = "1",
            ["LowStockThreshold"] = "1",
            ["__RequestVerificationToken"] = token
        }));

        Assert.Equal(System.Net.HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Denied", response.Headers.Location!.ToString());

        var exists = await _factory.InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<DashboardDbContext>();
            return await db.Products.AnyAsync(p => p.Sku == "VIEW-001");
        });
        Assert.False(exists);
    }

    [Fact]
    public async Task The_demo_account_cannot_change_an_order_status()
    {
        var client = await _factory.SignInAsync(Seed.DemoEmail, DemoPassword);
        var orderId = await _factory.InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<DashboardDbContext>();
            return await db.Orders.Where(o => o.Status == OrderStatus.Pending).Select(o => o.Id).FirstAsync();
        });

        var token = await client.GetAntiforgeryTokenAsync($"/Orders/Details/{orderId}");
        var response = await client.PostAsync($"/Orders/ChangeStatus/{orderId}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["status"] = "Paid",
            ["__RequestVerificationToken"] = token
        }));

        Assert.Equal(System.Net.HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Denied", response.Headers.Location!.ToString());

        var status = await _factory.InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<DashboardDbContext>();
            return await db.Orders.Where(o => o.Id == orderId).Select(o => o.Status).SingleAsync();
        });
        Assert.Equal(OrderStatus.Pending, status);
    }
}
