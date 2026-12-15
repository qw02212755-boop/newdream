using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace WloEngine.Domain;

public record GrowthPlan(string TemplateId, string Name, string ElementId, string? ClassId, int Rebirth,
    int? Friendship, int Start, ImmutableArray<long> Costs, string Mode, int Points, ImmutableArray<string> Codes, ImmutableArray<int> Initial,
    ImmutableArray<int> Caps, ImmutableArray<int> Weights, string? Category = null)
{
    public static GrowthPlan Create(CharacterTemplate template, GrowthProfile profile, LevelCurve curve,
        IEnumerable<StatDefinition> stats, GrowthDefaults defaults)
    {
        template.Validate();
        profile.Validate();
        if (!template.Enabled || !profile.Enabled || !curve.Enabled ||
            template.GrowthProfileId != profile.Id || template.LevelCurveId != curve.Id ||
            template.InitialLevel > curve.MaxLevel)
            throw new InvalidDataException("模板、規則、曲線已停用、引用不符或等級超限。");
        var pet = template as PetTemplate;
        int points = profile.PointsOverride ?? defaults.PointsPerLevel[pet == null ? "hero" : "pet"];
        if (points is < 0 or > 100 || pet == null && points == 3)
            throw new InvalidDataException("每級點數超限或主角被設為每級 3 點。");
        var weights = (pet?.Weights ?? profile.Weights).Values;
        var available = stats.Where(s => s.Enabled && s.IsAllocatable && !s.IsDerived)
            .OrderBy(s => s.Code, StringComparer.Ordinal).ToArray();
        var codes = available.Select(x => x.Code).ToArray();
        if (codes.Length == 0 || template.InitialStats.Keys.Concat(weights.Keys).Except(codes).Any())
            throw new InvalidDataException("初始能力或權重含未知、停用或不可配點項目。");
        var initial = available.Select(s => template.InitialStats.TryGetValue(s.Code, out var value)
            ? value : (int)Math.Min(s.DefaultValue ?? 0, int.MaxValue)).ToArray();
        for (int i = 0; i < available.Length; i++) available[i].ValidateBase(initial[i]);
        return new(template.Id, template.Name, template.ElementId, profile.ClassId ?? template.ClassId,
            profile.RebirthStage ?? 0, pet?.InitialFriendship, template.InitialLevel, [.. curve.Compile()],
            profile.Mode, points, [.. codes], [.. initial],
            available.Select(s => (int)Math.Min(s.MaxValue!.Value, int.MaxValue)).ToImmutableArray(),
            codes.Select(k => weights.GetValueOrDefault(k)).ToImmutableArray(), template.Category);
    }

    public CharacterInstance Spawn(int seed) => Friendship.HasValue
        ? new PetInstance(this, seed) : new CharacterInstance(this, seed);
}

public record LevelGain(int Level, long Cost, int Award, ImmutableArray<int> Added, int Remaining);

[JsonDerivedType(typeof(PetInstance), "pet")]
public class CharacterInstance
{
    [JsonInclude] public Guid Id { get; private set; } = Guid.NewGuid();
    [JsonInclude] public ImmutableArray<SkillRank> Learned { get; private set; } = [];
    public IEnumerable<SkillRank> AvailableSkills() => Learned.Concat(Bag.Worn().Select(h => h.Item.Template.GrantedSkill).OfType<SkillRank>());
    public bool Learn(SkillRank rank)
    {
        rank.Validate();
        if (Learned.Any(x => x.Template.Id == rank.Template.Id && x.Template.Version == rank.Template.Version && x.Level >= rank.Level)) return false;
        rank.Template.Require(this);
        Learned = Learned.RemoveAll(x => x.Template.Id == rank.Template.Id && x.Template.Version == rank.Template.Version).Add(rank);
        return true;
    }
    public GrowthPlan Plan { get; private set; }
    [JsonIgnore] public Inventory Bag => inventory ??= new(Id, 40);
    private Inventory? inventory;
    public void BindBag(Inventory bag) => inventory = bag.CharacterId == Id ? bag : throw new InvalidDataException("背包持有人不符。");
    public void ChangeBag(BagCommand command, string form = "初始") => inventory = Bag.Apply(command, this, form);
    [JsonInclude] public EntryRecord? Entry { get; private set; }
    [JsonIgnore] public int DisplayLevel => Level;
    [JsonIgnore] public int? PreTransitionLevel => Entry?.PreviousLevel;
    [JsonIgnore] public int ClassChangeCount => Entry != null || !string.IsNullOrEmpty(Plan.ClassId) ? 1 : 0;
    // 研究候選，正式情境仍由 DisplayLevelPolicy 選取。
    [JsonIgnore] public int EffectiveStatLevel => DisplayLevel + ClassChangeCount * 100;
    [JsonIgnore] public bool EligibleForSkillQuest => Entry != null;

    internal void SandboxRebirth(int drop, int extra, string allocation)
    {
        if (this is not PetInstance || drop < 0 || drop >= Level || extra < 0)
            throw new InvalidDataException("等級換算或額外點數不合法。");
        Level -= drop;
        Experience = 0;
        Plan = Plan with { Rebirth = checked(Plan.Rebirth + 1) };
        Unspent = checked(Unspent + extra);
        if (allocation == "保留") return;
        Preview(new Dictionary<string, int> { [allocation] = extra });
        Confirm();
    }

