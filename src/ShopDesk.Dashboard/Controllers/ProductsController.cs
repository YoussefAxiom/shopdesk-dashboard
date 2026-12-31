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
    [Authorize(Policy = Policies.CanWrite)]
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
            Price = RoundMoney(model.Price),
            StockQuantity = model.StockQuantity,
            LowStockThreshold = model.LowStockThreshold,
            IsActive = model.IsActive
        });

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Two people can pass the "does this SKU exist" check at the same time; the
            // unique index is the real guard, so turn that race into a form error.
            ModelState.AddModelError(nameof(model.Sku), $"A product with SKU {sku} already exists.");
            return View("Form", model);
        }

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
    [Authorize(Policy = Policies.CanWrite)]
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
        product.Price = RoundMoney(model.Price);
        product.StockQuantity = model.StockQuantity;
        product.LowStockThreshold = model.LowStockThreshold;
        // IsActive is not edited here: turning a product on or off is an admin action
        // with its own route, so a staff member cannot flip it through the edit form.

        await _db.SaveChangesAsync(ct);
        TempData["Message"] = $"Product {product.Sku} updated.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [Authorize(Policy = Policies.AdminOnly)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleActive(Guid id, CancellationToken ct)
    {
        var product = await _db.Products.SingleOrDefaultAsync(p => p.Id == id, ct);
        if (product is null)
        {
            return NotFound();
        }

        product.IsActive = !product.IsActive;
        await _db.SaveChangesAsync(ct);
        TempData["Message"] = product.IsActive
            ? $"Product {product.Sku} is active again."
            : $"Product {product.Sku} deactivated.";
        return RedirectToAction(nameof(Index));
    }

    private static decimal RoundMoney(decimal value) => Money.Round(value);
}
