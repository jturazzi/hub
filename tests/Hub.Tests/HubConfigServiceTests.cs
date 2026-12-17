using Hub.Services;
using Xunit;

namespace Hub.Tests;

public class HubConfigServiceTests
{
    [Fact]
    public void Parse_ValidConfig()
    {
        const string json = """
        {
          // commentaire autorisé
          "AppTitle": "ACME",
          "Domain": "acme.lan",
          "IdleTimeoutMinutes": 15,
          "Apps": [
            { "Name": "Intranet", "Url": "https://intranet.acme.lan/", "OpenOnStartup": true },
          ]
        }
        """;

        var cfg = HubConfigService.Parse(json, out var errors, out var warnings);

        Assert.Empty(errors);
        Assert.Empty(warnings);
        Assert.Equal("ACME", cfg.AppTitle);
        Assert.Equal("acme.lan", cfg.Domain);
        Assert.Equal(15, cfg.IdleTimeoutMinutes);
        Assert.Single(cfg.Apps);
        Assert.True(cfg.Apps[0].OpenOnStartup);
        Assert.Equal(5, cfg.MaxLoginAttempts);        // valeur par défaut
        Assert.False(cfg.EnableDevTools);             // désactivé par défaut
    }

    [Fact]
    public void Parse_InvalidJson_ReportsError()
    {
        HubConfigService.Parse("{ \"Domain\": ", out var errors, out _);
        Assert.NotEmpty(errors);
    }

    [Fact]
    public void Parse_MissingDomain_ReportsError()
    {
        HubConfigService.Parse("""{ "AppTitle": "X" }""", out var errors, out _);
        Assert.Contains(errors, e => e.Contains("Domain"));
    }

    [Fact]
    public void Parse_InvalidApps_AreSkippedWithWarning()
    {
        const string json = """
        { "Domain": "a.lan", "Apps": [
            { "Name": "OK", "Url": "https://ok.a.lan" },
            { "Name": "Mauvaise", "Url": "javascript:alert(1)" },
            { "Name": "", "Url": "https://noname.a.lan" }
        ] }
        """;

        var cfg = HubConfigService.Parse(json, out var errors, out var warnings);

        Assert.Empty(errors);
        Assert.Equal(2, warnings.Count);
        Assert.Single(cfg.Apps);
        Assert.Equal("OK", cfg.Apps[0].Name);
    }

    [Fact]
    public void Parse_AllowedHosts_IncludeFavoriteHosts()
    {
        const string json = """
        { "Domain": "a.lan", "AllowedHosts": ["*.a.lan"],
          "Apps": [ { "Name": "Ext", "Url": "https://saas.example.com/app" } ] }
        """;

        var cfg = HubConfigService.Parse(json, out _, out _);

        Assert.Contains("*.a.lan", cfg.AllowedHosts);
        Assert.Contains("saas.example.com", cfg.AllowedHosts);
    }

    [Fact]
    public void Parse_ClampsNegativeValues()
    {
        var cfg = HubConfigService.Parse(
            """{ "Domain": "a.lan", "IdleTimeoutMinutes": -3, "MaxLoginAttempts": -1, "LockoutSeconds": 0 }""",
            out _, out _);

        Assert.Equal(0, cfg.IdleTimeoutMinutes);
        Assert.Equal(0, cfg.MaxLoginAttempts);
        Assert.Equal(1, cfg.LockoutSeconds);
    }
}