    internal void Enter(EntryRecord entry)
    {
        Entry = entry;
        Plan = Plan with { ClassId = entry.Class.Id };
        Level = entry.NewLevel;
        // 自訂政策保留累積經驗，跨階段不挪用級內餘額。
        Experience = 0;
    }
    public int Seed { get; }
    [JsonInclude] public int Level { get; private set; }
    [JsonInclude] public long Experience { get; private set; }
    [JsonInclude] public long TotalExperience { get; private set; }
    [JsonInclude] internal int[] PointsByStat { get; private set; }
    [JsonInclude] internal List<LevelGain> LevelHistory { get; private set; } = [];
    [JsonInclude] public int Unspent { get; private set; }
    [JsonInclude] internal uint RandomState { get; private set; }
    [JsonInclude] internal long[] Credits { get; private set; }
    [JsonIgnore] public long? NextCost => Level > Plan.Costs.Length ? null : Plan.Costs[Level - 1];
    [JsonIgnore] public int Spent => PointsByStat.Sum();
    [JsonIgnore] public IReadOnlyList<int> Allocated => Array.AsReadOnly(PointsByStat);
    [JsonIgnore] public IReadOnlyList<LevelGain> History => LevelHistory.AsReadOnly();
    private int[]? pending;

    public CharacterInstance(GrowthPlan plan, int seed)
    {
        Plan = plan;
        Seed = seed;
        RandomState = unchecked((uint)seed);
        Level = plan.Start;
        PointsByStat = new int[plan.Codes.Length];
        Credits = new long[PointsByStat.Length];
    }

    public int Value(int index) => Plan.Initial[index] + PointsByStat[index];

    public int[] Preview(IReadOnlyDictionary<string, int> changes)
    {
        pending = null;
        var requested = new int[PointsByStat.Length];
        int remaining = Unspent;
        foreach (var (code, amount) in changes)
        {
            var index = Plan.Codes.IndexOf(code);
            if (index < 0 || amount < 0 || amount > remaining || amount > Plan.Caps[index] - Value(index))
                throw new InvalidDataException($"{code} 無法配點，請檢查可用點數、上下限與能力類型。");
            remaining -= amount;
            requested[index] = amount;
        }
        pending = requested;
        return requested.Select((n, i) => n + Value(i)).ToArray();
    }

    public void Cancel() => pending = null;

    public void Confirm()
    {
        if (pending == null) throw new InvalidOperationException("請先預覽配點。");
        for (int i = 0; i < pending.Length; i++)
        {
            PointsByStat[i] += pending[i];
            Unspent -= pending[i];
        }
        Cancel();
    }

    public void Gain(long amount) => Advance(amount, true, CancellationToken.None);

    internal void Advance(long amount, bool log, CancellationToken token)
    {
        if (amount < 0) throw new InvalidDataException("經驗值不得為負。");
        Cancel();
        while (amount > 0 && NextCost is long required)
        {
            token.ThrowIfCancellationRequested();
            long received = Math.Min(required - Experience, amount);
            Experience += received;
            TotalExperience += received;
            amount -= received;
            if (Experience < required) break;
            Experience = 0;
            Level++;
            Unspent += Plan.Points;
            int[]? added = log ? new int[PointsByStat.Length] : null;
            if (Plan.Mode != "Manual")
            {
                for (int n = 0; n < Plan.Points; n++)
                {
                    var index = Choose();
                    if (index < 0) break;
                    PointsByStat[index]++;
                    Unspent--;
                    if (added != null) added[index]++;
                }
            }
            if (added != null) LevelHistory.Add(new(Level, required, Plan.Points, [.. added], Unspent));
        }
    }

    private int Choose()
    {
        long total = 0, best = long.MinValue;
        int winner = -1;
        for (int i = 0; i < PointsByStat.Length; i++)
        {
            int weight = Plan.Weights[i];
            if (weight <= 0 || Value(i) >= Plan.Caps[i]) continue;
            total += weight;
            long rank = Plan.Mode == "FixedRatio" ? Credits[i] += weight : weight;
            if (rank > best) { best = rank; winner = i; }
        }
        if (winner < 0) return -1;
        if (Plan.Mode == "FixedRatio") Credits[winner] -= total;
        if (Plan.Mode != "WeightedRandom") return winner;

        // 固定 32 位元序列，持久化狀態使逐級與批次共用同一組抽樣。
        RandomState = unchecked(1664525u * RandomState + 1013904223u);
        long ticket = (long)(((ulong)RandomState * (ulong)total) >> 32);
        for (int i = 0; i < PointsByStat.Length; i++)
            if (Value(i) < Plan.Caps[i] && (ticket -= Plan.Weights[i]) < 0) return i;
        return -1;
    }
}

public sealed class PetInstance(GrowthPlan plan, int seed) : CharacterInstance(plan, seed)
{
    public int Friendship { get; init; } = plan.Friendship ?? throw new InvalidDataException("缺少寵物友好度。");
}
