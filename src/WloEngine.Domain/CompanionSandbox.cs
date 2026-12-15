using System.Text.Json;

namespace WloEngine.Domain;

public record RuleEvidence(string? Value, string Source, string Status);
public record CompanionRules(string TemplateId, string Version, Dictionary<string, RuleEvidence> Fields, SkillRank? RewardSkill = null)
{
    public static CompanionRules Cloud() => new("pet.test05", "Custom-1",
        new Dictionary<string, string>
        {
            ["資格"] = "允許",
            ["死亡任務"] = "測試任務",
            ["復活星數"] = "2",
            ["最低等級"] = "100",
            ["卸裝"] = "全部",
            ["降級"] = "99",
            ["額外點數"] = "4",
            ["配點"] = "STR",
            ["形態"] = "雲棠乙",
            ["技能"] = "測試技能",
            ["專武"] = "測試杖",
            ["次數"] = "1"
        }.ToDictionary(x => x.Key, x => new RuleEvidence(x.Value, "雲棠沙盒", "Custom")));

    public string Read(string key)
    {
        if (!Fields.TryGetValue(key, out var field) || field.Status != "Custom" ||
            string.IsNullOrWhiteSpace(field.Source) || string.IsNullOrWhiteSpace(field.Value)
            || field.Value is "Unknown" or "Conflict")
            throw new InvalidDataException($"{key} 缺少可用的自訂證據或有衝突。");
        return field.Value;
    }

    public int Number(string key, int min = 0) =>
        int.TryParse(Read(key), out var n) && n >= min ? n : throw new InvalidDataException($"{key} 數值不合法。");
}

public record SandboxItems(int Stars, string[] Equipment, string[] Skills, string[] Weapons, InventorySnapshot? Bag = null);
public interface ICompanionInventory
{
    SandboxItems Spend(SandboxItems items, int amount);
    SandboxItems Reward(SandboxItems items, string scope, string skill, string weapon);
}

internal sealed class TrialInventory(CharacterInstance pet, Guid request) : ICompanionInventory
{
    public SandboxItems Spend(SandboxItems items, int amount) => items.Stars >= amount
        ? items with { Stars = items.Stars - amount } : throw new InvalidDataException("星星不足。");

    public SandboxItems Reward(SandboxItems items, string scope, string skill, string weapon)
    {
        if (scope switch
        {
            "全部" => items.Equipment.Length > 0,
            "防具" => items.Equipment.Contains("防具"),
            "免卸" => false,
            _ => throw new InvalidDataException("卸裝範圍未知。")
        })
            throw new InvalidDataException("請先卸裝。");
        pet.ChangeBag(new(request, BagAction.取得, Template: ItemTemplate.Custom("reward." + request, weapon, "武器") with { Owner = "人寵", Actor = pet.Plan.TemplateId }, Source: "轉生"));
        return items with { Skills = [.. items.Skills.Append(skill).Distinct()], Weapons = [.. items.Weapons, weapon] };
    }
}

public enum TrialAction { 戰鬥死亡, 戰鬥救起, 完成任務, 劇情死亡, 劇情復活, 卸裝, 轉生 }
public enum StoryStage { 存活, 死亡, 復活 }

