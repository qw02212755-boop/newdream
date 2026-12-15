using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using WloEngine.Application;
using WloEngine.Domain;

namespace WloEngine.Admin;

public partial class FormulaPanel
{
    [Inject] private ContentCatalog Catalog { get; set; } = default!;
    [Inject] private PcResearch Pc { get; set; } = default!;
    [Parameter] public string Page { get; set; } = "";
    [Parameter] public string? ItemId { get; set; }
    [Parameter] public bool Copy { get; set; }

    private FormulaDefinition[] rules = [];
    private StatDefinition[] stats = [];
    private FormulaDefinition? original;
    private string search = "", filter = "", message = "", element = "地";
    private bool roundTrial, lockedResearch, failed, enabled, approved, research;
    private string id = "", name = "", code = "", category = "自訂", description = "", target = "";
    private string expression = "", rounding = "None", variable = "LV";
    private decimal? min, max;
    private readonly Dictionary<string, decimal> inputs = new(StringComparer.OrdinalIgnoreCase)
        { ["LV"] = 100, ["CLASS"] = 0, ["REBIRTH_COUNT"] = 0, ["H"] = 0 };
    private readonly Dictionary<string, decimal> bases = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, decimal[]> bonuses = [];
    private readonly string[] layers = ["裝備", "被動", "狀態"];
    private IEnumerable<StatDefinition> Targets => stats.Where(x => x.IsDerived);
    private IEnumerable<string> Variables => FormulaEngine.ContextNames.Concat(stats.SelectMany(x =>
        new[] { MathExpression.StatVariable(x.IsDerived ? "DERIVED" : "BASE", x.Code),
            MathExpression.StatVariable("FINAL", x.Code) }));

    protected override async Task OnInitializedAsync()
    {
        stats = (await Catalog.StatsAsync()).Where(s => s.Enabled).ToArray();
        foreach (var stat in stats)
        {
            if (!stat.IsDerived) bases[stat.Code] = stat.Category == "Base"
                ? Math.Clamp(10m, stat.MinValue, stat.MaxValue ?? decimal.MaxValue) : stat.DefaultValue!.Value;
            bonuses[stat.Id] = new decimal[3];
        }
        target = Targets.FirstOrDefault()?.Id ?? "";
        await Reload();
        if (original is not { } item) return;
        id = Copy ? "" : item.Id;
        code = Copy ? "" : item.Code;
        name = item.Name;
        description = item.Description;
        expression = item.Expression;
        category = item.Category;
        target = item.TargetStatId;
        rounding = item.RoundingMode;
        research = item.Research;
        lockedResearch = Copy && item.Research;
        approved = !Copy && item.VerificationStatus == "Approved";
        enabled = !Copy && item.Enabled;
        min = item.MinValue;
        max = item.MaxValue;
        if (Copy) original = null;
    }

    private async Task Reload()
    {
        rules = await Catalog.FormulasAsync();
        original = rules.SingleOrDefault(x => x.Id == ItemId);
    }

    private FormulaDefinition Draft(bool trial = false) => new()
    {
        Kind = "formula", Id = trial && original == null ? "preview:" + Guid.NewGuid() : id.Trim(),
        Code = trial ? "preview" : code.Trim(), Name = trial ? "試算" : name.Trim(),
        Description = trial ? "草稿" : description.Trim(), Category = category.Trim(),
        Expression = expression, TargetStatId = target, Version = original?.Version ?? 1,
        SourceType = original?.SourceType ?? "Custom", VerificationStatus = approved && !research ? "Approved" : "Unverified",
        Research = research, Enabled = enabled && !research, RoundingMode = rounding, MinValue = min, MaxValue = max,
        ExternalIds = original?.ExternalIds ?? [], References = original?.References ?? []
    };

    private Dictionary<string, decimal> Context() => new()
    {
        ["LV"] = inputs["LV"], ["CLASS"] = inputs["CLASS"], ["REBIRTH_COUNT"] = inputs["REBIRTH_COUNT"],
        ["ELEMENT"] = Pc.Elements[element]["ELEMENT"]
    };

    private static string Show(decimal? value) => value?.ToString("G29", System.Globalization.CultureInfo.InvariantCulture)
        ?? "尚未設定公式或缺少輸入";

    private string Result(FormulaDefinition f, List<string>? steps = null)
    {
        try
        {
            var engine = new FormulaEngine(stats, rules, Context(), f);
            var parsed = MathExpression.Parse(f.Expression);
            steps?.Add("變數：" + string.Join("、", parsed.Variables));
            steps?.Add("依賴排序：" + string.Join(" → ", engine.DependenciesOf(f.Id)));
            decimal? Read(string key) => bases.TryGetValue(key, out var n) ? n : null;
            var value = engine.Calculate(f.Id, Read, key => bonuses[key].Sum(), s => steps?.Add(s));
            var extra = bonuses[f.TargetStatId].Sum();
            steps?.Add($"目標加成：{Show(extra)}");
            return Show(value + extra);
        }
        catch (InvalidDataException e) { return e.Message; }
        catch (OverflowException) { return "數值溢位"; }
    }

    private string Trial(string key, string group, List<string>? trace = null)
    {
        try
        {
            var values = new Dictionary<string, decimal>(bases) { ["LV"] = inputs["LV"], ["H"] = inputs["H"] };
            var result = Pc.Trial(key, group, values, s => trace?.Add(s));
            return Show(roundTrial && result.HasValue ? decimal.Round(result.Value, MidpointRounding.AwayFromZero) : result);
        }
        catch (InvalidDataException e) { return e.Message; }
    }

    private async Task Apply(Func<Task> action)
    {
        failed = true;
        try
        {
            await action();
            await Reload();
            failed = false;
            message = "已儲存變更。";
        }
        catch (InvalidDataException e) { message = e.Message; }
        catch (IOException) { message = "讀取失敗，請使用 4 MiB 以內的檔案。"; }
        catch (Microsoft.EntityFrameworkCore.DbUpdateException) { message = "資料庫寫入失敗，交易已回滾。"; }
    }

    private Task Save() => Apply(async () =>
    {
        var draft = Draft();
        await Catalog.SaveFormulaAsync(draft, original == null);
        Navigation.NavigateTo(Link("editor", draft), forceLoad: true);
    });

    private Task Import(InputFileChangeEventArgs e) => Apply(async () =>
    {
        using var reader = new StreamReader(e.File.OpenReadStream(4194304));
        await Catalog.ImportFormulasAsync(await reader.ReadToEndAsync());
    });

    private static string Link(string page, FormulaDefinition f) =>
        $"/formulas/{page}?edit={Uri.EscapeDataString(f.Id)}";
}
