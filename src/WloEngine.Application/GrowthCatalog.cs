using System.Text.Json;
using WloEngine.Domain;

namespace WloEngine.Application;

public sealed partial class ContentCatalog
{
    public async Task<GrowthDefinition[]> GrowthAsync() =>
        (await store.ReadAsync()).OfType<GrowthDefinition>().OrderBy(x => x.Code, StringComparer.Ordinal).ToArray();

    public async Task<string> ExportGrowthAsync(string kind) =>
        JsonSerializer.Serialize((await GrowthAsync()).Where(x => x.Kind == kind).Cast<ContentDefinition>(), Format);

    public Task ImportGrowthAsync(string json, string? kind = null, bool seed = false)
    {
        ContentDefinition[]? rows;
        try { rows = JsonSerializer.Deserialize<ContentDefinition[]>(json, Format); }
        catch (JsonException e) { throw new InvalidDataException($"成長 JSON 無效，位置 {e.Path}。", e); }
        if (rows is not { Length: > 0 } || rows.Any(x => x is not GrowthDefinition || kind != null && x.Kind != kind))
            throw new InvalidDataException("資料類型不符或內容為空。");
        return WriteGrowth(rows.Cast<GrowthDefinition>().ToArray(), null, seed);
    }

    public Task SaveGrowthAsync(GrowthDefinition item, bool create) => WriteGrowth([item], create, false);

    private Task WriteGrowth(GrowthDefinition[] rows, bool? create, bool seed) => store.UpdateAsync(current =>
    {
        var existing = current.ToDictionary(x => x.Id);
        var ids = new HashSet<string>();
        var changes = new List<ContentDefinition>();
        foreach (var item in rows)
        {
            item.Validate();
            if (!ids.Add(item.Id)) throw new InvalidDataException($"重複 ID：{item.Id}");
            if (!existing.TryGetValue(item.Id, out var old))
            {
                if (create == false) throw new InvalidDataException("找不到原始資料。");
                changes.Add(item);
                continue;
            }
            if (seed) continue;
            if (create == true || item.Version != old.Version || old.Version == int.MaxValue)
                throw new InvalidDataException("ID 重複或版本衝突，請重新整理。");
            if (JsonSerializer.Serialize<ContentDefinition>(item, Format) != JsonSerializer.Serialize(old, Format))
                changes.Add(item with { Version = old.Version + 1 });
        }
        return changes.Count == 0 ? [] : Validate(current, changes.ToArray());
    });

    private static void ValidateGrowth(Dictionary<string, ContentDefinition> all)
    {
        var codes = new HashSet<(string, string)>();
        var stats = all.Values.OfType<StatDefinition>().ToDictionary(x => x.Code);
        foreach (var row in all.Values)
        {
            if (row.Kind is "character" or "pet" or "curve" or "growth" && row is not GrowthDefinition)
                throw new InvalidDataException("請使用專用成長定義。");
            if (row is not GrowthDefinition item) continue;
            if (!codes.Add((item.Kind, item.Code.ToUpperInvariant())))
                throw new InvalidDataException($"重複代碼：{item.Code}");
            if (item is LevelCurve curve) curve.Compile();
            if (item is GrowthProfile profile) CheckWeights(profile.Weights);
            if (item is not CharacterTemplate t) continue;
            if (all.GetValueOrDefault(t.ElementId)?.Kind != Element ||
                all.GetValueOrDefault(t.LevelCurveId) is not LevelCurve levels || levels.MaxLevel < t.InitialLevel ||
                all.GetValueOrDefault(t.GrowthProfileId) is not GrowthProfile growth ||
                t is not PetTemplate && growth.PointsOverride == 3)
                throw new InvalidDataException($"{t.Code} 的元素、等級、成長規則或每級點數無效。");
            if (t is PetTemplate pet && pet.Weights != null) CheckWeights(pet.Weights);
            foreach (var (key, n) in t.InitialStats) Allocatable(key).ValidateBase(n);
        }

        StatDefinition Allocatable(string code) => stats.TryGetValue(code, out var s) && s.IsAllocatable
            ? s : throw new InvalidDataException($"能力 {code} 不可配點或不存在。");
        void CheckWeights(GrowthWeight weights)
        {
            foreach (var key in weights.Values.Keys) Allocatable(key);
        }
    }

    public async Task<CharacterInstance> SpawnAsync(string templateId, GrowthDefaults defaults, int seed)
    {
        var snapshot = (await store.ReadAsync()).ToDictionary(x => x.Id);
        if (snapshot.GetValueOrDefault(templateId) is not CharacterTemplate template ||
            snapshot.GetValueOrDefault(template.ElementId) is not { Kind: Element, Enabled: true } ||
            snapshot.GetValueOrDefault(template.GrowthProfileId) is not GrowthProfile profile ||
            snapshot.GetValueOrDefault(template.LevelCurveId) is not LevelCurve curve)
            throw new InvalidDataException("找不到有效的模板、元素、成長設定或曲線。");
        return GrowthPlan.Create(template, profile, curve, snapshot.Values.OfType<StatDefinition>(), defaults)
            .Spawn(seed);
    }

    public async Task<StatContainer> CharacterStatsAsync(CharacterInstance instance, decimal? element, decimal? classNumber, ILevelPolicy? levels = null)
    {
        levels ??= new DisplayLevelPolicy();
        var context = new Dictionary<string, decimal>
        {
            ["LV"] = levels.Resolve(instance, "stat"), ["REBIRTH_COUNT"] = instance.Plan.Rebirth
        };
        if (element.HasValue) context["ELEMENT"] = element.Value;
        if (classNumber.HasValue) context["CLASS"] = classNumber.Value;
        var snapshot = await store.ReadAsync();
        var stats = snapshot.OfType<StatDefinition>().ToArray();
        var engine = new FormulaEngine(stats, snapshot.OfType<FormulaDefinition>(), context)
        {
            LevelProvider = () => levels.Resolve(instance, "stat")
        };
        var container = new StatContainer(stats, engine)
        {
            CurrentClass = instance.Entry?.Class,
            InventoryProvider = () => instance.Bag,
            BaseProvider = code => instance.Plan.Codes.IndexOf(code) is var i && i >= 0 ? instance.Value(i) : null
        };
        for (int i = 0; i < instance.Plan.Codes.Length; i++)
            container.SetBase(instance.Plan.Codes[i], instance.Value(i));
        return container;
    }
}

public interface ICharacterStore
{
    Task<int> SaveAsync(CharacterInstance instance, int revision);
    Task<(CharacterInstance Instance, int Revision)> LoadAsync(Guid id);
}
