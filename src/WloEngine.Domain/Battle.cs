using System.Security.Cryptography;
using System.Text;

namespace WloEngine.Domain;

public enum BattleSide { Ally, Enemy }

public enum BattleCommandKind { Attack, Skill, Defend, Flee, UseItem }

/// <summary>進入戰鬥時的單位快照。正式能力值由既有能力與公式系統計算後填入。</summary>
public sealed record BattleUnitSnapshot(
    string Id,
    string Name,
    BattleSide Side,
    int Level,
    int MaxHp,
    int Hp,
    int Attack,
    int Defense,
    int Speed,
    string ElementId);

public sealed class BattleUnit
{
    public BattleUnitSnapshot Snapshot { get; }
    public int Hp { get; internal set; }
    public bool Defending { get; internal set; }
    public bool IsAlive => Hp > 0;
    public string Id => Snapshot.Id;
    public BattleSide Side => Snapshot.Side;

    public BattleUnit(BattleUnitSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (string.IsNullOrWhiteSpace(snapshot.Id) || string.IsNullOrWhiteSpace(snapshot.Name) ||
            snapshot.Level < 1 || snapshot.MaxHp <= 0 || snapshot.Hp < 0 || snapshot.Hp > snapshot.MaxHp ||
            snapshot.Attack < 0 || snapshot.Defense < 0 || snapshot.Speed < 0)
            throw new InvalidDataException("戰鬥單位快照無效。");
        Snapshot = snapshot;
        Hp = snapshot.Hp;
    }
}

/// <summary>玩家意圖。RequestId 是冪等鍵，重送同一請求不會重複結算。</summary>
public sealed record BattleCommand(
    string UnitId,
    BattleCommandKind Kind,
    string? TargetId,
    Guid RequestId,
    int SkillPowerPercent = 100,
    string? ItemId = null);

/// <summary>結算事件。客戶端只依序播放事件，不自行重算結果。</summary>
public sealed record BattleEvent(
    long Sequence,
    int Round,
    string Kind,
    string ActorId,
    string? TargetId,
    int Amount,
    string Message);

public sealed record BattleReward(long Experience, long Currency, string? ItemId, int ItemQuantity);

/// <summary>戰鬥單位的持久化狀態。</summary>
public sealed record BattleUnitState(BattleUnitSnapshot Snapshot, int Hp, bool Defending);

/// <summary>
/// 戰鬥工作階段完整快照，含隨機子串流與待結算指令，
/// 伺服器重啟後可還原並繼續同一場戰鬥。
/// </summary>
public sealed record BattleSessionSnapshot(
    Guid Id,
    int Seed,
    int Round,
    long Version,
    bool IsFinished,
    BattleSide? Winner,
    bool Escaped,
    bool RewardClaimed,
    BattleUnitState[] Units,
    BattleEvent[] Events,
    BattleCommand[] Pending,
    Guid[] SeenRequests,
    Dictionary<string, ulong> RandomStreams,
    long Sequence);

/// <summary>
/// 回合戰鬥聚合根：收集指令、依速度排序、逐筆結算並產生不可變事件。
/// 相同初始快照、指令、規則與種子必須產生相同事件序列與快照雜湊。
/// 未驗證的研究公式不得直接寫入此處；正式傷害參數由呼叫端以快照與技能倍率提供。
/// </summary>
public sealed class BattleSession
{
    private readonly Dictionary<string, BattleUnit> _units = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BattleCommand> _pending = new(StringComparer.Ordinal);
    private readonly HashSet<Guid> _seenRequests = [];
    private readonly Dictionary<string, ulong> _randomStreams = new(StringComparer.Ordinal);
    private readonly List<BattleEvent> _events = [];
    private long _sequence;

    public Guid Id { get; }
    public int Seed { get; }
    public int Round { get; private set; } = 1;
    public long Version { get; private set; }
    public bool IsFinished { get; private set; }
    public BattleSide? Winner { get; private set; }
    public bool Escaped { get; private set; }
    public bool RewardClaimed { get; private set; }
    public IReadOnlyCollection<BattleUnit> Units => _units.Values;
    public IReadOnlyList<BattleEvent> Events => _events.AsReadOnly();

    public BattleSession(Guid id, int seed, IEnumerable<BattleUnitSnapshot> units)
    {
        if (id == Guid.Empty) throw new InvalidDataException("缺少戰鬥識別碼。");
        Id = id;
        Seed = seed;
        foreach (var snapshot in units)
        {
            if (!_units.TryAdd(snapshot.Id, new BattleUnit(snapshot)))
                throw new InvalidDataException("戰鬥單位識別碼重複。");
        }
        if (!_units.Values.Any(u => u.Side == BattleSide.Ally && u.IsAlive) ||
            !_units.Values.Any(u => u.Side == BattleSide.Enemy && u.IsAlive))
            throw new InvalidDataException("戰鬥雙方都須有存活單位。");
    }

