using Microsoft.EntityFrameworkCore;

namespace WloEngine.Infrastructure;

public sealed class GameDbContext(DbContextOptions<GameDbContext> options) : DbContext(options)
{
    internal DbSet<DefinitionRow> Definitions => Set<DefinitionRow>();
}

internal sealed class DefinitionRow
{
    public required string Id { get; init; }
    public required string Json { get; set; }
}
