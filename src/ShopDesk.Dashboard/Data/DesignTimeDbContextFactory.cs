using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ShopDesk.Dashboard.Data;

/// <summary>
/// Used only by `dotnet ef` when it builds the model for migrations. It does not run
/// the application, so it needs neither configuration nor the HTTP pipeline.
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<DashboardDbContext>
{
    public DashboardDbContext CreateDbContext(string[] args)
    {
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());

        var options = new DbContextOptionsBuilder<DashboardDbContext>()
            .UseSqlite("Data Source=dashboard.db")
            .Options;

        return new DashboardDbContext(options);
    }
}
