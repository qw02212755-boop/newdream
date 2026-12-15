using Microsoft.EntityFrameworkCore;

namespace WloEngine.Infrastructure;

public sealed class GameDbContext(DbContextOptions<GameDbContext> options) : DbContext(options)
{
    internal DbSet<DefinitionRow> Definitions => Set<DefinitionRow>();
    internal DbSet<OwnedCharacter> Characters => Set<OwnedCharacter>();
}

internal sealed class DefinitionRow
{
    public required string Id { get; init; }
    public required string Json { get; set; }
}

internal sealed class OwnedCharacter
{
    public required string Id { get; init; }
    [System.ComponentModel.DataAnnotations.ConcurrencyCheck]
    public int Revision { get; set; }
    public required string Snapshot { get; set; }
}
