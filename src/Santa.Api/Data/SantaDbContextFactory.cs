using Microsoft.EntityFrameworkCore.Design;
using Pomelo.EntityFrameworkCore.MySql.Infrastructure;

namespace Santa.Api.Data;

public sealed class SantaDbContextFactory : IDesignTimeDbContextFactory<SantaDbContext>
{
    public SantaDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<SantaDbContext>()
            .UseMySql(
                "Server=localhost;Database=secret_santa",
                new MySqlServerVersion(new Version(8, 0, 36)))
            .Options;

        return new SantaDbContext(options);
    }
}
