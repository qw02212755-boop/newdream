using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WloEngine.Application;
using WloEngine.Domain;
using WloEngine.Infrastructure;
using Xunit;

namespace WloEngine.Tests;

public class PersistenceTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(),
        $"wlo-test-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _services;

    public PersistenceTests()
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
    public async Task RegisterLoginAuthenticateAndLogout()
    {
        var auth = _services.GetRequiredService<AuthService>();
        var account = await auth.RegisterAsync("Hero_01", "password-123");
        Assert.Equal("hero_01", account.Username);
        Assert.Equal(AccountRoles.Player, account.Role);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => auth.RegisterAsync("hero_01", "password-456"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => auth.LoginAsync("hero_01", "wrong-password"));

        var session = await auth.LoginAsync("hero_01", "password-123");
        var authenticated = await auth.AuthenticateAsync(session.Token);
        Assert.Equal(account.Id, authenticated?.Id);

        await auth.LogoutAsync(session.Token);
        Assert.Null(await auth.AuthenticateAsync(session.Token));
    }

    [Fact]
    public async Task PasswordHashDoesNotContainPlainText()
    {
        var auth = _services.GetRequiredService<AuthService>();
        await auth.RegisterAsync("admin_01", "secret-password", AccountRoles.Admin);
        var store = _services.GetRequiredService<IAccountStore>();
        var stored = await store.FindByUsernameAsync("admin_01");
        Assert.NotNull(stored);
        Assert.DoesNotContain("secret-password", stored!.PasswordHash);
        Assert.True(AuthService.VerifyPassword("secret-password", stored.PasswordHash));
        Assert.False(AuthService.VerifyPassword("other-password", stored.PasswordHash));
    }

    [Fact]
    public async Task InventoryPersistsAndRejectsVersionConflict()
    {
        var auth = _services.GetRequiredService<AuthService>();
        var account = await auth.RegisterAsync("player_02", "password-123");
        var characters = _services.GetRequiredService<ICharacterProfileStore>();
        var profile = await characters.CreateAsync(account.Id, "測試主角");
        var inventories = _services.GetRequiredService<IInventoryStore>();

        var inventory = new Inventory(profile.Id, capacity: 10);
        inventory.Add("potion", 3, maxStack: 99);
        await inventories.SaveAsync(inventory, expectedVersion: 0, Guid.NewGuid());

        var loaded = await inventories.LoadAsync(profile.Id);
        Assert.NotNull(loaded);
        Assert.Equal(3, loaded!.Count("potion"));
        Assert.Equal(inventory.Version, loaded.Version);

        loaded.Add("ether", 1, maxStack: 99);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(
            () => inventories.SaveAsync(loaded, expectedVersion: 0, Guid.NewGuid()));
    }

    [Fact]
    public async Task QuestAndBattlePersistAcrossReload()
    {
        var characterId = Guid.NewGuid();
        var quests = _services.GetRequiredService<IQuestStore>();
        var definition = new QuestDefinition("quest-1", "測試任務", 2, "cloak", 1, 1);
        var book = new QuestBook();
        var quest = book.GetOrCreate(definition.Id);
        quest.Accept(definition);
        quest.Advance(definition, 1);
        await quests.SaveAsync(characterId, book, Guid.NewGuid());

        var loadedBook = await quests.LoadAsync(characterId);
        Assert.NotNull(loadedBook);
        var loadedQuest = loadedBook!.Find(definition.Id);
        Assert.Equal(QuestState.InProgress, loadedQuest?.State);
        Assert.Equal(1, loadedQuest?.Progress);

        var battles = _services.GetRequiredService<IBattleSessionStore>();
        var owner = Guid.NewGuid();
        var battle = new BattleSession(Guid.NewGuid(), seed: 777, new[]
        {
            new BattleUnitSnapshot("hero", "主角", BattleSide.Ally, 10, 100, 100, 30, 10, 20, "fire"),
            new BattleUnitSnapshot("slime", "史萊姆", BattleSide.Enemy, 8, 90, 90, 18, 5, 10, "water")
        });
        await battles.SaveAsync(battle, expectedVersion: 0, owner);
        var loadedBattle = await battles.LoadAsync(battle.Id);
        Assert.NotNull(loadedBattle);
        Assert.Equal(battle.SnapshotHash(), loadedBattle!.SnapshotHash());
        Assert.Equal(owner, await battles.GetOwnerAsync(battle.Id));
    }

    [Fact]
    public async Task IdempotencyRecordRejectsDuplicate()
    {
        var idempotency = _services.GetRequiredService<IIdempotencyStore>();
        var requestId = Guid.NewGuid();
        Assert.True(await idempotency.TryRecordAsync(requestId, "test.operation"));
        Assert.False(await idempotency.TryRecordAsync(requestId, "test.operation"));
    }

    [Fact]
    public async Task CharactersAreScopedToAccount()
    {
        var auth = _services.GetRequiredService<AuthService>();
        var first = await auth.RegisterAsync("player_03", "password-123");
        var second = await auth.RegisterAsync("player_04", "password-123");
        var characters = _services.GetRequiredService<ICharacterProfileStore>();
        await characters.CreateAsync(first.Id, "甲");
        await characters.CreateAsync(second.Id, "乙");

        var mine = await characters.ListByAccountAsync(first.Id);
        Assert.Single(mine);
        Assert.Equal("甲", mine[0].Name);
    }
}
