using System.Text.Json;
using System.Text.Json.Serialization;
using WloEngine.Core;
using WloEngine.Domain;

namespace WloEngine.Application;

public interface IContentStore
{
    Task<ContentDefinition[]> ReadAsync();
    Task UpdateAsync(Func<ContentDefinition[], ContentDefinition[]> change);
}

public sealed partial class ContentCatalog(IContentStore store)
{
    public const string Element = "element";
    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        NumberHandling = JsonNumberHandling.Strict
    };

    public async Task<ContentDefinition[]> ElementsAsync(string? search = null) =>
        (await store.ReadAsync()).Where(x => x.Kind == Element &&
            (string.IsNullOrWhiteSpace(search) || new[] { x.Id, x.Name, x.Code }
                .Any(s => s.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase))))
            .OrderBy(x => x.Code, StringComparer.Ordinal).ToArray();

    public async Task<DefinitionId?> ResolveAsync(string kind, ExternalId key)
    {
        var item = (await store.ReadAsync()).SingleOrDefault(x =>
            x.Kind == kind && x.ExternalIds.Contains(key));
        return item is null ? null : new DefinitionId(item.Id);
    }

    public async Task<string> ExportAsync(string? kind = null) =>
        JsonSerializer.Serialize((await store.ReadAsync())
            .Where(x => kind is null || x.Kind == kind).OrderBy(x => x.Id, StringComparer.Ordinal), Format);

    public Task ImportAsync(string json, string? kind = null, bool seedOnly = false)
    {
        ContentDefinition[]? batch;
        try
        {
            batch = JsonSerializer.Deserialize<ContentDefinition[]>(json, Format);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"JSON 格式錯誤或缺少必要欄位，位置 {e.Path}。", e);
        }

        if (batch is not { Length: > 0 } || batch.Any(x => x is null || kind != null && x.Kind != kind))
            throw new InvalidDataException("請提供非空且類型正確的資料陣列。");

        if (batch.Any(x => x is StatDefinition or FormulaDefinition or GrowthDefinition or ItemTemplate or SkillTemplate))
            throw new InvalidDataException("請使用能力或公式專用匯入功能。");
        return store.UpdateAsync(current =>
            seedOnly && current.Any(x => x.Kind == kind) ? [] : Validate(current, batch));
    }

    public Task SaveElementAsync(ContentDefinition input, int? expectedVersion) =>
        store.UpdateAsync(current =>
        {
            var old = current.SingleOrDefault(x => x.Id == input.Id);
            if (input.Kind != Element || old?.Version != expectedVersion || old?.Version == int.MaxValue)
                throw new InvalidDataException("ID 重複、版本已變更或已達上限，請重新載入。");

            var updated = input with
            {
                Version = (expectedVersion ?? 0) + 1,
                ExternalIds = old?.ExternalIds ?? input.ExternalIds,
                References = old?.References ?? input.References
            };
            return Validate(current, [updated]);
        });

    private static ContentDefinition[] Validate(ContentDefinition[] current, ContentDefinition[] batch)
    {
        var all = current.ToDictionary(x => x.Id);
        var ids = new HashSet<string>();
        foreach (var item in batch)
        {
            item.Validate();
            if ((item.Kind == "skill") != (item is SkillTemplate)) throw new InvalidDataException("技能須使用專用模板。");
            if ((item.Kind == "item") != (item is ItemTemplate)) throw new InvalidDataException("請使用道具模板。");
            if ((item.Kind == "formula") != (item is FormulaDefinition))
                throw new InvalidDataException("請提供完整公式定義。");
            if ((item.Kind == "stat") != (item is StatDefinition))
                throw new InvalidDataException("能力資料必須使用完整能力定義。");
            if (!ids.Add(item.Id))
                throw new InvalidDataException($"重複 ID「{item.Id}」。");
            if (all.TryGetValue(item.Id, out var old) && old.Kind != item.Kind)
                throw new InvalidDataException($"不可變更 {item.Id} 的類型。");
            all[item.Id] = item;
        }

        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var stat in all.Values.OfType<StatDefinition>())
            if (!codes.Add(stat.Code)) throw new InvalidDataException($"能力代碼重複「{stat.Code}」。");

        var keys = new HashSet<(string, ExternalId)>();
        foreach (var item in all.Values)
        {
            foreach (var reference in item.References)
                if (!all.ContainsKey(reference))
                    throw new InvalidDataException($"{item.Id} 引用不存在的 ID「{reference}」。");
            foreach (var key in item.ExternalIds)
                if (!keys.Add((item.Kind, key)))
                    throw new InvalidDataException($"外部對照重複「{key.Version} / {key.Id}」。");
        }
        ValidateFormulas(all.Values);
        ValidateGrowth(all);
        return batch;
    }
}
