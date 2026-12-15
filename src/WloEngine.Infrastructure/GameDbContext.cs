using Microsoft.EntityFrameworkCore;

namespace WloEngine.Infrastructure;

public sealed class GameDbContext(DbContextOptions<GameDbContext> options) : DbContext(options)
{
    internal DbSet<DefinitionRow> Definitions => Set<DefinitionRow>();
    internal DbSet<OwnedCharacter> Characters => Set<OwnedCharacter>();
    internal DbSet<AccountRow> Accounts => Set<AccountRow>();
    internal DbSet<SessionRow> Sessions => Set<SessionRow>();
    internal DbSet<CharacterProfileRow> CharacterProfiles => Set<CharacterProfileRow>();
    internal DbSet<InventoryRow> Inventories => Set<InventoryRow>();
    internal DbSet<QuestRow> Quests => Set<QuestRow>();
    internal DbSet<BattleRow> Battles => Set<BattleRow>();
    internal DbSet<IdempotencyRow> IdempotencyRecords => Set<IdempotencyRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AccountRow>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasIndex(x => x.Username).IsUnique();
            b.ToTable("Accounts");
        });
        modelBuilder.Entity<SessionRow>(b =>
        {
            b.HasKey(x => x.TokenHash);
            b.HasIndex(x => x.AccountId);
            b.ToTable("Sessions");
        });
        modelBuilder.Entity<CharacterProfileRow>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasIndex(x => x.AccountId);
            b.ToTable("CharacterProfiles");
        });
        modelBuilder.Entity<InventoryRow>(b =>
        {
            b.HasKey(x => x.CharacterId);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.ToTable("Inventories");
        });
        modelBuilder.Entity<QuestRow>(b =>
        {
            b.HasKey(x => new { x.CharacterId, x.QuestId });
            b.ToTable("Quests");
        });
        modelBuilder.Entity<BattleRow>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.ToTable("Battles");
        });
        modelBuilder.Entity<IdempotencyRow>(b =>
        {
            b.HasKey(x => x.RequestId);
            b.ToTable("IdempotencyRecords");
        });
    }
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

internal sealed class AccountRow
{
    public Guid Id { get; init; }
    public required string Username { get; init; }
    public required string PasswordHash { get; set; }
    public required string Role { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}

internal sealed class SessionRow
{
    public required string TokenHash { get; init; }
    public Guid AccountId { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}

internal sealed class CharacterProfileRow
{
    public Guid Id { get; init; }
    public Guid AccountId { get; init; }
    public required string Name { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public string MapId { get; set; } = "test-map";
    public float X { get; set; }
    public float Y { get; set; }
    public int Level { get; set; } = 1;
    public long Experience { get; set; }
    public long Currency { get; set; }
    public Guid? ActiveBattleId { get; set; }
}

internal sealed class InventoryRow
{
    public Guid CharacterId { get; init; }
    public long Version { get; set; }
    public required string Json { get; set; }
}

internal sealed class QuestRow
{
    public Guid CharacterId { get; init; }
    public required string QuestId { get; init; }
    public required string State { get; set; }
    public int Progress { get; set; }
    public long Version { get; set; }
}

internal sealed class BattleRow
{
    public Guid Id { get; init; }
    public Guid? OwnerAccountId { get; set; }
    public Guid? CharacterId { get; set; }
    public long Version { get; set; }
    public required string Json { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

internal sealed class IdempotencyRow
{
    public Guid RequestId { get; init; }
    public required string Operation { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}
