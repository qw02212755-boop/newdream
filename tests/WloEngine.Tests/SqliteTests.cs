using Microsoft.EntityFrameworkCore;
using WloEngine.Infrastructure;
using Xunit;

namespace WloEngine.Tests;

public class SqliteTests
{
    [Fact]
    public async Task ExecutesQueryInMemory()
    {
        var options = new DbContextOptionsBuilder<GameDbContext>()
            .UseSqlite("Data Source=:memory:").Options;
        await using var db = new GameDbContext(options);
        var rows = await db.Database.SqlQuery<int>($"SELECT 1").ToListAsync();
        Assert.Equal(1, Assert.Single(rows));
    }
}
