using System.ComponentModel.DataAnnotations;
using ShopDesk.Dashboard.Domain;
using ShopDesk.Dashboard.Services;

namespace ShopDesk.Dashboard.Models;

public class LoginViewModel
{
    [Required, EmailAddress, Display(Name = "Email")]
    public string Email { get; set; } = string.Empty;

    [Required, DataType(DataType.Password), Display(Name = "Password")]
    public string Password { get; set; } = string.Empty;

    public string? ReturnUrl { get; set; }
    public string? Error { get; set; }
}

public class ProductFormModel
{
    public Guid? Id { get; set; }

    [Required, MinLength(2), MaxLength(64), Display(Name = "SKU")]
    [RegularExpression(@"^[A-Za-z0-9\-_]+$", ErrorMessage = "SKU may only contain letters, digits, dashes and underscores.")]
    public string Sku { get; set; } = string.Empty;

    [Required, MinLength(2), MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(80)]
    public string? Category { get; set; }

    [Range(0.01, 1_000_000)]
    public decimal Price { get; set; }

    [Range(0, 1_000_000), Display(Name = "Stock quantity")]
    public int StockQuantity { get; set; }

    [Range(0, 100_000), Display(Name = "Low stock alert at")]
    public int LowStockThreshold { get; set; } = 5;

    [Display(Name = "Active")]
    public bool IsActive { get; set; } = true;

    public static ProductFormModel From(Product product) => new()
    {
        Id = product.Id,
        Sku = product.Sku,
        Name = product.Name,
        Category = product.Category,
        Price = product.Price,
        StockQuantity = product.StockQuantity,
        LowStockThreshold = product.LowStockThreshold,
        IsActive = product.IsActive
    };
}

public class DashboardViewModel
{
    public KpiSummary Kpis { get; init; } = new(0, 0, 0, 0, 0, 0);
    public IReadOnlyList<DailyRevenue> Revenue { get; init; } = Array.Empty<DailyRevenue>();
    public IReadOnlyList<TopProduct> TopProducts { get; init; } = Array.Empty<TopProduct>();
    public IReadOnlyList<Product> LowStock { get; init; } = Array.Empty<Product>();
    public IReadOnlyList<Order> RecentOrders { get; init; } = Array.Empty<Order>();

    public decimal MaxDailyRevenue => Revenue.Count == 0 ? 0m : Revenue.Max(r => r.Revenue);
}

public class ProductsIndexViewModel
{
    public string? Search { get; init; }
    public IReadOnlyList<Product> Products { get; init; } = Array.Empty<Product>();
}

public class OrdersIndexViewModel
{
    public OrderStatus? Status { get; init; }
    public IReadOnlyList<Order> Orders { get; init; } = Array.Empty<Order>();
    public int Pending { get; init; }
    public int Page { get; init; } = 1;
    public int Pages { get; init; } = 1;
    public int Total { get; init; }
}
