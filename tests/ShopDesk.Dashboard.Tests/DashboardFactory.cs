using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ShopDesk.Dashboard.Data;

namespace ShopDesk.Dashboard.Tests;

/// <summary>
/// The tests use the same OS SQLite provider as the app, so they fail the same way
/// if the runtime image ever loses libsqlite3.
/// </summary>
internal static class SqliteProvider
{
    static SqliteProvider() => SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());
}

/// <summary>
/// Runs the real MVC pipeline against a private in-memory SQLite database that is
/// seeded exactly like a fresh clone, so the tests see the same numbers a user does.
/// </summary>
public class DashboardFactory : WebApplicationFactory<Program>
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        // The seed generates random passwords unless it is told what to use.
        builder.UseSetting("Seed:AdminPassword", Seed.AdminPassword);
        builder.UseSetting("Seed:StaffPassword", Seed.StaffPassword);
        builder.UseSetting("Seed:DemoPassword", "Demo#12345");
        builder.UseSetting("Shop:TimeZone", "Africa/Cairo");
        // Every request in the test host comes from one address; the per-account lockout
        // is the behaviour under test, not the per-address limiter.
        builder.UseSetting("RateLimiting:LoginPermitLimit", "1000");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<DashboardDbContext>>();
            services.RemoveAll<DashboardDbContext>();

            if (_connection.State != System.Data.ConnectionState.Open)
            {
                _connection.Open();
            }

            services.AddDbContext<DashboardDbContext>(options => options.UseSqlite(_connection));
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _connection.Dispose();
        }
    }
}

internal static class TestSupport
{
    internal static readonly Regex TokenPattern =
        new("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"", RegexOptions.Compiled);

    internal static async Task<string> GetAntiforgeryTokenAsync(this HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        response.EnsureSuccessStatusCode();
        var html = await response.Content.ReadAsStringAsync();
        var match = TokenPattern.Match(html);
        if (!match.Success)
        {
            throw new InvalidOperationException($"No antiforgery token found on {url}");
        }

        return match.Groups[1].Value;
    }

    internal static async Task<HttpClient> SignInAsync(this DashboardFactory factory, string email, string password)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

        var token = await client.GetAntiforgeryTokenAsync("/Account/Login");
        var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = email,
            ["Password"] = password,
            ["__RequestVerificationToken"] = token
        }));

        if (response.StatusCode != System.Net.HttpStatusCode.Redirect)
        {
            throw new InvalidOperationException($"Login failed with {(int)response.StatusCode}");
        }

        return client;
    }

    internal static async Task<T> InScopeAsync<T>(this DashboardFactory factory, Func<IServiceProvider, Task<T>> action)
    {
        using var scope = factory.Services.CreateScope();
        return await action(scope.ServiceProvider);
    }
}