    /// <summary>送出指令。相同 RequestId 重送回傳 false 且不改變狀態。</summary>
    public bool Submit(BattleCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (IsFinished) throw new InvalidOperationException("戰鬥已結束。");
        if (command.RequestId == Guid.Empty) throw new InvalidDataException("缺少指令請求識別碼。");
        if (_seenRequests.Contains(command.RequestId)) return false;
        if (!_units.TryGetValue(command.UnitId, out var actor) || !actor.IsAlive)
            throw new InvalidOperationException("下令單位不存在或已倒下。");
        if (command.SkillPowerPercent is < 0 or > 1000)
            throw new InvalidDataException("技能倍率超限。");
        if (command.Kind is BattleCommandKind.Attack or BattleCommandKind.Skill)
        {
            if (command.TargetId == null || !_units.TryGetValue(command.TargetId, out var target) ||
                !target.IsAlive || target.Side == actor.Side)
                throw new InvalidOperationException("攻擊目標無效。");
        }
        if (command.Kind == BattleCommandKind.UseItem && string.IsNullOrWhiteSpace(command.ItemId))
            throw new InvalidDataException("使用物品須指定物品。");

        _seenRequests.Add(command.RequestId);
        _pending[command.UnitId] = command;
        Version++;
        return true;
    }

    /// <summary>結算一回合。未下令的存活單位預設攻擊速度最慢的敵方單位；無目標時防禦。</summary>
    public IReadOnlyList<BattleEvent> ResolveRound()
    {
        if (IsFinished) throw new InvalidOperationException("戰鬥已結束。");
        var roundEvents = new List<BattleEvent>();
        foreach (var unit in _units.Values) unit.Defending = false;

        var commands = _units.Values
            .Where(u => u.IsAlive)
            .Select(u => _pending.TryGetValue(u.Id, out var command) ? command : DefaultCommand(u))
            .OrderByDescending(c => _units[c.UnitId].Snapshot.Speed)
            .ThenBy(c => c.UnitId, StringComparer.Ordinal)
            .ToArray();
        _pending.Clear();

        foreach (var command in commands)
        {
            if (IsFinished) break;
            var actor = _units[command.UnitId];
            if (!actor.IsAlive) continue;
            switch (command.Kind)
            {
                case BattleCommandKind.Defend:
                    actor.Defending = true;
                    AddEvent(roundEvents, "defend", actor.Id, null, 0, $"{actor.Snapshot.Name} 採取防禦。");
                    break;
                case BattleCommandKind.Flee:
                    ResolveFlee(roundEvents, actor);
                    break;
                case BattleCommandKind.UseItem:
                    AddEvent(roundEvents, "item", actor.Id, command.TargetId, 0,
                        $"{actor.Snapshot.Name} 使用 {command.ItemId}。");
                    break;
                default:
                    ResolveAttack(roundEvents, actor, command);
                    break;
            }
            CheckFinished(roundEvents);
        }

        if (!IsFinished) Round++;
        Version++;
        return roundEvents.AsReadOnly();
    }

    /// <summary>領取戰鬥獎勵至背包。背包滿時不標記已領；重複領取擲出例外。</summary>
    public bool ClaimReward(BattleReward reward, Inventory inventory, int rewardMaxStack = 99)
    {
        ArgumentNullException.ThrowIfNull(reward);
        ArgumentNullException.ThrowIfNull(inventory);
        if (!IsFinished || Escaped || Winner != BattleSide.Ally)
            throw new InvalidOperationException("戰鬥未獲勝，無法領取獎勵。");
        if (RewardClaimed)
            throw new InvalidOperationException("戰鬥獎勵已領取，不得重複領獎。");
        if (reward.ItemId != null && reward.ItemQuantity > 0 &&
            !inventory.TryAdd(reward.ItemId, reward.ItemQuantity, rewardMaxStack))
            return false;
        RewardClaimed = true;
        Version++;
        return true;
    }

    public BattleSessionSnapshot SnapshotState() => new(
        Id, Seed, Round, Version, IsFinished, Winner, Escaped, RewardClaimed,
        _units.Values.Select(u => new BattleUnitState(u.Snapshot, u.Hp, u.Defending)).ToArray(),
        _events.ToArray(),
        _pending.Values.ToArray(),
        _seenRequests.ToArray(),
        new Dictionary<string, ulong>(_randomStreams, StringComparer.Ordinal),
        _sequence);

    public static BattleSession Restore(BattleSessionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        // 已結束戰鬥可能有一方全滅，先以存活狀態建立再還原實際生命值。
        var session = new BattleSession(snapshot.Id, snapshot.Seed,
            snapshot.Units.Select(u => u.Snapshot with { Hp = Math.Max(1, u.Hp) }));
        foreach (var state in snapshot.Units)
        {
            session._units[state.Snapshot.Id].Hp = state.Hp;
            session._units[state.Snapshot.Id].Defending = state.Defending;
        }
        session.Round = snapshot.Round;
        session.Version = snapshot.Version;
        session.IsFinished = snapshot.IsFinished;
        session.Winner = snapshot.Winner;
        session.Escaped = snapshot.Escaped;
        session.RewardClaimed = snapshot.RewardClaimed;
        session._events.AddRange(snapshot.Events);
        foreach (var command in snapshot.Pending) session._pending[command.UnitId] = command;
        foreach (var request in snapshot.SeenRequests) session._seenRequests.Add(request);
        foreach (var (stream, state) in snapshot.RandomStreams) session._randomStreams[stream] = state;
        session._sequence = snapshot.Sequence;
        return session;
    }

