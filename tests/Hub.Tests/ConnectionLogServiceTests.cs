using Hub.Services;
using Xunit;

namespace Hub.Tests;

public class ConnectionLogServiceTests
{
    [Theory]
    [InlineData("jdupont", "jdupont")]
    [InlineData("=cmd|'/c calc'!A1", "'=cmd|'/c calc'!A1")]
    [InlineData("+SUM(1)", "'+SUM(1)")]
    [InlineData("@evil", "'@evil")]
    [InlineData("a;b", "a_b")]
    [InlineData("ligne1\r\nligne2", "ligne1ligne2")]
    [InlineData("\"quoted\"", "_quoted_")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void SanitizeCsvField(string? input, string expected) =>
        Assert.Equal(expected, ConnectionLogService.SanitizeCsvField(input));

    [Fact]
    public void SanitizeCsvField_TruncatesLongValues() =>
        Assert.Equal(128, ConnectionLogService.SanitizeCsvField(new string('x', 500)).Length);
}
