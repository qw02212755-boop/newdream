using Microsoft.AspNetCore.Components;
using WloEngine.Domain;

namespace WloEngine.Admin;

public partial class GrowthPreview : IDisposable
{
    [Parameter] public string? Item { get; set; }
    private CharacterTemplate[] templates = [];
    private GrowthProfile[] profiles = [];
    private LevelCurve[] curves = [];
    private ContentDefinition[] elements = [];
    private StatDefinition[] stats = [];
    private string template = "", profile = "", curve = "", mode = "", element = "", error = "";
    private int start, target, seed = 42, count = 1;
    private long xp;
    private bool research, busy;
    private Dictionary<string, int> initial = [], weights = [], allocation = [];
    private Dictionary<string, decimal?> derived = [];
    private GrowthSimulation? result;
    private CharacterInstance? Actor => result?.First;
    private int[]? pending;
    private CancellationTokenSource? cancellation;
    private static readonly string[] Derived = ["HP", "SP", "ATK", "MATK", "DEF", "MDEF", "SPD"];
    private static readonly string[] Colors = ["#12675e", "#dc752a", "#305bbb", "#8d4898", "#a84437"];

    protected override async Task OnInitializedAsync()
    {
        var all = (await Catalog.GrowthAsync()).Where(x => x.Enabled).ToArray();
        elements = (await Catalog.ElementsAsync()).Where(x => x.Enabled).ToArray();
        stats = await Catalog.StatsAsync();
        profiles = all.OfType<GrowthProfile>().ToArray();
        curves = all.OfType<LevelCurve>().ToArray();
        templates = all.OfType<CharacterTemplate>().Where(t => profiles.Any(x => x.Id == t.GrowthProfileId)
            && curves.Any(x => x.Id == t.LevelCurveId) && elements.Any(x => x.Id == t.ElementId)).ToArray();
        if (templates.Length == 0) return;
        template = templates.FirstOrDefault(x => x.Id == Item)?.Id ?? templates[0].Id;
        SelectTemplate();
        if (profiles.Any(x => x.Id == Item)) { profile = Item!; SelectProfile(); }
        if (curves.Any(x => x.Id == Item)) { curve = Item!; SelectCurve(); }
    }

    private void SelectTemplate()
    {
        var t = templates.Single(x => x.Id == template);
        element = t.ElementId;
        profile = t.GrowthProfileId;
        curve = t.LevelCurveId;
        start = t.InitialLevel;
        initial = stats.Where(x => x.Enabled && x.IsAllocatable)
            .ToDictionary(x => x.Code, x => t.InitialStats.GetValueOrDefault(x.Code));
        SelectProfile();
        if (t is PetTemplate { Weights: { } custom })
            weights = initial.Keys.ToDictionary(k => k, k => custom.Values.GetValueOrDefault(k));
        SelectCurve();
    }

    private void SelectCurve() => target = curves.Single(x => x.Id == curve).MaxLevel;
    private void SelectProfile()
    {
        var g = profiles.Single(x => x.Id == profile);
        mode = g.Mode;
        weights = initial.Keys.ToDictionary(k => k, k => g.Weights.Values.GetValueOrDefault(k));
    }

    private GrowthPlan Plan()
    {
        var t = templates.Single(x => x.Id == template) with
        {
            InitialStats = initial, InitialLevel = start, ElementId = element, GrowthProfileId = profile, LevelCurveId = curve
        };
        if (t is PetTemplate p) t = p with { Weights = null };
        var g = profiles.Single(x => x.Id == profile) with { Mode = mode, Weights = new(weights) };
        return GrowthPlan.Create(t, g, curves.Single(x => x.Id == curve), stats, Defaults);
    }

    private async Task Run()
    {
        error = "";
        busy = true;
        result = null;
        pending = null;
        using var source = new CancellationTokenSource();
        cancellation = source;
        try
        {
            var plan = Plan();
            result = await Task.Run(() => GrowthSimulation.Run(plan, target, seed, count, source.Token), source.Token);
            allocation = plan.Codes.ToDictionary(k => k, _ => 0);
            xp = Actor!.NextCost ?? 0;
            await Calculate();
        }
        catch (OperationCanceledException) { error = "模擬已取消。"; }
        catch (InvalidDataException e) { error = e.Message; }
        finally { busy = false; cancellation = null; }
    }

    private async Task Calculate()
    {
        error = "";
        derived.Clear();
        if (Actor is not { } actor) return;
        try
        {
            var plan = actor.Plan;
            var group = plan.ElementId switch
            {
                "element.earth" => "地", "element.water" => "水", "element.fire" => "火", "element.wind" => "風", _ => null
            };
            var values = plan.Codes.Select((k, i) => (k, i)).ToDictionary(x => x.k, x => (decimal)actor.Value(x.i));
            values["LV"] = actor.Level;
            values["H"] = 0;
            if (research && group == null) throw new InvalidDataException("此元素沒有研究資料。");
            decimal? job = decimal.TryParse(plan.ClassId, out var n) ? n : plan.ClassId == null ? 0 : null;
            var formal = research ? null : await Catalog.CharacterStatsAsync(actor,
                group == null ? null : Pc.Elements[group]["ELEMENT"], job);
            foreach (var code in Derived)
                derived[code] = research ? Pc.Trial(code, group!, values) :
                    stats.Any(x => x.Enabled && x.Code == code) ? formal!.Evaluate(code) : null;
        }
        catch (Exception e) when (e is InvalidDataException or KeyNotFoundException or OverflowException)
        {
            error = e.Message;
        }
    }

    private async Task Change(string command)
    {
        if (Actor is not { } actor) return;
        error = "";
        pending = null;
        try
        {
            switch (command)
            {
                case "preview": pending = actor.Preview(allocation); return;
                case "confirm": actor.Confirm(); break;
                case "cancel": actor.Cancel(); break;
                case "gain": actor.Gain(xp); break;
            }
            allocation = actor.Plan.Codes.ToDictionary(k => k, _ => 0);
            await Calculate();
        }
        catch (Exception e) when (e is InvalidDataException or InvalidOperationException) { error = e.Message; }
    }

    private static string Points(CharacterInstance actor, int index)
    {
        int value = actor.Plan.Initial[index];
        int max = Math.Max(1, actor.Plan.Codes.Select((_, i) => actor.Value(i)).Max());
        var line = new System.Text.StringBuilder($"0,{150 - value * 140L / max}");
        var log = actor.History;
        for (int i = 0; i < log.Count; i++)
        {
            value += log[i].Added[index];
            line.Append($" {(i + 1) * 700 / log.Count},{150 - value * 140L / max}");
        }
        return line.ToString();
    }

    public void Dispose() => cancellation?.Cancel();
}
