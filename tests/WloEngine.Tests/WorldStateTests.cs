using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WloEngine.Application;
using WloEngine.Domain;
using WloEngine.Infrastructure;
using Xunit;

namespace WloEngine.Tests;

public class WorldStateTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(),
        $"wlo-world-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _services;

    public WorldStateTests()
    {
        var collection = new ServiceCollection();
        collection.AddGameplayPersistence($"Data Source={_dbPath};Pooling=False");
        _services = collection.BuildServiceProvider();
        var factory = _services.GetRequiredService<IDbContextFactory<GameDbContext>>();
        using var db = factory.CreateDbContext();
        db.Database.Migrate();
    }

    public void Dispose()
    {
        _services.Dispose();
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }

    [Fact]
    public async Task CharacterWorldStatePersistsForReconnect()
    {
        var auth = _services.GetRequiredService<AuthService>();
        var account = await auth.RegisterAsync("world_01", "password-123");
        var characters = _services.GetRequiredService<ICharacterProfileStore>();
        var profile = await characters.CreateAsync(account.Id, "主角");
        Assert.Equal("test-map", profile.MapId);
        Assert.Equal(1, profile.Level);

        var battleId = Guid.NewGuid();
        await characters.SaveStateAsync(profile with
        {
            X = 12.5f,
            Y = -3f,
            Experience = 50,
            Currency = 30,
            ActiveBattleId = battleId
        });

        var reloaded = await characters.FindAsync(profile.Id);
        Assert.NotNull(reloaded);
        Assert.Equal(12.5f, reloaded!.X);
        Assert.Equal(-3f, reloaded.Y);
        Assert.Equal(50, reloaded.Experience);
        Assert.Equal(30, reloaded.Currency);
        Assert.Equal(battleId, reloaded.ActiveBattleId);
    }

    [Fact]
    public async Task BattleRewardIdempotencyPreventsDoubleGrant()
    {
        var idempotency = _services.GetRequiredService<IIdempotencyStore>();
        var battleId = Guid.NewGuid();
        Assert.True(await idempotency.TryRecordAsync(battleId, "battle.reward"));
        Assert.False(await idempotency.TryRecordAsync(battleId, "battle.reward"));
    }

    [Fact]
    public async Task BattleCharacterLinkPersists()
    {
        var battles = _services.GetRequiredService<IBattleSessionStore>();
        var owner = Guid.NewGuid();
        var characterId = Guid.NewGuid();
        var battle = new BattleSession(Guid.NewGuid(), seed: 123, new[]
        {
            new BattleUnitSnapshot("hero", "主角", BattleSide.Ally, 1, 100, 100, 25, 10, 16, "fire"),
            new BattleUnitSnapshot("slime", "測試史萊姆", BattleSide.Enemy, 1, 70, 70, 14, 5, 10, "water")
        });
        await battles.SaveAsync(battle, expectedVersion: 0, owner, characterId);
        Assert.Equal(owner, await battles.GetOwnerAsync(battle.Id));
        Assert.Equal(characterId, await battles.GetCharacterAsync(battle.Id));
    }
}
