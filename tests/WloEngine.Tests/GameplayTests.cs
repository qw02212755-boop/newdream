using WloEngine.Domain;
using WloEngine.Protocol;
using Xunit;

namespace WloEngine.Tests;

public class GameplayTests
{
    [Fact]
    public void InventoryAddIsAtomicWhenFull()
    {
        var inventory = new Inventory(Guid.NewGuid(), capacity: 1);
        inventory.Add("potion", 5, maxStack: 5);

        Assert.False(inventory.TryAdd("ether", 1, maxStack: 5));
        Assert.Equal(5, inventory.Count("potion"));
        Assert.Equal(0, inventory.Count("ether"));
    }

    [Fact]
    public void InventoryRemoveIsAtomicWhenInsufficient()
    {
        var inventory = new Inventory(Guid.NewGuid(), capacity: 2);
        inventory.Add("potion", 3, maxStack: 99);

        Assert.False(inventory.TryRemove("potion", 4));
        Assert.Equal(3, inventory.Count("potion"));
    }

    [Fact]
    public void UnequipKeepsEquipmentWhenBagIsFull()
    {
        var inventory = new Inventory(Guid.NewGuid(), capacity: 1);
        inventory.Add("sword", 1, maxStack: 1);
        inventory.Equip("weapon", "sword");
        inventory.Add("potion", 1, maxStack: 1);

        Assert.Throws<InvalidOperationException>(() => inventory.Unequip("weapon"));
        Assert.Equal("sword", inventory.Equipment["weapon"]);
    }

    [Fact]
    public void InventorySnapshotRoundTrips()
    {
        var inventory = new Inventory(Guid.NewGuid(), capacity: 3);
        inventory.Add("potion", 7, maxStack: 5);
        inventory.Add("sword", 1, maxStack: 1);
        inventory.Equip("weapon", "sword");

        var restored = Inventory.FromSnapshot(inventory.Snapshot());

        Assert.Equal(inventory.CharacterId, restored.CharacterId);
        Assert.Equal(inventory.Version, restored.Version);
        Assert.Equal(7, restored.Count("potion"));
        Assert.Equal("sword", restored.Equipment["weapon"]);
    }

    [Fact]
    public void QuestClaimWaitsWhenBagIsFullAndPreventsDoubleClaim()
    {
        var definition = new QuestDefinition("quest-1", "測試任務", 2, "cloak", 1, 1);
        var quest = new QuestProgress(definition.Id);
        var inventory = new Inventory(Guid.NewGuid(), capacity: 1);
        inventory.Add("potion", 1, maxStack: 1);

        quest.Accept(definition);
        quest.Advance(definition, 2);

        Assert.False(quest.Claim(definition, inventory));
        Assert.Equal(QuestState.ReadyToClaim, quest.State);

        inventory.Remove("potion", 1);
        Assert.True(quest.Claim(definition, inventory));
        Assert.Equal(1, inventory.Count("cloak"));
        Assert.Throws<InvalidOperationException>(() => quest.Claim(definition, inventory));
    }

    [Fact]
    public void BattleIsDeterministicForSameSeedAndCommands()
    {
        var first = CreateBattle();
        var second = CreateBattle();
        var requestId = Guid.NewGuid();

        foreach (var battle in new[] { first, second })
        {
            Assert.True(battle.Submit(new BattleCommand(
                "hero", BattleCommandKind.Attack, "slime", requestId)));
            battle.ResolveRound();
        }

        Assert.Equal(first.Events, second.Events);
        Assert.Equal(first.SnapshotHash(), second.SnapshotHash());
    }

    [Fact]
    public void BattleDuplicateRequestIsIgnored()
    {
        var battle = CreateBattle();
        var command = new BattleCommand("hero", BattleCommandKind.Defend, null, Guid.NewGuid());

        Assert.True(battle.Submit(command));
        Assert.False(battle.Submit(command));
    }

    [Fact]
    public void BattleRewardCannotBeClaimedTwice()
    {
        var battle = new BattleSession(Guid.NewGuid(), seed: 42, new[]
        {
            new BattleUnitSnapshot("hero", "主角", BattleSide.Ally, 10, 100, 100, 100, 10, 20, "fire"),
            new BattleUnitSnapshot("slime", "史萊姆", BattleSide.Enemy, 1, 10, 10, 1, 0, 1, "water")
        });
        battle.Submit(new BattleCommand("hero", BattleCommandKind.Attack, "slime", Guid.NewGuid()));
        battle.ResolveRound();
        Assert.True(battle.IsFinished);
        Assert.Equal(BattleSide.Ally, battle.Winner);

        var inventory = new Inventory(Guid.NewGuid(), capacity: 1);
        var reward = new BattleReward(100, 50, "potion", 1);
        Assert.True(battle.ClaimReward(reward, inventory));
        Assert.Throws<InvalidOperationException>(() => battle.ClaimReward(reward, inventory));
    }

    [Fact]
    public void ProtocolVersionIsExplicit()
    {
        Assert.Equal(1, ProtocolInfo.Version);
        Assert.Equal("/hubs/game", ProtocolInfo.HubPath);
    }

    private static BattleSession CreateBattle() => new(Guid.Parse("11111111-1111-1111-1111-111111111111"),
        seed: 12345,
        new[]
        {
            new BattleUnitSnapshot("hero", "主角", BattleSide.Ally, 10, 100, 100, 30, 10, 20, "fire"),
            new BattleUnitSnapshot("pet", "寵物", BattleSide.Ally, 10, 80, 80, 20, 8, 15, "earth"),
            new BattleUnitSnapshot("slime", "史萊姆", BattleSide.Enemy, 8, 90, 90, 18, 5, 10, "water")
        });
}
