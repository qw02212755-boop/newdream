using System.Collections.Immutable;

namespace WloEngine.Domain;

public record TimedEffect(string Source, string Key, int Amount, int Remaining, bool Bonus);
public record SkillUnit(BattleUnitSnapshot Unit, int Sp, int MaxSp, Dictionary<string, decimal> Base,
    ImmutableArray<TimedEffect> States, InventorySnapshot? Equipment = null)
{
    public Dictionary<string, decimal> Values(StatDefinition[] definitions)
    {
        _ = new BattleUnit(Unit);
        if (!Enum.IsDefined(Unit.Side) || Sp < 0 || Sp > MaxSp || States.IsDefault || States.Any(x => x.Remaining is < 1 or > 100 || string.IsNullOrWhiteSpace(x.Source) || string.IsNullOrWhiteSpace(x.Key) || x.Bonus && !SkillTemplate.Attributes.Contains(x.Key)) || States.Select(x => x.Source).Distinct().Count() != States.Length)
            throw new InvalidDataException("資源或初始狀態錯誤。");
        var stats = new StatContainer(definitions);
        foreach (var code in SkillTemplate.Attributes)
            stats.SetBase(code, Base.TryGetValue(code, out var value) ? value : throw new InvalidDataException("缺少能力 " + code));
        if (Equipment != null) Inventory.FromSnapshot(Equipment).Attach(stats);
        foreach (var state in States.Where(x => x.Bonus))
            stats.AddBonus(state.Key, state.Source, BonusLayer.Status, state.Amount);
        return SkillTemplate.Attributes.ToDictionary(x => x, x => stats.Evaluate(x) ?? throw new InvalidDataException("未知能力 " + x));
    }
}

public record SkillOrder(Guid Request, string Caster, string[] Targets, bool EndTurn = false);
public record EffectTrace(string Target, string Kind, string? Formula, int? Version,
    Dictionary<string, decimal> Inputs, int? Amount, SkillUnit Before, SkillUnit After);
public record SkillResult(SkillScene Scene, EffectTrace[] Trace);
public record SkillScene(Guid Id, int Revision, int Round, int Seed, SkillRank Skill, StatDefinition[] Stats, SkillUnit[] Units)
{
    public SkillResult Resolve(SkillOrder order)
    {
        if (order.Request == Guid.Empty || order.Caster != Units[0].Unit.Id) throw new InvalidDataException("缺少請求碼。");
        var next = this with { Revision = checked(Revision + 1) };
        if (order.EndTurn)
        {
            return new(next with
            {
                Round = checked(Round + 1),
                Units = Units.Select(u => u with
                {
                    States = [.. u.States.Where(s => s.Remaining > 1).Select(s => s with { Remaining = s.Remaining - 1 })]
                }).ToArray()
            }, []);
        }
        Skill.Validate();
        var t = Skill.Template;
        var all = Units.ToDictionary(x => x.Unit.Id);
        if (!all.TryGetValue(order.Caster, out var caster) || caster != Units[0] || caster.Unit.Hp <= 0 ||
            caster.Unit.Level < t.MinimumLevel || caster.Sp < t.Cost)
            throw new InvalidDataException("施放者、等級、存活或魔力不足。");
        if (order.Targets.Length == 0 || order.Targets.Length > t.Limit || order.Targets.Distinct().Count() != order.Targets.Length)
            throw new InvalidDataException("目標數量錯誤或重複。");
        foreach (var key in order.Targets)
        {
            if (!all.TryGetValue(key, out var x) || !t.AllowSelf && key == order.Caster ||
                t.Camp != "任意" && (t.Camp == "友方") != (x.Unit.Side == caster.Unit.Side) ||
                t.Life != "任意" && (t.Life == "存活") != (x.Unit.Hp > 0))
                throw new InvalidDataException("不合法的目標。");
        }
        var log = new List<EffectTrace>();
        all[order.Caster] = caster with { Sp = caster.Sp - t.Cost };
        log.Add(new(order.Caster, "消耗", null, null, new(), t.Cost, caster, all[order.Caster]));
        var random = new Random(unchecked(Seed + Revision));
        foreach (var key in order.Targets)
            foreach (var e in t.Effects)
            {
                var target = all[key];
                var user = all[order.Caster];
                var vars = user.Values(Stats);
                foreach (var v in target.Values(Stats)) vars.Add("TARGET_" + v.Key, v.Value);
                vars["LV"] = user.Unit.Level;
                vars["RANK"] = Skill.Level;
                vars["HP"] = user.Unit.Hp;
                vars["SP"] = user.Sp;
                vars["TARGET_HP"] = target.Unit.Hp;
                vars["TARGET_SP"] = target.Sp;
                vars["ROLL"] = random.Next(1000000) / 1000000m;
                int? value = null;
                if (e.Formula is { } formula)
                {
                    var raw = MathExpression.Parse(formula.Expression).Evaluate(v => vars[v]);
                    value = checked((int)(formula.Finish(raw) ?? throw new InvalidDataException("無法計算公式。")));
                }
                var source = $"skill/{order.Caster}/{t.Id}/{e.Kind}/{e.Key}";
                var unit = target.Unit;
                all[key] = e.Kind switch
                {
                    "傷害" => target with { Unit = unit with { Hp = Math.Max(0, unit.Hp - value!.Value) } },
                    "治療" => target with { Unit = unit with { Hp = (int)Math.Min(unit.MaxHp, (long)unit.Hp + value!.Value) } },
                    "恢復" => target with { Sp = (int)Math.Min(target.MaxSp, (long)target.Sp + value!.Value) },
                    "加成" or "附加" => target with
                    {
                        States = [..target.States.Where(x=>x.Source!=source),
                    new(source,e.Key!,value??0,e.Turns,e.Kind=="加成")]
                    },
                    "移除" => target with { States = [.. target.States.Where(x => x.Bonus || x.Key != e.Key)] },
                    _ => throw new InvalidDataException("不支援的效果。")
                };
                log.Add(new(key, e.Kind, e.Formula?.Id, e.Formula?.Version, vars, value, target, all[key]));
            }
        return new(next with { Units = Units.Select(x => all[x.Unit.Id]).ToArray() }, log.ToArray());
    }
}