    public string SnapshotHash()
    {
        var builder = new StringBuilder();
        builder.Append(Id).Append('|').Append(Seed).Append('|').Append(Round)
            .Append('|').Append(IsFinished).Append('|').Append(Winner).Append('|').Append(Escaped);
        foreach (var unit in _units.Values.OrderBy(u => u.Id, StringComparer.Ordinal))
            builder.Append('|').Append(unit.Id).Append(':').Append(unit.Hp).Append(':').Append(unit.Defending);
        builder.Append("|events:").Append(_events.Count);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    private BattleCommand DefaultCommand(BattleUnit unit)
    {
        var target = _units.Values
            .Where(u => u.IsAlive && u.Side != unit.Side)
            .OrderBy(u => u.Snapshot.Speed)
            .ThenBy(u => u.Id, StringComparer.Ordinal)
            .FirstOrDefault();
        return target == null
            ? new BattleCommand(unit.Id, BattleCommandKind.Defend, null, Guid.NewGuid())
            : new BattleCommand(unit.Id, BattleCommandKind.Attack, target.Id, Guid.NewGuid());
    }

    private void ResolveAttack(List<BattleEvent> roundEvents, BattleUnit actor, BattleCommand command)
    {
        if (command.TargetId == null || !_units.TryGetValue(command.TargetId, out var target) || !target.IsAlive)
        {
            AddEvent(roundEvents, "missed-target", actor.Id, command.TargetId, 0,
                $"{actor.Snapshot.Name} 的目標已倒下，行動取消。");
            return;
        }
        var baseDamage = Math.Max(1,
            actor.Snapshot.Attack * command.SkillPowerPercent / 100 - target.Snapshot.Defense / 2);
        var roll = NextInt("damage", 90, 111);
        var damage = Math.Max(1, baseDamage * roll / 100);
        if (target.Defending) damage = Math.Max(1, damage / 2);
        target.Hp = Math.Max(0, target.Hp - damage);
        AddEvent(roundEvents, target.IsAlive ? "damage" : "defeated", actor.Id, target.Id, damage,
            $"{actor.Snapshot.Name} 對 {target.Snapshot.Name} 造成 {damage} 點傷害。");
    }

    private void ResolveFlee(List<BattleEvent> roundEvents, BattleUnit actor)
    {
        var success = NextInt("flee", 0, 100) < 50;
        AddEvent(roundEvents, success ? "flee-success" : "flee-failed", actor.Id, null, 0,
            success ? $"{actor.Snapshot.Name} 成功逃跑。" : $"{actor.Snapshot.Name} 逃跑失敗。");
        if (success)
        {
            Escaped = true;
            IsFinished = true;
        }
    }

    private void CheckFinished(List<BattleEvent> roundEvents)
    {
        if (IsFinished) return;
        var allyAlive = _units.Values.Any(u => u.Side == BattleSide.Ally && u.IsAlive);
        var enemyAlive = _units.Values.Any(u => u.Side == BattleSide.Enemy && u.IsAlive);
        if (allyAlive && enemyAlive) return;
        IsFinished = true;
        Winner = allyAlive ? BattleSide.Ally : enemyAlive ? BattleSide.Enemy : null;
        AddEvent(roundEvents, "finished", string.Empty, null, 0,
            Winner == BattleSide.Ally ? "戰鬥勝利。" : Winner == BattleSide.Enemy ? "戰鬥失敗。" : "雙方同時倒下。");
    }

    private void AddEvent(List<BattleEvent> target, string kind, string actorId, string? targetId,
        int amount, string message)
    {
        var battleEvent = new BattleEvent(++_sequence, Round, kind, actorId, targetId, amount, message);
        _events.Add(battleEvent);
        if (!ReferenceEquals(target, _events)) target.Add(battleEvent);
    }

    /// <summary>命名子串流隨機：新增一種擲骰不會改變其他用途的序列。</summary>
    private int NextInt(string stream, int minInclusive, int maxExclusive)
    {
        if (!_randomStreams.TryGetValue(stream, out var state))
        {
            state = unchecked((ulong)(Seed * 397L) ^ StableHash(stream));
            if (state == 0) state = 0x9E3779B97F4A7C15UL;
        }
        state ^= state << 13;
        state ^= state >> 7;
        state ^= state << 17;
        _randomStreams[stream] = state;
        var range = (ulong)(maxExclusive - minInclusive);
        return minInclusive + (int)(state % range);
    }

    private static ulong StableHash(string value)
    {
        var hash = 1469598103934665603UL;
        foreach (var ch in value)
        {
            hash ^= ch;
            hash *= 1099511628211UL;
        }
        return hash;
    }
}
