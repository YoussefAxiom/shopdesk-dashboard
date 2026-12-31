using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ShopDesk.Dashboard.Domain;

namespace ShopDesk.Dashboard.Data;

/// <summary>
/// Demo data so the dashboard has something real to show on a fresh clone:
/// two accounts, eight products and about three weeks of orders.
/// The passwords below are development defaults only. A deployed instance must pass
/// its own passwords in configuration, otherwise random ones are generated.
/// </summary>
public static class Seed
{
    public const string AdminEmail = "owner@shopdesk.local";
    public const string AdminPassword = "Owner#12345";
    public const string StaffEmail = "staff@shopdesk.local";
    public const string StaffPassword = "Staff#12345";
    public const string DemoEmail = "demo@shopdesk.local";

    /// <summary>A password nobody can guess, for when no password was configured.</summary>
    private static string RandomPassword() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));

    public static async Task EnsureSeededAsync(
        DashboardDbContext db,
        DateTimeOffset now,
        string? adminPassword = null,
        ILogger? logger = null,
        string? staffPassword = null,
        string? demoPassword = null,
        CancellationToken ct = default)
    {
        if (!await db.Users.AnyAsync(ct))
        {
            var hasher = new PasswordHasher<AppUser>();

            var owner = new AppUser { Email = AdminEmail, FullName = "Shop Owner", Role = Roles.Admin };
            var ownerPassword = string.IsNullOrWhiteSpace(adminPassword) ? null : adminPassword;
            if (ownerPassword is null)
            {
                ownerPassword = RandomPassword();
                logger?.LogWarning(
                    "No Seed:AdminPassword was configured, so the seeded admin got a random password. " +
                    "Set Seed:AdminPassword to control it.");
            }

            owner.PasswordHash = hasher.HashPassword(owner, ownerPassword);

            var staff = new AppUser { Email = StaffEmail, FullName = "Shop Assistant", Role = Roles.Staff };
            var staffSecret = string.IsNullOrWhiteSpace(staffPassword) ? RandomPassword() : staffPassword;
            staff.PasswordHash = hasher.HashPassword(staff, staffSecret);

            // A read-only account for the public demo: it can see every page and change nothing.
            var demo = new AppUser { Email = DemoEmail, FullName = "Demo Visitor", Role = Roles.Viewer };
            var demoSecret = string.IsNullOrWhiteSpace(demoPassword) ? RandomPassword() : demoPassword;
            demo.PasswordHash = hasher.HashPassword(demo, demoSecret);

            db.Users.AddRange(owner, staff, demo);
        }

        if (!await db.Products.AnyAsync(ct))
        {
            db.Products.AddRange(
                new Product { Sku = "TEA-001", Name = "Black Tea 250g", Category = "Groceries", Price = 74.50m, StockQuantity = 42 },
                new Product { Sku = "OIL-002", Name = "Sunflower Oil 1L", Category = "Groceries", Price = 96.00m, StockQuantity = 26 },
                new Product { Sku = "DET-003", Name = "Laundry Detergent 3kg", Category = "Household", Price = 210.00m, StockQuantity = 11 },
                new Product { Sku = "RICE-004", Name = "Egyptian Rice 1kg", Category = "Groceries", Price = 42.75m, StockQuantity = 64 },
                new Product { Sku = "SOAP-005", Name = "Bar Soap (pack of 4)", Category = "Household", Price = 58.00m, StockQuantity = 3, LowStockThreshold = 6 },
                new Product { Sku = "MILK-006", Name = "Powdered Milk 400g", Category = "Groceries", Price = 132.25m, StockQuantity = 4, LowStockThreshold = 6 },
                new Product { Sku = "SUGA-007", Name = "Sugar 1kg", Category = "Groceries", Price = 38.00m, StockQuantity = 75 },
                new Product { Sku = "PENS-008", Name = "Ballpoint Pens (12)", Category = "Stationery", Price = 45.50m, StockQuantity = 2, LowStockThreshold = 5});

            // Save now: the order loop below reads the products back from the database.
            await db.SaveChangesAsync(ct);
        }

        if (!await db.Orders.AnyAsync(ct))
        {
            var products = await db.Products.OrderBy(p => p.Sku).ToListAsync(ct);
            var customers = new[]
            {
                ("Mona Hassan", "01012345678"),
                ("Ahmed Samir", "01198765432"),
                ("Nour Ibrahim", "01234567890"),
                ("Yara Adel", "01055512345"),
                ("Karim Fathy", "01144478901")
            };

            var random = new Random(7);
            var orders = new List<Order>();

            for (var daysAgo = 20; daysAgo >= 0; daysAgo--)
            {
                var ordersThatDay = random.Next(1, 4);
                for (var i = 0; i < ordersThatDay; i++)
                {
                    var customer = customers[random.Next(customers.Length)];
                    var createdAt = now.AddDays(-daysAgo).AddHours(-random.Next(1, 9)).AddMinutes(-random.Next(0, 59));

                    var order = new Order
                    {
                        OrderNumber = $"ORD-{createdAt:yyyyMMdd}-{random.Next(1000, 9999)}",
                        CustomerName = customer.Item1,
                        CustomerPhone = customer.Item2,
                        CreatedAt = createdAt
                    };

                    foreach (var product in products.OrderBy(_ => random.Next()).Take(random.Next(1, 4)))
                    {
                        var quantity = random.Next(1, 4);
                        order.Items.Add(new OrderItem
                        {
                            ProductId = product.Id,
                            ProductName = product.Name,
                            UnitPrice = product.Price,
                            Quantity = quantity
                        });
                    }

                    order.Total = order.Items.Sum(i => i.LineTotal);

                    var age = (now - createdAt).TotalDays;
                    order.Status = age switch
                    {
                        < 1 => OrderStatus.Pending,
                        < 3 => random.Next(0, 2) == 0 ? OrderStatus.Pending : OrderStatus.Paid,
                        < 6 => random.Next(0, 4) == 0 ? OrderStatus.Cancelled : OrderStatus.Paid,
                        _ => random.Next(0, 5) == 0 ? OrderStatus.Cancelled : OrderStatus.Shipped
                    };

                    orders.Add(order);
                }
            }

            db.Orders.AddRange(orders);
        }

        await db.SaveChangesAsync(ct);
    }
}
