using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ShopDesk.Dashboard.Data;
using ShopDesk.Dashboard.Domain;

namespace ShopDesk.Dashboard.Tests;

public class AuthenticationTests : IClassFixture<DashboardFactory>
{
    private readonly DashboardFactory _factory;

    public AuthenticationTests(DashboardFactory factory) => _factory = factory;

    [Fact]
    public async Task Anonymous_visitor_is_redirected_to_the_login_page()
    {
        var client = _factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var response = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Login", response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Wrong_password_returns_401_and_does_not_sign_in()
    {
        var client = _factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

        var token = await client.GetAntiforgeryTokenAsync("/Account/Login");
        var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = Seed.AdminEmail,
            ["Password"] = "wrong-password",
            ["__RequestVerificationToken"] = token
        }));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        var dashboard = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, dashboard.StatusCode);
    }

    [Fact]
    public async Task The_seeded_owner_can_sign_in_and_reach_the_dashboard()
    {
        var client = await _factory.SignInAsync(Seed.AdminEmail, Seed.AdminPassword);

        var response = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Today at the shop", html);
        Assert.Contains("Revenue", html);
    }
}

public class DashboardTests : IClassFixture<DashboardFactory>
{
    private readonly DashboardFactory _factory;

    public DashboardTests(DashboardFactory factory) => _factory = factory;

    [Fact]
    public async Task Dashboard_shows_revenue_from_the_seeded_orders()
    {
        var client = await _factory.SignInAsync(Seed.AdminEmail, Seed.AdminPassword);

        var html = await (await client.GetAsync("/")).Content.ReadAsStringAsync();

        Assert.DoesNotContain(">0 EGP<", html);
        Assert.Contains("Best sellers", html);
        Assert.Contains("Restock soon", html);
    }

    [Fact]
    public async Task Revenue_series_always_covers_the_requested_window()
    {
        var series = await _factory.InScopeAsync(async services =>
        {
            var reporting = services.GetRequiredService<Services.ReportingService>();
            return await reporting.GetRevenueByDayAsync(14, DateTimeOffset.UtcNow);
        });

        Assert.Equal(14, series.Count);
        Assert.All(series, day => Assert.True(day.Revenue >= 0));
        Assert.Equal(series.OrderBy(d => d.Day).Select(d => d.Day), series.Select(d => d.Day));
    }
}

public class ProductTests : IClassFixture<DashboardFactory>
{
    private readonly DashboardFactory _factory;

    public ProductTests(DashboardFactory factory) => _factory = factory;

    [Fact]
    public async Task Creating_a_product_puts_it_in_the_list()
    {
        var client = await _factory.SignInAsync(Seed.AdminEmail, Seed.AdminPassword);
        var sku = "T" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

        var token = await client.GetAntiforgeryTokenAsync("/Products/Create");
        var response = await client.PostAsync("/Products/Create", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Sku"] = sku,
            ["Name"] = "Instant Coffee 100g",
            ["Category"] = "Groceries",
            ["Price"] = "125.50",
            ["StockQuantity"] = "12",
            ["LowStockThreshold"] = "4",
            ["IsActive"] = "true",
            ["__RequestVerificationToken"] = token
        }));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var page = await (await client.GetAsync($"/Products?q={sku}")).Content.ReadAsStringAsync();
        Assert.Contains(sku, page);
        Assert.Contains("Instant Coffee 100g", page);
    }

    [Fact]
    public async Task Creating_a_product_with_a_negative_price_is_rejected()
    {
        var client = await _factory.SignInAsync(Seed.AdminEmail, Seed.AdminPassword);
        var token = await client.GetAntiforgeryTokenAsync("/Products/Create");

        var response = await client.PostAsync("/Products/Create", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Sku"] = "BAD-" + Guid.NewGuid().ToString("N")[..5],
            ["Name"] = "Broken",
            ["Price"] = "-3",
            ["StockQuantity"] = "1",
            ["LowStockThreshold"] = "1",
            ["__RequestVerificationToken"] = token
        }));

        var html = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("New product", html);
    }

    [Fact]
    public async Task Staff_cannot_deactivate_a_product()
    {
        var client = await _factory.SignInAsync(Seed.StaffEmail, Seed.StaffPassword);
        var productId = await _factory.InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<DashboardDbContext>();
            return await db.Products.Select(p => p.Id).FirstAsync();
        });

        var token = await client.GetAntiforgeryTokenAsync("/Products");
        var response = await client.PostAsync($"/Products/Deactivate/{productId}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token
        }));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Denied", response.Headers.Location!.ToString());
    }
}

public class OrderTests : IClassFixture<DashboardFactory>
{
    private readonly DashboardFactory _factory;

    public OrderTests(DashboardFactory factory) => _factory = factory;

    [Fact]
    public async Task Marking_a_pending_order_as_paid_updates_the_database()
    {
        var client = await _factory.SignInAsync(Seed.AdminEmail, Seed.AdminPassword);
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

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var status = await _factory.InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<DashboardDbContext>();
            return await db.Orders.Where(o => o.Id == orderId).Select(o => o.Status).SingleAsync();
        });

        Assert.Equal(OrderStatus.Paid, status);
    }

    [Fact]
    public async Task An_illegal_transition_is_refused()
    {
        var client = await _factory.SignInAsync(Seed.AdminEmail, Seed.AdminPassword);
        var orderId = await _factory.InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<DashboardDbContext>();
            return await db.Orders.Where(o => o.Status == OrderStatus.Pending).Select(o => o.Id).FirstAsync();
        });

        var token = await client.GetAntiforgeryTokenAsync($"/Orders/Details/{orderId}");
        await client.PostAsync($"/Orders/ChangeStatus/{orderId}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["status"] = "Shipped",
            ["__RequestVerificationToken"] = token
        }));

        var status = await _factory.InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<DashboardDbContext>();
            return await db.Orders.Where(o => o.Id == orderId).Select(o => o.Status).SingleAsync();
        });

        Assert.Equal(OrderStatus.Pending, status);
    }
}