public record CompanionTrial(CharacterInstance Pet, CompanionRules Rules, SandboxItems Items,
    bool BattleDead = false, string? Quest = null, StoryStage Story = StoryStage.存活,
    string Form = "初始", int Count = 0, int Extra = 0)
{
    private CharacterInstance CopyPet() { var pet = JsonSerializer.Deserialize<CharacterInstance>(JsonSerializer.Serialize(Pet))!; if (Items.Bag != null) pet.BindBag(Inventory.FromSnapshot(Items.Bag)); return pet; }

    public CompanionTrial LinkBag()
    {
        if (Items.Bag != null) return this;
        var pet = CopyPet();
        // 舊版只有名稱。按快照身分產生可重現的自訂物件，不推測原版能力。
        int sequence = 0;
        Guid Key() => new(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes($"{pet.Id:N}/{++sequence}")).AsSpan(0, 16));
        foreach (var (name, wear) in Items.Equipment.Select(x => (x, true)).Concat(Items.Weapons.Select(x => (x, false))))
        {
            var id = Key();
            int slot = Enumerable.Range(0, pet.Bag.Capacity).FirstOrDefault(i => pet.Bag.Rows.All(h => h.Position != i));
            pet.ChangeBag(new(id, BagAction.取得, Template: ItemTemplate.Custom("trial." + id, name, wear ? name : "武器"), Source: "沙盒"));
            if (wear) pet.ChangeBag(new(Key(), BagAction.穿戴, slot));
        }
        return WithBag(pet);
    }

    private CompanionTrial WithBag(CharacterInstance pet) => this with
    {
        Pet = pet,
        Items = Items with
        {
            Bag = pet.Bag.Snapshot(),
            Equipment = pet.Bag.Worn().Select(x => x.Item.Template.Slot!).ToArray()
        }
    };

    public CompanionTrial MoveItem(BagCommand command)
    {
        if (Items.Bag == null) return LinkBag().MoveItem(command);
        var pet = CopyPet();
        pet.ChangeBag(command, Form);
        return WithBag(pet);
    }

    public CompanionTrial Apply(TrialAction action, Guid? token = null)
    {
        var request = token ?? Guid.NewGuid();
        if (Items.Bag == null) return LinkBag().Apply(action, request);
        if (Pet is not PetInstance || Rules.TemplateId != Pet.Plan.TemplateId ||
            string.IsNullOrWhiteSpace(Rules.Version) || Items.Stars < 0)
            throw new InvalidDataException("人寵、規則版本或資源不符。");
        if (action == TrialAction.卸裝 && Items.Equipment.Length > 0)
            return MoveItem(new(request, BagAction.全部卸下));
        if (BattleDead)
            return action == TrialAction.戰鬥救起 ? this with { BattleDead = false }
                : throw new InvalidDataException("戰鬥死亡須先救起。");
        if (action == TrialAction.戰鬥死亡 && Story != StoryStage.死亡)
            return this with { BattleDead = true };
        if (Rules.Read("資格") != "允許") throw new InvalidDataException("不具資格。");
        var quest = Rules.Read("死亡任務");
        if (action == TrialAction.完成任務 && Quest == null)
        {
            if (Count > 0 && Count >= Rules.Number("次數", 1)) throw new InvalidDataException("已達轉生次數。");
            return this with { Quest = quest };
        }
        if (Quest != quest) throw new InvalidDataException("未完成死亡任務。");
        var copy = CopyPet();
        ICompanionInventory inventory = new TrialInventory(copy, request);
        if (action == TrialAction.劇情死亡 && Story == StoryStage.存活)
            return this with { Story = StoryStage.死亡 };
        if (action == TrialAction.劇情復活 && Story == StoryStage.死亡)
            return this with { Story = StoryStage.復活, Items = inventory.Spend(Items, Rules.Number("復活星數")) };
        if (action != TrialAction.轉生 || Story != StoryStage.復活)
            throw new InvalidDataException("目前劇情階段不允許此操作。");
        if (Count >= Rules.Number("次數", 1)) throw new InvalidDataException("已達轉生次數。");
        if (Pet.Level < Rules.Number("最低等級", 1)) throw new InvalidDataException("等級不足。");
        // 僅明確啟用材料測例時，從轉生副本扣除一份指定道具。
        if (Rules.Fields.ContainsKey("轉生材料"))
            copy.Bag.Remove(Rules.Read("轉生材料"), 1);
        var rewards = inventory.Reward(Items, Rules.Read("卸裝"), Rules.Read("技能"), Rules.Read("專武"));
        var extra = Rules.Number("額外點數");

        copy.SandboxRebirth(Rules.Number("降級"), extra, Rules.Read("配點"));
        if (Rules.RewardSkill is { } reward) copy.Learn(reward);
        return this with
        {
            Pet = copy,
            Count = Count + 1,
            Extra = checked(Extra + extra),
            Form = Rules.Read("形態"),
            Items = rewards with { Bag = copy.Bag.Snapshot() },
            Quest = null,
            Story = StoryStage.存活
        };
    }
}
