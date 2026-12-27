using System.Text.Json;
using System.Text.RegularExpressions;
using PhoneBox.Agent;
using Xunit;

namespace PhoneBox.Agent.Tests;

public class CopilotUiTests
{
    private static string Resource(string name)
    {
        using var stream = typeof(AgentConfig).Assembly.GetManifestResourceStream(name);
        Assert.NotNull(stream);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [Fact]
    public void SettingsBindsTheThreeCopilotSwitchesAndIndependentWslRule()
    {
        var html = Resource("settings.html");
        Assert.Contains("data-bind=\"copilot.sessions\"", html);
        Assert.Contains("data-bind=\"copilot.watchWsl\"", html);
        Assert.Contains("data-bind=\"copilot.shareSessionTitles\"", html);
        Assert.Contains("if (typeof cfg.copilot.sessions !== 'boolean') cfg.copilot.sessions = false;", html);
        Assert.Contains("if (typeof cfg.copilot.watchWsl !== 'boolean') cfg.copilot.watchWsl = false;", html);
        Assert.Contains("if (typeof cfg.copilot.shareSessionTitles !== 'boolean') cfg.copilot.shareSessionTitles = false;", html);
        Assert.Contains("$('copilotWatchWslOption').hidden = osName !== 'windows'", html);
        Assert.Contains("../panel/locale-zz-copilot.js", html);
        Assert.Contains("locale-zz-copilot.js", Resource("www/index.html"));
    }

    [Fact]
    public void ConfigDefaultsOffAndMalformedSectionOrValuesDoNotBreakLoad()
    {
        var defaults = new AgentConfig().Copilot;
        Assert.False(defaults.Sessions);
        Assert.False(defaults.WatchWsl);
        Assert.False(defaults.ShareSessionTitles);

        var dir = Path.Combine(Path.GetTempPath(), "copilot-config-" + Guid.NewGuid());
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "config.json");
            File.WriteAllText(path, """{"port":8765,"copilot":{"sessions":"yes","watchWsl":1,"shareSessionTitles":null}}""");
            var cfg = new ConfigStore(path).Get();
            Assert.Equal(8765, cfg.Port);
            Assert.False(cfg.Copilot.Sessions);
            Assert.False(cfg.Copilot.WatchWsl);
            Assert.False(cfg.Copilot.ShareSessionTitles);

            File.WriteAllText(path, """{"port":8765,"copilot":null}""");
            cfg = new ConfigStore(path).Get();
            Assert.Equal(8765, cfg.Port);
            Assert.False(cfg.Copilot.Sessions);

            File.WriteAllText(path, """{"port":8765,"copilot":"oops"}""");
            cfg = new ConfigStore(path).Get();
            Assert.Equal(8765, cfg.Port);
            Assert.False(cfg.Copilot.WatchWsl);

            File.WriteAllText(path, """{"port":8765,"copilot":{"watchWsl":true}}""");
            cfg = new ConfigStore(path).Get();
            Assert.False(cfg.Copilot.Sessions);
            Assert.True(cfg.Copilot.WatchWsl);
            Assert.False(cfg.Copilot.ShareSessionTitles);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Theory]
    [InlineData("config.default.json")]
    [InlineData("config.default.linux.json")]
    [InlineData("config.default.macos.json")]
    public void AllDefaultConfigsCarryTheOffCopilotSection(string name) =>
        Assert.Contains("\"copilot\": { \"sessions\": false, \"watchWsl\": false, \"shareSessionTitles\": false }", Resource(name));

    [Fact]
    public void QuotaCardsUseTheBaseProviderForStyleResetAndTranslatedErrors()
    {
        var js = Resource("www/widgets/basic.js");
        Assert.Contains("String(id || '').split('@')[0]", js);
        Assert.Contains("Q_STYLE[baseProviderId(p.id)]", js);
        Assert.Contains("fmtReset(l.resetsAt, baseProviderId(p.id) === 'copilot' && p.source === 'local')", js);
        Assert.Contains("baseProviderId(p.id) === 'copilot' && COPILOT_ERRORS.has(p.error) ? tp(p.error)", js);
        Assert.DoesNotContain("p.id === 'copilot'", js);
    }

    [Fact]
    public void QuotaRingPrefersAnExactProviderThenUsesTheFirstBaseMatch()
    {
        var js = Resource("www/widgets/pc.js");
        Assert.Contains("String(id || '').split('@')[0]", js);
        Assert.Contains("providers.find((x) => x.id === prov) ?? providers.find((x) => baseProviderId(x.id) === prov)", js);
        Assert.Contains("Q_STYLE[baseProviderId(prov)]", js);
        Assert.Contains("fmtReset(l.resetsAt, baseProviderId(p?.id || prov) === 'copilot' && p.source === 'local')", js);
        Assert.Contains("tp(baseProviderId(p?.id || prov) === 'copilot' && p?.error ? p.error", js);
        Assert.DoesNotContain("p.id === 'copilot'", js);
        Assert.DoesNotContain("prov === 'copilot'", js);
    }

    [Fact]
    public void LocaleProvidesCopilotSessionKeysQuotaHintsAndErrors()
    {
        var js = Resource("www/locale-zz-copilot.js");
        var start = js.IndexOf("{\n", js.IndexOf("pbNightMerge", StringComparison.Ordinal), StringComparison.Ordinal);
        var end = js.LastIndexOf("}));", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        using var doc = JsonDocument.Parse(js[start..(end + 1)]);
        var keys = new[] { "s.copilot.title", "s.copilot.hint", "s.copilot.sessions", "s.copilot.watchWsl", "s.copilot.shareSessionTitles" };
        var errors = new[]
        {
            "Run gh auth login to sign in to GitHub.",
            "GitHub did not report usable Copilot quotas.",
            "GitHub refused the Copilot quota request.",
            "Could not reach GitHub for Copilot quotas."
        };
        var errorSet = Regex.Match(Resource("www/widgets/basic.js"), @"const COPILOT_ERRORS = new Set\(\[([^\]]*)\]\);");
        Assert.Equal(errors, Regex.Matches(errorSet.Groups[1].Value, "'([^']+)'").Select(match => match.Groups[1].Value));
        foreach (var language in doc.RootElement.EnumerateObject())
        {
            var strings = language.Value.GetProperty("strings");
            foreach (var key in keys) Assert.False(string.IsNullOrWhiteSpace(strings.GetProperty(key).GetString()), $"{language.Name}:{key}");
            var hint = strings.GetProperty("s.quotas.copilotHint").GetString();
            Assert.False(string.IsNullOrWhiteSpace(hint), $"{language.Name}:s.quotas.copilotHint");
            Assert.Contains("gh auth login", hint);
            Assert.Contains("gh api --hostname", hint);
            Assert.DoesNotContain("api.github.com", hint);
            if (language.Name == "en")
            {
                Assert.Contains("selected hosts", hint);
                Assert.Contains("PhoneBox does not read or send the token", hint);
                Assert.Contains($"data-i18n=\"s.quotas.copilotHint\">{hint}</span>", Resource("settings.html"));
            }
            else
            {
                var panel = language.Value.GetProperty("panel");
                foreach (var error in errors) Assert.False(string.IsNullOrWhiteSpace(panel.GetProperty(error).GetString()), $"{language.Name}:{error}");
            }
        }
    }
}
