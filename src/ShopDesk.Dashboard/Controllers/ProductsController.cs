using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShopDesk.Dashboard.Data;
using ShopDesk.Dashboard.Domain;
using ShopDesk.Dashboard.Models;

namespace ShopDesk.Dashboard.Controllers;

[Authorize]
public class ProductsController : Controller
{
    private readonly DashboardDbContext _db;

    public ProductsController(DashboardDbContext db) => _db = db;

    public async Task<IActionResult> Index(string? q, CancellationToken ct)
    {
        var query = _db.Products.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLowerInvariant();
            query = query.Where(p => p.Name.ToLower().Contains(term) || p.Sku.ToLower().Contains(term));
        }

        var products = await query.OrderBy(p => p.Name).ToListAsync(ct);
        return View(new ProductsIndexViewModel { Search = q, Products = products });
    }

    [HttpGet]
    public IActionResult Create() => View("Form", new ProductFormModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(ProductFormModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return View("Form", model);
        }

        var sku = model.Sku.Trim().ToUpperInvariant();
        if (await _db.Products.AnyAsync(p => p.Sku == sku, ct))
        {
            ModelState.AddModelError(nameof(model.Sku), $"A product with SKU {sku} already exists.");
            return View("Form", model);
        }

        _db.Products.Add(new Product
        {
            Sku = sku,
            Name = model.Name.Trim(),
            Category = string.IsNullOrWhiteSpace(model.Category) ? null : model.Category.Trim(),
            Price = decimal.Round(model.Price, 2),
            StockQuantity = model.StockQuantity,
            LowStockThreshold = model.LowStockThreshold,
            IsActive = model.IsActive
        });

        await _db.SaveChangesAsync(ct);
        TempData["Message"] = $"Product {sku} created.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(Guid id, CancellationToken ct)
    {
        var product = await _db.Products.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct);
        return product is null ? NotFound() : View("Form", ProductFormModel.From(product));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(Guid id, ProductFormModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return View("Form", model);
        }

        var product = await _db.Products.SingleOrDefaultAsync(p => p.Id == id, ct);
        if (product is null)
        {
            return NotFound();
        }

        product.Name = model.Name.Trim();
        product.Category = string.IsNullOrWhiteSpace(model.Category) ? null : model.Category.Trim();
        product.Price = decimal.Round(model.Price, 2);
        product.StockQuantity = model.StockQuantity;
        product.LowStockThreshold = model.LowStockThreshold;
        product.IsActive = model.IsActive;

        await _db.SaveChangesAsync(ct);
        TempData["Message"] = $"Product {product.Sku} updated.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [Authorize(Policy = "AdminOnly")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Deactivate(Guid id, CancellationToken ct)
    {
        var product = await _db.Products.SingleOrDefaultAsync(p => p.Id == id, ct);
        if (product is null)
        {
            return NotFound();
        }

        product.IsActive = false;
        await _db.SaveChangesAsync(ct);
        TempData["Message"] = $"Product {product.Sku} deactivated.";
        return RedirectToAction(nameof(Index));
    }
}
