using System.Text.Json;
using WloEngine.Domain;

namespace WloEngine.Application;

public sealed partial class ContentCatalog
{
    public async Task<StatDefinition[]> StatsAsync() =>
        (await store.ReadAsync()).OfType<StatDefinition>().OrderBy(x => x.DisplayOrder)
            .ThenBy(x => x.Code, StringComparer.Ordinal).ToArray();

    public async Task<string> ExportStatsAsync() => JsonSerializer.Serialize(await StatsAsync(), Format);

    public Task ImportStatsAsync(string json, bool seedOnly = false)
    {
        StatDefinition[]? batch;
        try
        {
            batch = JsonSerializer.Deserialize<StatDefinition[]>(json, Format);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"JSON 格式錯誤或缺少必要欄位，位置 {e.Path}。", e);
        }

        if (batch is not { Length: > 0 } || batch.Any(x => x is null))
            throw new InvalidDataException("請提供非空的能力陣列。");

        return store.UpdateAsync(current =>
        {
            if (seedOnly && current.Any(x => x is StatDefinition)) return [];
            var existing = current.OfType<StatDefinition>().ToDictionary(x => x.Id);
            var changes = new List<ContentDefinition>();
            foreach (var item in Validate(current, batch).Cast<StatDefinition>())
            {
                if (!existing.TryGetValue(item.Id, out var old))
                    changes.Add(item);
                else if (JsonSerializer.Serialize(old, Format) != JsonSerializer.Serialize(item, Format))
                    changes.Add(NextVersion(item, old.Version));
            }
            return changes.ToArray();
        });
    }

    private static StatDefinition NextVersion(StatDefinition item, int version)
    {
        if (item.Version != version || version == int.MaxValue)
            throw new InvalidDataException($"{item.Code} 版本衝突，請重新取得最新資料。");
        return item with { Version = version + 1 };
    }

    public Task SaveStatAsync(StatDefinition item, bool create) => store.UpdateAsync(current =>
    {
        var old = current.OfType<StatDefinition>().SingleOrDefault(x => x.Id == item.Id);
        if (create && old != null) throw new InvalidDataException($"重複 ID「{item.Id}」。");
        if (!create && old == null) throw new InvalidDataException("找不到原始能力。");
        return Validate(current, [old == null ? item with { Version = 1 } : NextVersion(item, old.Version)]);
    });
}
