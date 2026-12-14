namespace WloEngine.Core;

public sealed record DefinitionId
{
    public string Value { get; }

    public DefinitionId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value.Trim();
    }
}
