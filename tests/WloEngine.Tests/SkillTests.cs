using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using WloEngine.Application;
using WloEngine.Domain;
using WloEngine.Infrastructure;
using Xunit;

namespace WloEngine.Tests;

public class SkillTests : IDbContextFactory<GameDbContext>, IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory().FullName;
    public GameDbContext CreateDbContext() => new(new DbContextOptionsBuilder<GameDbContext>().UseSqlite($"Data Source={dir}/test.db;Pooling=False").Options);
    public void Dispose() => Directory.Delete(dir, true);
    static readonly StatDefinition[] stats = JsonSerializer.Deserialize<StatDefinition[]>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures/stats.json")), JsonSerializerOptions.Web)!;
    static SkillScene Scene(int index = 0, int sp = 30)
    {
        SkillUnit Unit(string id, BattleSide side) => new(new(id, id, side, 1, 100, 50, 0, 0, 0, "地"), sp, 100, SkillTemplate.Attributes.ToDictionary(x => x, x => 2m), []);
        return new(Guid.NewGuid(), 0, 1, 42, new(SkillTemplate.Samples()[index], 1), stats, [Unit("a", BattleSide.Ally), Unit("b", BattleSide.Enemy)]);
    }
    static SkillOrder Cast(params string[] targets) => new(Guid.NewGuid(), "a", targets);
    static SkillScene End(SkillScene s) => s.Resolve(new(Guid.NewGuid(), "a", [], true)).Scene;
    [Fact]
    public void TargetsAndCost()
    {
        var s = Scene();
        Assert.Throws<InvalidDataException>(() => s.Resolve(Cast("a")));
        Assert.Throws<InvalidDataException>(() => s.Resolve(Cast("b", "b")));
        Assert.Throws<InvalidDataException>(() => s.Resolve(Cast("missing")));
        Assert.Throws<InvalidDataException>(() => Scene(0, 2).Resolve(Cast("b")));
        s.Units[1] = s.Units[1] with { Unit = s.Units[1].Unit with { Hp = 0 } };
        Assert.Throws<InvalidDataException>(() => s.Resolve(Cast("b")));
    }
    [Fact]
    public void SeedAndOrder()
    {
        var s = Scene();
        var result = s.Resolve(Cast("b"));
        Assert.Equal(JsonSerializer.Serialize(result), JsonSerializer.Serialize(s.Resolve(Cast("b"))));
        Assert.Equal(30, s.Units[0].Sp);
        Assert.Equal(27, result.Scene.Units[0].Sp);
        Assert.Equal(new[] { "消耗", "傷害", "附加" }, result.Trace.Select(x => x.Kind));
        Assert.Equal(result.Scene.Units[1].Unit.Hp, result.Trace[2].Inputs["TARGET_HP"]);
        Assert.Equal(1, result.Trace[1].Version);
    }
    [Fact]
    public void HealRecoverAndCleanse()
    {
        var s = Scene(1);
        s.Units[0] = s.Units[0] with { States = [new("test", "標記", 0, 2, false)] };
        var a = s.Resolve(Cast("a")).Scene.Units[0];
        Assert.Equal(60, a.Unit.Hp);
        Assert.Equal(29, a.Sp);
        Assert.Empty(a.States);
    }
    [Fact]
    public void RecastRefreshAndExpiry()
    {
        var s = Scene(2).Resolve(Cast("a")).Scene;
        var again = End(s).Resolve(Cast("a")).Scene;
        Assert.Single(again.Units[0].States);
        Assert.Equal(7, End(again).Units[0].Values(stats)["STR"]);
        Assert.Equal(2, End(End(again)).Units[0].Values(stats)["STR"]);
    }
    [Theory]
    [InlineData("BAD")]
    [InlineData("1/0")]
    [InlineData("2^9999")]
    public void LateFailureDoesNotSpend(string text)
    {
        var s = Scene(1);
        var t = s.Skill.Template;
        var bad = t.Effects[1] with { Formula = t.Effects[1].Formula! with { Expression = text } };
        s = s with { Skill = new(t with { Effects = [t.Effects[0], bad] }, 1) };
        Assert.Throws<InvalidDataException>(() => s.Resolve(Cast("a")));
        Assert.Equal(30, s.Units[0].Sp);
        Assert.Equal(50, s.Units[0].Unit.Hp);
    }
    [Fact]
    public void MissingOrUnknown()
    {
        var t = Scene().Skill.Template;
        Assert.Throws<InvalidDataException>(() => (t with { Effects = [new("傷害")] }).Validate());
        Assert.Throws<InvalidDataException>(() => (t with { Effects = [new("未知")] }).Validate());
    }
    [Fact]
    public void RestartRetryAndRollback()
    {
        var db = new ResearchStore(dir);
        var s = Scene();
        db.StartScene(s);
        var p = db.PreviewSkill(s.Id, 0, Cast("b"));
        var stale = db.PreviewSkill(s.Id, 0, Cast("b"));
        using var con = new SqliteConnection($"Data Source={dir}/growth-research.db;Pooling=False");
        con.Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "CREATE TRIGGER fail AFTER INSERT ON skill_trials BEGIN SELECT RAISE(ABORT,'test'); END;";
        cmd.ExecuteNonQuery();
        Assert.Throws<SqliteException>(() => db.ConfirmSkill(p));
        Assert.Equal(30, db.Scene(s.Id).Result.Scene.Units[0].Sp);
        cmd.CommandText = "DROP TRIGGER fail";
        cmd.ExecuteNonQuery();
        db.ConfirmSkill(p);
        var restart = new ResearchStore(dir);
        restart.ConfirmSkill(p);
        Assert.Throws<InvalidDataException>(() => restart.ConfirmSkill(stale));
        Assert.Equal(27, restart.Scene(s.Id).Result.Scene.Units[0].Sp);
        Assert.Single(restart.Scene(s.Id).Result.Scene.Units[1].States);
    }
    static CharacterInstance Actor() => new GrowthPlan("pet.test05", "測試", "地", null, 0, 50, 100,
        [.. Enumerable.Repeat(10L, 100)], "Manual", 1, [.. SkillTemplate.Attributes], [2, 2, 2, 2, 2], [1000, 1000, 1000, 1000, 1000], [0, 0, 0, 0, 0], "HumanPet").Spawn(42);
    [Fact]
    public void DistinctEquipmentSources()
    {
        var a = Actor();
        var r = Scene().Skill;
        foreach (var slot in new[] { "頭", "手" })
        {
            a.ChangeBag(new(Guid.NewGuid(), BagAction.取得, Template: ItemTemplate.Custom(slot, slot, slot) with { GrantedSkill = r }));
            a.ChangeBag(new(Guid.NewGuid(), BagAction.穿戴));
        }
        Assert.Equal(2, a.AvailableSkills().Count());
        a.ChangeBag(new(Guid.NewGuid(), BagAction.卸下));
        Assert.Single(a.AvailableSkills());
        Assert.True(a.Learn(r));
        Assert.False(a.Learn(r));
        a.ChangeBag(new(Guid.NewGuid(), BagAction.卸下));
        Assert.Equal(r, a.AvailableSkills().Single());
    }
    [Fact]
    public void RebirthRetry()
    {
        var a = Actor();
        var db = new ResearchStore(dir);
        db.StartTrial(a, CompanionRules.Cloud() with { RewardSkill = Scene().Skill }, 2, false);
        int rev = 0;
        foreach (var action in new[] { TrialAction.完成任務, TrialAction.劇情死亡, TrialAction.劇情復活, TrialAction.轉生 })
        {
            var p = db.CheckTrial(a.Id, rev++, action);
            db.ConfirmTrial(p);
            Assert.Throws<InvalidDataException>(() => db.ConfirmTrial(p));
        }
        Assert.Single(new ResearchStore(dir).Steps(a.Id)[0].After.Pet.Learned);
    }
    [Fact]
    public async Task PinnedHistory()
    {
        using var db = CreateDbContext();
        db.Database.Migrate();
        var c = new ContentCatalog(new SqliteContentStore(this));
        var t = Scene().Skill.Template;
        await c.SaveSkillAsync(t, null);
        var a = Actor();
        a.Learn(new(t, 1));
        var actors = new CharacterStore(this);
        await actors.SaveAsync(a, 0);
        SkillTemplate Changed(int version) => t with { Effects = [t.Effects[0] with { Formula = t.Effects[0].Formula! with { Expression = "1", Version = version } }] };
        await Assert.ThrowsAsync<InvalidDataException>(() => c.SaveSkillAsync(Changed(1), 1));
        await c.SaveSkillAsync(Changed(2), 1);
        var saved = (await c.SkillsAsync()).Single();
        Assert.Equal(2, saved.Version);
        var original = (await actors.LoadAsync(a.Id)).Instance.Learned.Single().Template;
        Assert.Equal(1, original.Version);
        Assert.Equal(original.Effects[0].Formula!.Expression, saved.History.Single().Effects[0].Formula!.Expression);
    }

    [Fact]
    public void RankAndClassEligibility()
    {
        var a = Actor();
        var t = Scene().Skill.Template;
        Assert.Throws<InvalidDataException>(() => a.Learn(new(t with { ClassId = "mage" }, 1)));
        Assert.Throws<InvalidDataException>(() => a.Learn(new(t with { MinimumLevel = 101 }, 1)));
        Assert.Throws<InvalidDataException>(() => a.Learn(new(t, 6)));
        Assert.Empty(a.Learned);
    }

    [Fact]
    public void FormulaRoundingAndBounds()
    {
        var s = Scene();
        var t = s.Skill.Template;
        var hit = t.Effects[0];
        var formula = hit.Formula! with { Expression = "9.8", MaxValue = 10 };
        SkillScene With(FormulaDefinition f) => s with { Skill = new(t with { Effects = [hit with { Formula = f }] }, 1) };
        Assert.Equal(9, With(formula).Resolve(Cast("b")).Trace[1].Amount);
        Assert.Equal(10, With(formula with { Expression = "900" }).Resolve(Cast("b")).Trace[1].Amount);
        Assert.Throws<InvalidDataException>(() => With(formula with { MaxValue = -1 }).Resolve(Cast("b")));
        Assert.Throws<InvalidDataException>(() => With(formula with { RoundingMode = "None" }).Resolve(Cast("b")));
    }

    [Fact]
    public async Task ConcurrentRequestOnlyDebitsOnce()
    {
        var s = Scene();
        var db = new ResearchStore(dir);
        db.StartScene(s);
        var p = db.PreviewSkill(s.Id, 0, Cast("b"));
        await Task.WhenAll(Task.Run(() => db.ConfirmSkill(p)), Task.Run(() => db.ConfirmSkill(p)));
        Assert.Equal(1, db.Scene(s.Id).Result.Scene.Revision);
        Assert.Equal(27, db.Scene(s.Id).Result.Scene.Units[0].Sp);
    }

    [Fact]
    public async Task ArchivedSourceCannotBeReassigned()
    {
        using var db = CreateDbContext();
        db.Database.Migrate();
        var catalog = new ContentCatalog(new SqliteContentStore(this));
        var origin = new ItemOrigin("Synthetic", new string('a', 64), "7");
        var first = Scene().Skill.Template;
        await catalog.SaveSkillAsync(first with { Origin = origin }, null);
        await catalog.SaveSkillAsync(first, 1);
        var other = Scene(1).Skill.Template;
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            catalog.SaveSkillAsync(other with { Origin = origin }, null));
        await catalog.SaveSkillAsync(other with { Origin = origin with { OriginalId = null } }, null);
        Assert.Equal(2, (await catalog.SkillsAsync()).Length);
    }
}
