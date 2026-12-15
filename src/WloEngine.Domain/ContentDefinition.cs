using System.Text.Json.Serialization;

namespace WloEngine.Domain;

public sealed record ExternalId(string Version, string Id);

[JsonDerivedType(typeof(SkillTemplate), "skill")]
[JsonDerivedType(typeof(ItemTemplate), "item")]
[JsonDerivedType(typeof(CharacterTemplate), "character")]
[JsonDerivedType(typeof(PetTemplate), "pet")]
[JsonDerivedType(typeof(GrowthProfile), "growth")]
[JsonDerivedType(typeof(LevelCurve), "curve")]
[JsonDerivedType(typeof(FormulaDefinition), "formula")]
[JsonDerivedType(typeof(StatDefinition), "stat")]
public record ContentDefinition
{
    public required string Kind { get; init; }
    public required string Id { get; init; }
    public required string Code { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required int Version { get; init; }
    public required bool Enabled { get; init; }
    public string[] References { get; init; } = [];
    public ExternalId[] ExternalIds { get; init; } = [];

    public virtual void Validate()
    {
        if (!Valid(Id) || !Valid(Kind) || !Valid(Code) || !Valid(Name)
            || string.IsNullOrWhiteSpace(Description) || Version < 1)
            throw new InvalidDataException($"定義 {Id} 的必要欄位無效，版本須為正整數。");

        if (References is null || References.Any(id => !Valid(id))
            || ExternalIds is null || ExternalIds.Any(x => x is null || !Valid(x.Version) || !Valid(x.Id)))
            throw new InvalidDataException($"定義 {Id} 的引用或外部對照格式錯誤。");
    }

    protected static void ValidateOrigin(ItemOrigin? origin)
    {
        if (origin is { } o && (!Valid(o.Version) || o.Sha256 is not { Length: 64 } || !o.Sha256.All(Uri.IsHexDigit)
            || o.OriginalId != null && !Valid(o.OriginalId)))
            throw new InvalidDataException("來源版本、雜湊或原始 ID 錯誤。");
    }

    protected static bool Valid(string value) =>
        !string.IsNullOrWhiteSpace(value) && value == value.Trim() && !value.Any(char.IsControl);
}
