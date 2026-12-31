using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using ShopDesk.Dashboard.Data;
using ShopDesk.Dashboard.Domain;
using ShopDesk.Dashboard.Services;

// Use the SQLite library that ships with the operating system instead of the bundled
// native build: the bundled SQLitePCLRaw.lib.e_sqlite3 has an open advisory (CVE-2025-6965)
// with no patched release, while the OS package gets security updates.
SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllersWithViews();

builder.Services.Configure<ShopOptions>(builder.Configuration.GetSection(ShopOptions.SectionName));
builder.Services.AddSingleton<ShopClock>();

builder.Services.AddDbContext<DashboardDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("Default") ?? "Data Source=dashboard.db"));

builder.Services.AddScoped<ReportingService>();
builder.Services.AddScoped<OrderService>();
builder.Services.AddSingleton<ILoginThrottle, LoginThrottle>();
builder.Services.AddScoped<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();

// The app runs behind a reverse proxy (Render), so the scheme and client IP only
// arrive in X-Forwarded-* headers. Without this the app thinks every request is http.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

// 20 attempts per address per 5 minutes. The test host sends every request from one
// address, so its own limit is configured high and the per-account lockout is what the
// tests exercise.
var loginAttemptsPerWindow = builder.Configuration.GetValue("RateLimiting:LoginPermitLimit", 20);

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = loginAttemptsPerWindow,
            Window = TimeSpan.FromMinutes(5),
            QueueLimit = 0
        }));
});

// "Testing" is a development-like host: the test server speaks plain http.
var devLike = builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing");
var secureCookies = devLike ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;

builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        options.LogoutPath = "/Account/Logout";
        options.AccessDeniedPath = "/Account/Denied";
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
        options.Cookie.Name = "shopdesk.dashboard";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = secureCookies;
    });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(Policies.AdminOnly, policy => policy.RequireRole(Roles.Admin));
    // A Viewer can read every page and change nothing: the write actions require this policy.
    options.AddPolicy(Policies.CanWrite, policy => policy.RequireRole(Roles.Admin, Roles.Staff));
});

var app = builder.Build();

app.UseForwardedHeaders();

var productionLike = !app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing");

if (productionLike)
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
    app.UseHttpsRedirection();
}

// Response headers that cost nothing and close the easy classes of browser-side attack.
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["X-Content-Type-Options"] = "nosniff";
    headers["X-Frame-Options"] = "DENY";
    headers["Referrer-Policy"] = "no-referrer";
    headers["Content-Security-Policy"] =
        "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; " +
        "form-action 'self'; frame-ancestors 'none'; base-uri 'self'";
    await next();
});

app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

// Liveness: the process is up and serving. Readiness: the database answers.
app.MapGet("/health", () => Results.Text("healthy", "text/plain"));

app.MapGet("/health/ready", async (DashboardDbContext db, CancellationToken ct) =>
    await db.Database.CanConnectAsync(ct)
        ? Results.Text("ready", "text/plain")
        : Results.Text("database unavailable", "text/plain", statusCode: StatusCodes.Status503ServiceUnavailable));

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<DashboardDbContext>();
    await db.Database.MigrateAsync();

    // Demo data is on by default outside production; a deployed demo opts in explicitly.
    if (app.Configuration.GetValue("Seed:Enabled", !app.Environment.IsProduction()))
    {
        await Seed.EnsureSeededAsync(
            db,
            DateTimeOffset.UtcNow,
            app.Configuration["Seed:AdminPassword"],
            app.Logger,
            app.Configuration["Seed:StaffPassword"],
            app.Configuration["Seed:DemoPassword"]);
    }
}

app.Run();

public partial class Program
{
}
