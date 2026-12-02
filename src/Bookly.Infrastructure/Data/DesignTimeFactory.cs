using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Bookly.Infrastructure.Data;

/// <summary>Lets `dotnet ef` build the model without starting the web app (which seeds demo data).</summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<BooklyDb>
{
    public BooklyDb CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<BooklyDb>().UseSqlite("Data Source=design-time.db").Options);
}
