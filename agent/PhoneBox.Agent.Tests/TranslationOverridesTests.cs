using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

/// <summary>Settings › System › Translations: a correction is text only. It keeps exactly the placeholders of its
/// English text, opens no markup, and a text whose English holds a tag cannot be corrected; a broken one is refused on
/// save and left out when config.json is read, and there are at most <see cref="TranslationOverrides.MaxCount"/>. The
/// phones get the text of each one, and nothing else.</summary>
public sealed class TranslationOverridesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("phonebox-tr-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Theory]
    [InlineData("Save", "Enregistrer")]
    [InlineData("{n} more waiting", "{n} autres en attente")]
    [InlineData("Back to {target}", "Retour à {target}")]
    [InlineData("from {a} to {b}", "de {b} à {a}")] // the order may change
    [InlineData("a < b", "a < b")]
    [InlineData("Say \"hi\"", "Dites « salut » & \"bonjour\"")] // quotes and ampersands are text
    public void AValidCorrectionIsAccepted(string english, string text) => Assert.Null(TranslationOverrides.Problem(english, text));

    [Theory]
    [InlineData("Turn on <b>Calendar</b> first", "Activez d’abord <b>Calendrier</b>", "HTML")] // drawn as HTML: pull requests only
    [InlineData("Push to /api/push/<key>", "Envoyez vers /api/push/<key>", "HTML")]
    [InlineData("Save", "Enregistrer<script>alert(1)</script>", "Text only")]
    [InlineData("Save", "<img src=x onerror=alert(1)>", "Text only")]
    [InlineData("Save", "Enregistrer <img src=x onerror=alert(1) ", "Text only")] // no ">": still markup next to a tag
    [InlineData("Save", "Enregistrer <!-- x", "Text only")]
    [InlineData("Save", "Enregistrer <", "Text only")]
    [InlineData("{n} more waiting", "autres en attente", "Keep {n}")]
    [InlineData("{n} more waiting", "{count} autres en attente", "Keep {n}")]
    [InlineData("Save", "Enregistrer {n}", "Remove {n}")]
    [InlineData("Save", "Enregistrer {n", "not closed")]
    [InlineData("Save", "", "Empty")]
    public void ABrokenCorrectionIsRefused(string english, string text, string why) =>
        Assert.Contains(why, TranslationOverrides.Problem(english, text));

    [Fact]
    public void ACorrectionIsAtMost1500Characters()
    {
        Assert.Null(TranslationOverrides.Problem("Hint", new string('a', 1500)));
        Assert.Contains("1500", TranslationOverrides.Problem("Hint", new string('a', 1501)));
    }

    [Fact]
    public void ACatalogEntryIsCheckedAgainstItsKeyNotTheStoredEnglish()
    {
        // a hand-edited source cannot let markup in: a "tc:"/"tp:" key is the English text itself
        var forged = new TranslationOverride { Text = "<b>x</b>", Source = "<b>Clock</b>" };
        Assert.NotNull(TranslationOverrides.Problem("fr", "tc:Clock", forged));
        Assert.Null(TranslationOverrides.Problem("fr", "tp:Clock", new TranslationOverride { Text = "Horloge", Source = "" }));
        // nor make a placeholder of its own
        Assert.Contains("Remove {n}", TranslationOverrides.Problem("fr", "tc:Clock", new TranslationOverride { Text = "Horloge {n}", Source = "Clock {n}" }));
    }

    [Theory]
    [InlineData("en", "s.save")] // English is the reference: it has no corrections
    [InlineData("français", "s.save")]
    [InlineData("xx", "s.save")]
    [InlineData("fr", "")]
    [InlineData("fr", "s.save<script>")]
    [InlineData("fr", "tc:")]
    public void UnknownLanguagesAndKeysAreRefused(string language, string key) =>
        Assert.NotNull(TranslationOverrides.Problem(language, key, new TranslationOverride { Text = "x", Source = "Save" }));

    [Fact]
    public void ReadingConfigJsonLeavesOutTheBrokenCorrectionsOnly()
    {
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, """
            {"translations":{
              "fr":{
                "s.save":{"text":"Enregistrer","source":"Save","shipped":"Sauvegarder"},
                "s.cal.hint":{"text":"Activez <b>Calendrier</b>","source":"Turn on <b>Calendar</b>"},
                "panel.moreWaiting":{"text":"autres","source":"{n} more waiting"},
                "tc:Clock":{"text":"Horloge"}
              },
              "en":{"s.save":{"text":"Store","source":"Save"}},
              "de":{"s.save":{"text":"","source":"Save"}}
            }}
            """);
        var cfg = new ConfigStore(path).Get();
        var fr = Assert.Single(cfg.Translations).Value;
        Assert.Equal(["s.save", "tc:Clock"], fr.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("Sauvegarder", fr["s.save"].Shipped);
        Assert.Equal("", fr["tc:Clock"].Source);
        Assert.Equal(4, cfg.TranslationsDropped);
    }

    [Fact]
    public void ReadingConfigJsonKeepsAtMostMaxCountCorrections()
    {
        var all = new Dictionary<string, Dictionary<string, TranslationOverride>>
        {
            ["fr"] = Enumerable.Range(0, 700).ToDictionary(i => $"tc:Text {i}", i => new TranslationOverride { Text = $"Texte {i}" }),
            ["de"] = Enumerable.Range(0, 400).ToDictionary(i => $"tc:Text {i}", i => new TranslationOverride { Text = $"Text {i} de" }),
        };
        var kept = TranslationOverrides.Normalized(all, out var dropped);
        Assert.Equal(TranslationOverrides.MaxCount, kept.Values.Sum(m => m.Count));
        Assert.Equal(100, dropped);
        Assert.Contains("at most 1000", TranslationOverrides.Invalid(all));
        all["de"] = all["de"].Take(300).ToDictionary();
        Assert.Null(TranslationOverrides.Invalid(all));
    }

    [Fact]
    public void ASaveWithABrokenCorrectionIsRefusedAndAGoodOneIsKept()
    {
        var bad = new Dictionary<string, Dictionary<string, TranslationOverride>>
        {
            ["fr"] = new() { ["s.save"] = new() { Text = "Enregistrer <script>x</script>", Source = "Save" } },
        };
        Assert.Contains("Text only", TranslationOverrides.Invalid(bad));

        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, "{}");
        var store = new ConfigStore(path);
        var good = """{"translations":{"fr":{"panel.moreWaiting":{"text":"{n} autres en attente","source":"{n} more waiting","shipped":null}}}}""";
        Assert.Null(TranslationOverrides.Invalid(JsonSerializer.Deserialize<AgentConfig>(good, ConfigStore.ReadOpts)!.Translations));
        Assert.Null(store.Save(good, null, out _));
        var saved = JsonDocument.Parse(File.ReadAllText(path)).RootElement.GetProperty("translations").GetProperty("fr").GetProperty("panel.moreWaiting");
        Assert.Equal("{n} autres en attente", saved.GetProperty("text").GetString());
        Assert.Equal("{n} more waiting", saved.GetProperty("source").GetString());
    }

    [Fact]
    public void ThePhonesGetTheTextOfEachCorrectionAndNothingElse()
    {
        // the English text and the shipped translation it was made against are for the settings page only
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, """{"translations":{"fr":{"s.save":{"text":"Enregistrer","source":"Save","shipped":"Sauvegarder"},"tp:Clock":{"text":"Fréquence","source":""}},"pt-BR":{"s.save":{"text":"Gravar","source":"Save"}}}}""");
        // as /api/config writes it (Program.cs): property names in camel case, keys as they are
        var phone = JsonSerializer.SerializeToElement(new ConfigStore(path).Get().ToPublic(),
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        var translations = phone.GetProperty("translations");
        Assert.Equal("Enregistrer", translations.GetProperty("fr").GetProperty("s.save").GetString());
        Assert.Equal("Fréquence", translations.GetProperty("fr").GetProperty("tp:Clock").GetString());
        Assert.Equal("Gravar", translations.GetProperty("pt-BR").GetProperty("s.save").GetString());
        Assert.DoesNotContain("Sauvegarder", translations.GetRawText());
    }

    [Fact]
    public void ACorrectionThatBreaksTheRulesNeverReachesThePhones()
    {
        // a config built in code is not read through Normalize: ForPhone checks each correction again
        var all = new Dictionary<string, Dictionary<string, TranslationOverride>>
        {
            ["fr"] = new()
            {
                ["s.save"] = new() { Text = "<img src=x onerror=alert(1)>", Source = "Save" },
                ["s.cancel"] = new() { Text = "Annuler", Source = "Cancel" },
            },
            ["xx"] = new() { ["s.save"] = new() { Text = "Save", Source = "Save" } },
        };
        var phone = TranslationOverrides.ForPhone(all);
        Assert.Equal(new[] { "fr" }, phone.Keys);
        Assert.Equal(new Dictionary<string, string> { ["s.cancel"] = "Annuler" }, phone["fr"]);
        var many = new Dictionary<string, Dictionary<string, TranslationOverride>>
        {
            ["fr"] = Enumerable.Range(0, TranslationOverrides.MaxCount + 5)
                .ToDictionary(i => $"k.{i}", _ => new TranslationOverride { Text = "x", Source = "y" }),
        };
        Assert.Equal(TranslationOverrides.MaxCount, TranslationOverrides.ForPhone(many)["fr"].Count);
    }

    [Theory]
    [InlineData("config.default.json")]
    [InlineData("config.default.linux.json")]
    [InlineData("config.default.macos.json")]
    public void EachDefaultConfigStartsWithNoCorrections(string name)
    {
        using var stream = typeof(AgentConfig).Assembly.GetManifestResourceStream(name);
        Assert.NotNull(stream);
        using var doc = JsonDocument.Parse(stream, new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var translations = doc.RootElement.GetProperty("translations");
        Assert.Equal(JsonValueKind.Object, translations.ValueKind);
        Assert.Empty(translations.EnumerateObject());
    }
}
