using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using WloEngine.Application;
using WloEngine.Core;
using WloEngine.Domain;
using WloEngine.Infrastructure;
using Xunit;

namespace WloEngine.Tests;

public sealed class ContentTests : IDbContextFactory<GameDbContext>, IDisposable
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private readonly ContentCatalog catalog;
    private const string Earth = """
        {"id":"earth","kind":"element","code":"E","name":"地","description":"地屬性",
         "version":1,"enabled":true,"externalIds":[{"version":"old","id":"1"}]}
        """;
    private const string Water = """
        {"id":"water","kind":"element","code":"W","name":"水","description":"水屬性",
         "version":1,"enabled":true,"references":["earth"]}
        """;

    public ContentTests()
    {
        connection.Open();
        using var db = CreateDbContext();
        db.Database.Migrate();
        catalog = new ContentCatalog(new SqliteContentStore(this));
    }

    public GameDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<GameDbContext>().UseSqlite(connection).Options);

    public void Dispose() => connection.Dispose();

    [Fact]
    public async Task ForwardReferencesAndExternalIdsRoundTrip()
    {
        await catalog.ImportAsync($"[{Water},{Earth}]");
        var json = await catalog.ExportAsync();
        await catalog.ImportAsync(json);
        Assert.Equal(json, await catalog.ExportAsync());
        Assert.Equal(new DefinitionId("earth"), await catalog.ResolveAsync("element", new("old", "1")));
        Assert.Null(await catalog.ResolveAsync("element", new("new", "1")));
    }

    public static TheoryData<string> Invalid => new()
    {
        "[", "[]", "[null]", "[{}]", $"[{Earth},{Earth}]", $"[{Water}]",
        "[" + Earth.Replace("\"enabled\":true,", "") + "]",
        "[" + Earth.Replace("地屬性", " ") + "]",
        "[" + Earth.Replace("version\":1", "version\":0") + "]",
        "[" + Earth + "," + Earth.Replace("earth", "other") + "]"
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public async Task InvalidBatchLeavesDatabaseEmpty(string json)
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => catalog.ImportAsync(json));
        Assert.Empty(await catalog.ElementsAsync());
    }

    [Fact]
    public async Task FailureAfterFirstInsertRollsBackTransaction()
    {
        using var db = CreateDbContext();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER reject_second BEFORE INSERT ON Definitions
            WHEN (SELECT COUNT(*) FROM Definitions) = 1
            BEGIN SELECT RAISE(ABORT, '模擬寫入失敗'); END;
            """);
        await Assert.ThrowsAsync<DbUpdateException>(() => catalog.ImportAsync($"[{Earth},{Water}]"));
        Assert.Empty(await catalog.ElementsAsync());
    }

    [Fact]
    public async Task EditingPreservesMappingAndRejectsStaleChanges()
    {
        await catalog.ImportAsync($"[{Earth}]");
        var earth = Assert.Single(await catalog.ElementsAsync("EARTH"));
        await catalog.SaveElementAsync(earth with { Enabled = false }, 1);
        await Assert.ThrowsAsync<InvalidDataException>(() => catalog.SaveElementAsync(earth, 1));
        await catalog.ImportAsync($"[{Earth}]", "element", seedOnly: true);
        var saved = Assert.Single(await catalog.ElementsAsync("地"));
        Assert.False(saved.Enabled);
        Assert.Equal(2, saved.Version);
        Assert.Single(saved.ExternalIds);
    }
}
