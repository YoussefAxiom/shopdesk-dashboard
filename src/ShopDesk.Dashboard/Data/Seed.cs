using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ShopDesk.Dashboard.Domain;

namespace ShopDesk.Dashboard.Data;

/// <summary>
/// Demo data so the dashboard has something real to show on a fresh clone:
/// two accounts, eight products and about three weeks of orders.
/// Every credential here is a documented demo credential.
/// </summary>
public static class Seed
{
    public const string AdminEmail = "owner@shopdesk.local";
    public const string AdminPassword = "Owner#12345";
    public const string StaffEmail = "staff@shopdesk.local";
    public const string StaffPassword = "Staff#12345";

    public static async Task EnsureSeededAsync(DashboardDbContext db, DateTimeOffset now, CancellationToken ct = default)
    {
        if (!await db.Users.AnyAsync(ct))
        {
            var hasher = new PasswordHasher<AppUser>();
            var owner = new AppUser { Email = AdminEmail, FullName = "Shop Owner", Role = Roles.Admin };
            owner.PasswordHash = hasher.HashPassword(owner, AdminPassword);
            var staff = new AppUser { Email = StaffEmail, FullName = "Shop Assistant", Role = Roles.Staff };
            staff.PasswordHash = hasher.HashPassword(staff, StaffPassword);
            db.Users.AddRange(owner, staff);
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
