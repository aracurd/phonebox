using System.Text.Json;
using System.Text.RegularExpressions;
using PhoneBox.Agent;
using Xunit;

namespace PhoneBox.Agent.Tests;

public class GitHubHostsSettingsTests
{
    private static string Resource(string name)
    {
        using var stream = typeof(AgentConfig).Assembly.GetManifestResourceStream(name);
        Assert.NotNull(stream);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [Fact]
    public void SettingsLoadsHostChoicesAndSavesChanges()
    {
        var html = Resource("settings.html");
        Assert.Contains("id=\"githubHosts\"", html);
        Assert.Contains("id=\"githubHostsFind\"", html);
        Assert.Contains("X-GitHub-Wanted", html);
        Assert.Contains("s.github.findHosts", html);
        Assert.Contains("githubHostsWanted", html);
        Assert.Contains("fetch('/api/github/hosts')", html);
        var load = Regex.Match(html, @"(?s)async function load\(\{[^\n]*\n(.*?)\n\}");
        Assert.Contains("githubHostsWanted = res.headers.get('X-GitHub-Wanted') === '1';", load.Groups[1].Value);
        Assert.Matches(@"if \(githubHostsWanted\)\s+loadGitHubHosts\(", load.Groups[1].Value);
        Assert.Contains("$('githubHostsFind').onclick = () => loadGitHubHosts(true);", html);
        Assert.Contains("querySelectorAll('input:checked')", html);
    }

    [Fact]
    public void FailedDiscoveryReturnsBeforeWiringAnyConfigWrite()
    {
        var html = Resource("settings.html");
        var loader = Regex.Match(html, @"(?s)async function loadGitHubHosts\([^\n]*\) \{(.*?)\n\}");
        Assert.True(loader.Success, "Settings must load and render GitHub discovery results.");
        var script = loader.Groups[1].Value;
        var changeHandler = script.IndexOf("list.onchange = () =>", StringComparison.Ordinal);
        Assert.True(changeHandler >= 0);
        var beforeChangeHandler = script[..changeHandler];
        Assert.Contains("list.replaceChildren();", beforeChangeHandler);
        Assert.Contains("if (response.ok)", beforeChangeHandler);
        Assert.Matches(@"if \([^\n]*data\.error[^\n]*\) \{\s*error\.hidden = false;\s*find\.hidden = false;\s*return;\s*\}", beforeChangeHandler);
        Assert.DoesNotMatch(@"cfg\.github(?:\.hosts)?\s*(?:\?\?)?=", beforeChangeHandler);
    }

    [Fact]
    public void SavingOtherSettingsDoesNotRewriteGitHubSelection()
    {
        var html = Resource("settings.html");
        var save = Regex.Match(html, @"(?s)async function doSave\(\) \{(.*?)\n\}");
        Assert.True(save.Success);
        Assert.DoesNotContain("saveGitHubHosts(", save.Groups[1].Value);
        Assert.Contains("githubHostsDirty", html);
        Assert.Contains("s.github.notSignedIn", html);
    }

    [Fact]
    public void EveryLocaleIncludesTheGitHubSettingsStringsAndMinimumVersion()
    {
        var js = Resource("www/locale-zz-copilot.js");
        var start = js.IndexOf("{\n", js.IndexOf("pbNightMerge", StringComparison.Ordinal), StringComparison.Ordinal);
        var end = js.LastIndexOf("}));", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        using var doc = JsonDocument.Parse(js[start..(end + 1)]);
        var keys = new[] { "title", "lead", "hosts", "account", "oldGh", "discoveryError", "notSignedIn", "findHosts" };
        foreach (var language in doc.RootElement.EnumerateObject())
        {
            var strings = language.Value.GetProperty("strings");
            if (language.Name != "en")
                Assert.False(string.IsNullOrWhiteSpace(language.Value.GetProperty("panel").GetProperty("GitHub request failed.").GetString()));
            foreach (var key in keys)
            {
                Assert.True(strings.TryGetProperty($"s.github.{key}", out var value) && !string.IsNullOrWhiteSpace(value.GetString()),
                    $"Missing GitHub Settings string: {language.Name}:s.github.{key}");
            }
            Assert.Contains("2.81.0", strings.GetProperty("s.github.oldGh").GetString());
        }
    }
}
