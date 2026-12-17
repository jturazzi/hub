using Hub.Services;
using Xunit;

namespace Hub.Tests;

public class UrlPolicyTests
{
    [Theory]
    [InlineData("https://intranet.company.lan/", true)]
    [InlineData("http://app.local", true)]
    [InlineData("ftp://files.company.lan", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("file:///C:/Windows", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("pas une url", false)]
    public void IsWebUrl(string? url, bool expected) =>
        Assert.Equal(expected, UrlPolicy.IsWebUrl(url));

    [Theory]
    [InlineData("intranet.company.lan", "https://intranet.company.lan/")]
    [InlineData("  http://app.local/x  ", "http://app.local/x")]
    [InlineData("https://site.com/page?q=1", "https://site.com/page?q=1")]
    public void NormalizeAddressInput_Valid(string input, string expected) =>
        Assert.Equal(expected, UrlPolicy.NormalizeAddressInput(input)?.AbsoluteUri);

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("deux mots")]
    [InlineData("file:///C:/Windows/System32")]
    [InlineData("javascript://alert(1)")]
    public void NormalizeAddressInput_Rejected(string input) =>
        Assert.Null(UrlPolicy.NormalizeAddressInput(input));

    [Fact]
    public void IsAllowed_EmptyList_AllowsEverything() =>
        Assert.True(UrlPolicy.IsAllowed("https://anything.example/", []));

    [Theory]
    [InlineData("https://intranet.company.lan/a", true)]
    [InlineData("https://company.lan/", true)]
    [InlineData("https://mail.company.lan/", true)]
    [InlineData("https://evilcompany.lan/", false)]
    [InlineData("https://company.lan.evil.com/", false)]
    [InlineData("https://google.com/", true)]
    [InlineData("https://www.google.com/", false)]
    [InlineData("about:blank", true)]
    [InlineData("data:text/html,hello", true)]
    [InlineData("file:///C:/", false)]
    public void IsAllowed_WithPatterns(string url, bool expected) =>
        Assert.Equal(expected, UrlPolicy.IsAllowed(url, ["*.company.lan", "google.com"]));
}
