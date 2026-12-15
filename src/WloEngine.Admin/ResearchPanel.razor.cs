using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using System.Text;
using System.Text.Json;
using WloEngine.Application;
using WloEngine.Domain;

namespace WloEngine.Admin;

public partial class ResearchPanel
{
    [Parameter] public string Page { get; set; } = "";
    string kind = "PET", version = "", source = "", type = "", sample = "", message = "", error = "", expression = "", curve = "", template = "", metric = "STR";
    Dictionary<string, string> manual = new();
    Observation[] all = [], pending = [];
    Observation[] Filtered => all.Where(x => x.Kind == kind && (version == "" || x["GameVersion"] == version)
        && (source == "" || x["SourceId"] == source) && (type == "" || x["ObservationType"] == type)
        && (sample == "" || x["SampleId"].Contains(sample, StringComparison.OrdinalIgnoreCase))).ToArray();
    LevelCurve[] curves = [];
    PetTemplate[] templates = [];
    GrowthDefinition[] growth = [];
    StatDefinition[] stats = [];
    FormulaDefinition[] formulas = [];
    PetReport[] pets = [];
    ExperienceReport[] experiences = [];
    ModelResult[] models = [];
    Dictionary<string, (double? ConfiguredGrowthWeight, double Simulated)> weights = new();
    string report = "";
    static string Caption(string cohort)
    {
        string[] names = ["類別", "版本", "組建", "地區", "性質", "模板", "對象", "轉生次數", "轉生狀態", "職業", "元素"];
        return string.Join(" · ", names.Zip(JsonSerializer.Deserialize<string[]>(cohort)!)
            .Where(p => p.Second != "").Select(p => p.First + " " + p.Second));
    }
    static string Field(string key) => key switch
    {
        "SampleId" => "樣本",
        "GameVersion" => "版本",
        "Build" => "組建",
        "Region" => "地區",
        "TemplateId" => "模板",
        "InstanceId" => "個體",
        "ObservationGroupId" => "觀測組",
        "ObservationType" => "觀測類型",
        "Sequence" => "序號",
        "ObservedAt" => "觀測時間",
        "Level" => "等級",
        "GrowthCause" => "成長原因",
        "Loadout" => "穿戴狀態",
        "RebirthCount" => "轉生次數",
        "SourceId" => "來源",
        "Evidence" => "佐證",
        "VerificationStatus" => "驗證狀態",
        "NextLevelRequired" => "下級需求",
        "LevelBefore" => "原等級",
        "LevelAfter" => "新等級",
        "StatCap" => "能力上限",
        "Class" => "職業",
        "Element" => "元素",
        "Notes" => "備註",
        "SubjectType" => "對象類別",
        "MaxRule" => "滿級規則",
        "CurrentExpBefore" => "升級前經驗",
        "CurrentExpAfter" => "升級後經驗",
        "PointsAwarded" => "發點",
        "ExpGained" => "獲得經驗",
        "CumulativeExp" => "累積經驗",
        "MaxLevel" => "滿級",
        "BonusSources" => "加成來源",
        "Friendship" => "友好度",
        "PetId" => "寵物",
        "CharacterId" => "人物",
        "GrowthRecord" => "成長紀錄",
        _ when key.StartsWith("Initial") => "初始",
        _ when key.StartsWith("Current") => "當前",
        _ when key.StartsWith("Before") => "轉換前",
        _ when key.StartsWith("After") => "轉換後",
        _ => ""
    };
    protected override async Task OnInitializedAsync()
    {
        kind = Page switch { "research/experience" => "LEVEL", "research/comparison" => "CHARACTER", _ => "PET" };
        all = Store.Read();
        growth = await Catalog.GrowthAsync();
        stats = await Catalog.StatsAsync();
        formulas = await Catalog.FormulasAsync();
        curves = growth.OfType<LevelCurve>().Where(x => x.Enabled).ToArray();
        templates = growth.OfType<PetTemplate>().Where(x => x.Enabled).ToArray();
        curve = curves.FirstOrDefault()?.Id ?? "";
        Refresh();
    }
    static string Link(string data) => "data:application/octet-stream;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(data));
    static string Show(object? v) => v switch { null => "未知", double d => d.ToString("0.####"), decimal n => n.ToString("0.####"), _ => v.ToString()! };
    static string Percent(double? d) => d?.ToString("P2") ?? "未知";
    void ChangeKind()
    {
        manual.Clear(); pending = []; message = version = source = sample = type = "";
        Refresh();
    }
    void Refresh()
    {
        error = report = "";
        pets = []; experiences = []; models = []; weights.Clear();
        try
        {
            var data = Filtered;
            if (data.Length == 0) return;
            switch (Page)
            {
                case "research/pet-growth":
                    pets = PetGrowthAnalyzer.Analyze(data, all);
                    if (templates.FirstOrDefault(t => t.Id == template) is { } pet)
                    {
                        var plan = GrowthPlan.Create(pet, growth.OfType<GrowthProfile>().Single(g => g.Id == pet.GrowthProfileId),
                            curves.Single(c => c.Id == pet.LevelCurveId), stats, Defaults);
                        var result = GrowthSimulation.Run(plan, Math.Min(plan.Start + 99, plan.Costs.Length + 1), 42, 100, default);
                        foreach (var s in result.Statistics)
                            weights[s.Code] = (plan.Weights.Sum() == 0 ? null : (double)plan.Weights[plan.Codes.IndexOf(s.Code)] / plan.Weights.Sum(), s.Share);
                    }
                    break;
                case "research/experience":
                    experiences = ExperienceCurveAnalyzer.Analyze(data, curves.FirstOrDefault(x => x.Id == curve)?.Compile() ?? [], expression);
                    break;
                case "research/comparison":
                    models = data.SelectMany(new ObservationComparison(Pc, stats, formulas).Compare).ToArray();
                    break;
                default: return;
            }
            report = Link(JsonSerializer.Serialize(new
            {
                Page,
                curve,
                expression,
                template,
                Weights = weights.ToDictionary(p => p.Key, p => new { p.Value.ConfiguredGrowthWeight, p.Value.Simulated }),
                pets,
                experiences,
                models,
                Observations = data.Select(x => x.Fields)
            }));
        }
        catch (Exception ex) { error = ex.Message; }
    }
    void Preview(string text, bool json)
    {
        pending = []; message = error = "";
        try { pending = ObservationFile.Parse(kind, text, json, all); }
        catch (Exception ex) { error = ex.Message; }
    }
    async Task Upload(InputFileChangeEventArgs e)
    {
        pending = []; message = error = "";
        try
        {
            using var reader = new StreamReader(e.File.OpenReadStream(2_097_152), new UTF8Encoding(false, true), false);
            Preview(await reader.ReadToEndAsync(), e.File.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) { error = ex.Message; }
    }
    void Commit()
    {
        try
        {
            Store.Insert(pending);
            all = Store.Read();
            message = $"已保存 {pending.Length} 筆";
            manual.Clear(); pending = []; Refresh();
        }
        catch (Exception ex) { error = ex.Message; }
    }
}
