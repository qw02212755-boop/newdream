using WloEngine.Core;
using Xunit;

namespace WloEngine.Tests;

public class DefinitionIdTests
{
    [Fact]
    public void EqualityIgnoresSurroundingWhitespace()
    {
        Assert.Equal(new DefinitionId("demo"), new DefinitionId(" demo "));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void RejectsBlankIdentifiers(string value)
    {
        Assert.Throws<ArgumentException>(() => new DefinitionId(value));
    }
}
