using System.Text.Json;
using WloEngine.Domain;

namespace WloEngine.Application;

public static class ClassDefaults
{
    public static ClassCatalog Read()
    {
        using var stream = typeof(ClassDefaults).Assembly.GetManifestResourceStream("PlayerClasses")!;
        var data = JsonSerializer.Deserialize<ClassCatalog>(stream)!;
        data.Validate();
        return data;
    }
}

public record ClassHistory(Guid Player, string Before, string After);
public interface IPlayerClasses
{
    Task<ClassCatalog> ReadAsync();
    Task<ClassCatalog> UpdateAsync(ClassCatalog value);
    Task<ClassHistory[]> HistoryAsync();
    Task<EntryRecord> EnterAsync(Guid player, int revision, int catalogVersion, Guid request, string target);
}

// 實作只可使用同一交易內的任務、穿戴及背包資料。
public interface IEntryServices
{
    Task<EntryConditions> InspectAsync(Guid player, EntryRules rules);
    Task UnequipAsync(Guid player);
    Task GrantAsync(Guid player, CloakReward cloak);
}

public sealed class SandboxEntry(EntryConditions conditions) : IEntryServices
{
    public int Equipped { get; private set; } = conditions.Equipped;
    public int FreeSlots { get; private set; } = conditions.FreeSlots;
    public CloakReward? Reward { get; private set; }
    public Task<EntryConditions> InspectAsync(Guid player, EntryRules rules) => Task.FromResult(conditions);
    public Task UnequipAsync(Guid player)
    {
        FreeSlots -= Equipped;
        Equipped = 0;
        return Task.CompletedTask;
    }
    public Task GrantAsync(Guid player, CloakReward cloak)
    {
        if (Reward != null || FreeSlots < 1 || Equipped != 0) throw new InvalidOperationException("披風發放失敗。");
        Reward = cloak;
        FreeSlots--;
        return Task.CompletedTask;
    }
    public async Task<CharacterInstance> RunAsync(CharacterInstance actor, ClassCatalog catalog, string target)
    {
        var copy = PlayerClassChange.Preview(actor, catalog, target, await InspectAsync(actor.Id, catalog.Rules), Guid.NewGuid());
        await UnequipAsync(actor.Id);
        await GrantAsync(actor.Id, copy.Entry!.Cloak);
        return copy;
    }
}
