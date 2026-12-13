using RoNCT.Core.Configuration;
using Xunit;

namespace RoNCT.Tests.Configuration;

public sealed class ArgumentTokenizerTests
{
    [Fact]
    public void Tokenize_SplitsPlainArgs()
    {
        var tokens = ArgumentTokenizer.Tokenize("-windowed -nosplash");
        Assert.Equal(new[] { "-windowed", "-nosplash" }, tokens);
    }

    [Fact]
    public void Tokenize_KeepsQuotedValueWithSpacesTogether()
    {
        var tokens = ArgumentTokenizer.Tokenize(
            "-abslog=\"C:\\My Logs\\game.log\" -x");
        Assert.Equal(new[] { "-abslog=C:\\My Logs\\game.log", "-x" }, tokens);
    }

    [Fact]
    public void Tokenize_EmptyOrWhitespace_ReturnsNoTokens()
    {
        Assert.Empty(ArgumentTokenizer.Tokenize(null));
        Assert.Empty(ArgumentTokenizer.Tokenize("   "));
    }

    [Fact]
    public void Tokenize_CollapsesMultipleSpaces()
    {
        var tokens = ArgumentTokenizer.Tokenize("a   b  c");
        Assert.Equal(new[] { "a", "b", "c" }, tokens);
    }
}
