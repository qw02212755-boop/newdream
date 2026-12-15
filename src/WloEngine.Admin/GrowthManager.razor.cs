using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using WloEngine.Domain;

namespace WloEngine.Admin;

public partial class GrowthManager
{
    [Parameter] public string Page { get; set; } = "";
    private string Kind => Page switch { "characters" => "character", "pets" => "pet", "level-curves" => "curve", _ => "growth" };
    private GrowthDefinition[] all = [];
    private ContentDefinition[] elements = [];
    private string[] keys = [];
    private IEnumerable<GrowthDefinition> Items => all.Where(x => x.Kind == Kind);
    private GrowthDefinition? original;
    private string id = "", name = "", description = "", code = "", category = "", mode = "", element = "";
    private string profile = "", curve = "", classId = "", appearance = "", portrait = "", skills = "";
    private string requirements = "", expression = "", acquisition = "", message = "", search = "", filter = "";
    private bool editing, enabled, overrideWeights, ride, trade, equip, job, rebirth, evolve, table, failed;
    private int start, max, friend, limit;
    private int? points, stage;
    private Dictionary<string, int> initial = [], weights = [];
    public static readonly Dictionary<string, string> Modes = new()
    {
        ["Manual"] = "手動配點", ["WeightedRandom"] = "權重隨機", ["FixedRatio"] = "固定比例", ["Custom"] = "自訂優先順序"
    };

    private static string Group(GrowthDefinition row) => row switch
    {
        CharacterTemplate t => t.Category, GrowthProfile g => g.Mode,
        LevelCurve c => c.Expression == null ? "逐級表" : "公式", _ => ""
    };

    private static string Translate(string group) => group switch
    {
        "Hero" => "主角", "HumanPet" => "人寵", "BeastPet" => "獸寵", "SpecialPet" => "特殊寵物",
        _ => Modes.GetValueOrDefault(group, group)
    };

    private string Summary(GrowthDefinition row) => row switch
    {
        CharacterTemplate t => $"{elements.FirstOrDefault(e => e.Id == t.ElementId)?.Name} · 等級 {t.InitialLevel} · {all.First(x => x.Id == t.GrowthProfileId).Name}",
        LevelCurve c => $"最高 {c.MaxLevel} 級 · {c.Expression ?? "逐級設定"}",
        GrowthProfile g => g.PointsOverride is int n ? $"每級 {n} 點" : "沿用預設點數", _ => ""
    };

    protected override async Task OnInitializedAsync()
    {
        elements = await Catalog.ElementsAsync();
        all = await Catalog.GrowthAsync();
        keys = (await Catalog.StatsAsync()).Where(x => x.IsAllocatable).Select(x => x.Code).ToArray();
    }

    private void Edit(GrowthDefinition? row, bool copy = false)
    {
        editing = true;
        message = "";
        original = copy ? null : row;
        id = original?.Id ?? "";
        code = original?.Code ?? "";
        name = row?.Name ?? "";
        description = row?.Description ?? "";
        enabled = row?.Enabled ?? true;
        var t = row as CharacterTemplate;
        var pet = row as PetTemplate;
        var g = row as GrowthProfile;
        var c = row as LevelCurve;
        category = t?.Category ?? (Kind == "pet" ? "HumanPet" : "Hero");
        element = t?.ElementId ?? elements.FirstOrDefault()?.Id ?? "";
        profile = t?.GrowthProfileId ?? (Kind == "pet" ? "growth.power" : "growth.manual");
        curve = t?.LevelCurveId ?? "curve.linear";
        start = t?.InitialLevel ?? 1;
        classId = t?.ClassId ?? g?.ClassId ?? "";
        appearance = t?.AppearanceId ?? "";
        portrait = t?.PortraitId ?? "";
        skills = string.Join(",", t?.SkillIds ?? []);
        initial = keys.ToDictionary(k => k, k => t?.InitialStats.GetValueOrDefault(k) ?? 0);
        overrideWeights = pet?.Weights != null;
        weights = keys.ToDictionary(k => k, k => (pet?.Weights ?? g?.Weights)?.Values.GetValueOrDefault(k) ?? 0);
        friend = pet?.InitialFriendship ?? 0;
        limit = pet?.MaxFriendship ?? 100;
        acquisition = pet?.Acquisition ?? "";
        ride = pet?.Rideable ?? false;
        trade = pet?.Tradable ?? false;
        equip = pet?.Equippable ?? false;
        job = pet?.CanChangeClass ?? false;
        rebirth = pet?.CanRebirth ?? false;
        evolve = pet?.CanEvolve ?? false;
        mode = g?.Mode ?? "Manual";
        points = g?.PointsOverride;
        stage = g?.RebirthStage;
        max = c?.MaxLevel ?? 100;
        table = c?.Requirements != null;
        requirements = string.Join(",", c?.Requirements ?? []);
        expression = c?.Expression ?? "LV * 100";
    }

    private static string? Optional(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private GrowthDefinition Draft()
    {
        var shell = original ?? Items.First();
        GrowthDefinition row = Kind switch
        {
            "growth" => ((GrowthProfile)shell) with { Mode = mode, PointsOverride = points, Weights = new(weights),
                ClassId = Optional(classId), RebirthStage = stage },
            "curve" => ((LevelCurve)shell) with { MaxLevel = max, Expression = table ? null : expression,
                Requirements = table ? requirements.Split(',').Select(x => long.TryParse(x, out var n)
                    ? n : throw new InvalidDataException("請輸入整數經驗需求。")).ToArray() : null },
            _ => ((CharacterTemplate)shell) with { Category = category, ElementId = element, InitialLevel = start,
                GrowthProfileId = profile, LevelCurveId = curve, InitialStats = initial, ClassId = Optional(classId),
                AppearanceId = Optional(appearance), PortraitId = Optional(portrait),
                SkillIds = skills.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) }
        };
        if (row is PetTemplate p)
            row = p with { InitialFriendship = friend, MaxFriendship = limit, Acquisition = acquisition,
                Rideable = ride, Tradable = trade, Equippable = equip, CanChangeClass = job, CanRebirth = rebirth,
                CanEvolve = evolve, Weights = overrideWeights ? new(weights) : null };
        return row with { Id = id.Trim(), Code = code.Trim(), Name = name.Trim(), Description = description.Trim(),
            Enabled = enabled, Version = original?.Version ?? 1, References = original?.References ?? [],
            ExternalIds = original?.ExternalIds ?? [] };
    }

    private Task Save() => Apply(() => Catalog.SaveGrowthAsync(Draft(), original == null));
    private Task Import(InputFileChangeEventArgs e) => Apply(async () =>
    {
        using var reader = new StreamReader(e.File.OpenReadStream(4194304));
        await Catalog.ImportGrowthAsync(await reader.ReadToEndAsync(), Kind);
    });

    private async Task Apply(Func<Task> action)
    {
        failed = true;
        try
        {
            await action();
            all = await Catalog.GrowthAsync();
            failed = editing = false;
            message = "已儲存變更。";
        }
        catch (InvalidDataException e) { message = e.Message; }
        catch (IOException) { message = "讀取失敗，檔案上限為 4 MiB。"; }
        catch (Microsoft.EntityFrameworkCore.DbUpdateException) { message = "資料庫寫入失敗，已回滾。"; }
    }
}
