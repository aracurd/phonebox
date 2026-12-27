using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using PhoneBox.Agent;
using Xunit;

public sealed class MailMonitorTests : IDisposable
{
    private const string User = "me@example.test";
    private const string Password = "app-password-s3cret";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pb-mail-" + Guid.NewGuid().ToString("N"));
    private readonly FakeImap _imap = new();
    private readonly ListLogger<MailMonitor> _log = new();

    public MailMonitorTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        _imap.Dispose();
        try { Directory.Delete(_dir, true); } catch { }
    }

    // ---------------------------------------------------------------- set-up

    private object Account(string name = "Work", string? password = Password, string? folders = null, bool startTls = false, int? port = null) =>
        new { name, host = "127.0.0.1", port = port ?? _imap.Port, startTls, username = User, password, folders };

    private static string Json(object[] accounts, bool enabled = true, bool widget = true, bool pageEnabled = true, string? widgetAccounts = null,
        bool rule = false, string? ruleMatch = null) =>
        JsonSerializer.Serialize(new
        {
            mail = new { enabled, everySec = 60, accounts },
            pages = new[]
            {
                new { id = "home", title = "Home", enabled = true, widgets = Array.Empty<object>() },
                new { id = "p", title = "P", enabled = pageEnabled, widgets = widget ? new object[] { new { id = "m", type = "mail", x = 0, y = 0, w = 4, h = 3, options = new { accounts = widgetAccounts } } } : [] },
            },
            rules = rule ? new object[] { new { id = "r", name = "Mail", enabled = true, when = "mail-unread", match = ruleMatch, then = "notify" } } : [],
        });

    private ConfigStore Store(string json)
    {
        var path = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, json);
        return new ConfigStore(path);
    }

    private static void Save(ConfigStore store, string json)
    {
        File.WriteAllText(store.Path, json);
        File.SetLastWriteTimeUtc(store.Path, DateTime.UtcNow.AddSeconds(5)); // a new stamp, so the store reads it again
    }

    private MailMonitor Monitor(ConfigStore store) => new(store, _log)
    {
        ConfigCheck = TimeSpan.FromMilliseconds(50),
        CheckEvery = TimeSpan.FromMilliseconds(200),
        CertificateCheck = _imap.TrustOnlyMe,
    };

    private static async Task<T> Until<T>(Func<T> read, Func<T, bool> done, int ms = 10_000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        for (; ; await Task.Delay(25))
        {
            var v = read();
            if (done(v) || DateTime.UtcNow > until) return v;
        }
    }

    // ---------------------------------------------------------------- when it asks

    [Theory]
    [InlineData(false, true, true)]  // Mail off
    [InlineData(true, false, true)]  // no widget and no rule
    [InlineData(true, true, false)]  // the widget's page is off
    public async Task NoConnectionWithoutMailOrAUse(bool enabled, bool widget, bool pageEnabled)
    {
        var store = Store(Json([Account()], enabled, widget, pageEnabled));
        var monitor = Monitor(store);
        await monitor.StartAsync(CancellationToken.None);
        await Task.Delay(500);
        await monitor.StopAsync(CancellationToken.None);
        Assert.Equal(0, _imap.Connections);
        Assert.All(monitor.Snapshot(), s => Assert.Equal("off", s.State));
    }

    [Fact]
    public async Task OnlyTheAccountsAWidgetOrARuleNamesAreCounted()
    {
        var store = Store(Json([Account("Work"), Account("Home")], widgetAccounts: "home"));
        var monitor = Monitor(store);
        await monitor.StartAsync(CancellationToken.None);
        var s = await Until(monitor.Snapshot, l => l.Single(a => a.Name == "Home").State == "ok");
        await monitor.StopAsync(CancellationToken.None);
        Assert.Equal("off", s.Single(a => a.Name == "Work").State);
        Assert.Equal("ok", s.Single(a => a.Name == "Home").State);
    }

    // ---------------------------------------------------------------- what it reads

    [Fact]
    public async Task CountsWithStatusAloneAndNeverOpensFetchesOrMarksAnything()
    {
        _imap.Unseen["INBOX"] = 3;
        _imap.Unseen["Archive"] = 2;
        var store = Store(Json([Account(folders: "INBOX, Archive")]));
        var monitor = Monitor(store);
        await monitor.StartAsync(CancellationToken.None);
        var s = (await Until(monitor.Snapshot, l => l[0].State == "ok"))[0];
        await monitor.StopAsync(CancellationToken.None);

        Assert.Equal(("Work", "ok", 5), (s.Name, s.State, s.Unread));
        Assert.Equal([new MailFolderCount("INBOX", 3), new MailFolderCount("Archive", 2)], s.Folders);
        var verbs = _imap.Commands.Select(c => c.Split(' ', 3)[1].ToUpperInvariant()).ToHashSet();
        Assert.Subset(new HashSet<string> { "CAPABILITY", "LOGIN", "LIST", "NAMESPACE", "STATUS", "LOGOUT", "NOOP", "ID" }, verbs);
        Assert.Contains("STATUS", verbs);
        Assert.Contains(_imap.Commands, c => Regex.IsMatch(c, @"STATUS ""?INBOX""? \(UNSEEN\)", RegexOptions.IgnoreCase));
    }

    [Fact]
    public async Task StartTlsMustSucceedNeverAPlainSignIn()
    {
        using var plain = new FakeImap(implicitTls: false, startTls: true);
        var ok = await MailMonitor.TestAsync(Normalized(Account(startTls: true, port: plain.Port)), CancellationToken.None, plain.TrustOnlyMe);
        Assert.True(ok.Ok);
        Assert.Contains("STARTTLS", plain.Commands.Select(c => c.Split(' ')[1].ToUpperInvariant()));

        using var noTls = new FakeImap(implicitTls: false, startTls: false);
        var refused = await MailMonitor.TestAsync(Normalized(Account(startTls: true, port: noTls.Port)), CancellationToken.None, noTls.TrustOnlyMe);
        Assert.False(refused.Ok);
        Assert.Equal("tls", refused.ErrorKind);
        Assert.DoesNotContain(noTls.Commands, c => c.Contains("LOGIN", StringComparison.OrdinalIgnoreCase)); // the password never went out
    }

    [Fact]
    public async Task ACertificateTheSystemDoesNotTrustIsRefused()
    {
        var r = await MailMonitor.TestAsync(Normalized(Account()), CancellationToken.None); // the system's own check
        Assert.False(r.Ok);
        Assert.Equal("tls", r.ErrorKind);
        Assert.DoesNotContain(_imap.Commands, c => c.Contains("LOGIN", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task AFolderThatIsNotThereIsReportedAndTheOthersStillCount()
    {
        _imap.Unseen["INBOX"] = 4;
        var r = await MailMonitor.TestAsync(Normalized(Account(folders: "INBOX, Nope")), CancellationToken.None, _imap.TrustOnlyMe);
        Assert.False(r.Ok);
        Assert.Equal("folder", r.ErrorKind);
        Assert.Equal([new MailFolderCount("INBOX", 4)], r.Folders);
    }

    [Fact]
    public async Task ARefusedPasswordIsNotTriedAgainUntilTheSettingsChange()
    {
        _imap.Password = "another";
        var store = Store(Json([Account()]));
        var monitor = Monitor(store);
        await monitor.StartAsync(CancellationToken.None);
        var s = (await Until(monitor.Snapshot, l => l[0].State == "error"))[0];
        Assert.Equal("auth", s.ErrorKind);
        await Task.Delay(800); // four count intervals
        Assert.Equal(1, _imap.Logins);

        _imap.Password = Password + "2";
        Save(store, Json([Account(password: Password + "2")]));
        s = (await Until(monitor.Snapshot, l => l[0].State == "ok"))[0];
        await monitor.StopAsync(CancellationToken.None);
        Assert.Equal("ok", s.State);
    }

    [Fact]
    public async Task ARefusedPasswordIsNotTriedAgainWhenItsWidgetComesBack()
    {
        _imap.Password = "another";
        var store = Store(Json([Account()]));
        var monitor = Monitor(store);
        await monitor.StartAsync(CancellationToken.None);
        await Until(monitor.Snapshot, l => l[0].ErrorKind == "auth");
        Assert.Equal(1, _imap.Logins);

        // the widget's page turned off and on again: the account did not change, so the refusal stands
        Save(store, Json([Account()], pageEnabled: false));
        await Until(monitor.Snapshot, l => l[0].State == "off");
        Save(store, Json([Account()]));
        var s = (await Until(monitor.Snapshot, l => l[0].State == "error"))[0];
        await Task.Delay(500);
        await monitor.StopAsync(CancellationToken.None);
        Assert.Equal("auth", s.ErrorKind);
        Assert.Equal(1, _imap.Logins);
    }

    [Theory]
    [InlineData(new[] { "LOGIN", "PLAIN" }, "PLAIN")]
    [InlineData(new[] { "SCRAM-SHA-256" }, "SCRAM-SHA-256")] // a server with LOGINDISABLED keeps its only mechanism
    [InlineData(new[] { "XOAUTH2", "LOGIN" }, "LOGIN")]
    [InlineData(new[] { "CRAM-MD5" }, "CRAM-MD5")]
    [InlineData(new[] { "XOAUTH2" }, null)]
    [InlineData(new string[0], null)]
    public void ACountSignsInWithOneMechanismTheServerOffers(string[] offered, string? expected) =>
        Assert.Equal(expected, MailMonitor.OneMechanism(offered));

    [Fact]
    public async Task AServerThatOffersSaslGetsOneSignInAttempt()
    {
        _imap.Sasl = true;
        var ok = await MailMonitor.TestAsync(Normalized(Account()), CancellationToken.None, _imap.TrustOnlyMe);
        Assert.True(ok.Ok);
        Assert.Contains(_imap.Commands, c => c.Contains("AUTHENTICATE PLAIN", StringComparison.OrdinalIgnoreCase));

        _imap.Password = "another";
        var before = _imap.Logins;
        var refused = await MailMonitor.TestAsync(Normalized(Account()), CancellationToken.None, _imap.TrustOnlyMe);
        Assert.False(refused.Ok);
        Assert.Equal("auth", refused.ErrorKind); // so the monitor stops asking
        Assert.Equal(before + 1, _imap.Logins); // not PLAIN, then LOGIN, then the LOGIN command
    }

    // ---------------------------------------------------------------- the password

    [Fact]
    public async Task ThePasswordNeverReachesThePhoneTheSettingsPageOrTheLog()
    {
        _imap.Password = "wrong";
        var store = Store(Json([Account()]));
        var monitor = Monitor(store);
        await monitor.StartAsync(CancellationToken.None);
        await Until(monitor.Snapshot, l => l[0].State == "error");
        await monitor.StopAsync(CancellationToken.None);

        var cfg = store.Get();
        Assert.Equal(Password, cfg.Mail.Accounts[0].Password);
        var phone = JsonSerializer.Serialize(new { pub = cfg.ToPublic(), mail = monitor.Snapshot() });
        foreach (var secret in new[] { Password, User, "127.0.0.1" }) Assert.DoesNotContain(secret, phone);

        var settings = JsonSerializer.SerializeToNode(cfg, ConfigStore.WriteOpts)!.AsObject();
        MailConfig.Redact(settings);
        Assert.DoesNotContain(Password, settings.ToJsonString());
        Assert.True(settings["mail"]!["accounts"]![0]!["passwordSet"]!.GetValue<bool>());
        Assert.All(_log.Lines, l => { Assert.DoesNotContain(Password, l); Assert.DoesNotContain(User, l); });
    }

    [Fact]
    public void ASaveKeepsThePasswordOnlyForTheSameServerAndUser()
    {
        var stored = MailConfig.Normalized(new MailConfig { Accounts = [new() { Name = "Work", Host = "imap.example.test", Username = User, Password = Password }] });
        var same = new AgentConfig { Mail = new MailConfig { Accounts = [new() { Name = "Work", Host = "IMAP.example.test", Username = User }] } };
        Assert.True(MailConfig.KeepPasswords(same, stored));
        Assert.Equal(Password, same.Mail.Accounts[0].Password);

        var moved = new AgentConfig { Mail = new MailConfig { Accounts = [new() { Name = "Work", Host = "evil.example.test", Username = User }] } };
        Assert.False(MailConfig.KeepPasswords(moved, stored));
        Assert.Null(moved.Mail.Accounts[0].Password);

        var otherUser = new AgentConfig { Mail = new MailConfig { Accounts = [new() { Name = "Work", Host = "imap.example.test", Username = "you@example.test" }] } };
        Assert.False(MailConfig.KeepPasswords(otherUser, stored));
    }

    // ---------------------------------------------------------------- the rule and the phone's path

    [Fact]
    public void AReplacementThatCannotBeStoredKeepsTheSavedPassword()
    {
        var stored = MailConfig.Normalized(new MailConfig { Accounts = [new() { Name = "Work", Host = "imap.example.test", Username = User, Password = Password }] });
        foreach (var bad in new[] { "replacement\t", new string('x', 257) })
        {
            var proposed = new AgentConfig { Mail = new MailConfig { Accounts = [new() { Name = "Work", Host = "imap.example.test", Username = User, Password = bad }] } };
            Assert.True(MailConfig.KeepPasswords(proposed, stored));
            Assert.Equal(Password, MailConfig.Normalized(proposed.Mail).Accounts[0].Password);
        }
        // "" still removes it
        var removed = new AgentConfig { Mail = new MailConfig { Accounts = [new() { Name = "Work", Host = "imap.example.test", Username = User, Password = "" }] } };
        Assert.False(MailConfig.KeepPasswords(removed, stored));
    }

    [Fact]
    public void InboxIsCountedOnceWhateverItsCase()
    {
        Assert.Equal(["INBOX", "Clients"], MailConfig.FoldersOf(new MailAccount { Folders = "INBOX, inbox, Clients, Inbox" }));
        Assert.Equal(["Clients", "clients"], MailConfig.FoldersOf(new MailAccount { Folders = "Clients, clients" })); // other names keep their case
    }

    [Fact]
    public void AnAccountKeepsItsNameAndAnUnnamedOneIsNeverItsUserName()
    {
        static MailAccount A(string? name) => new() { Name = name, Host = "imap.example.test", Username = User };
        // "New" renamed to "Work": the account already called "Work 2" keeps its name, the renamed one gets "Work 3"
        var c = MailConfig.Normalized(new MailConfig { Accounts = [A("Work"), A("Work"), A("Work 2"), A(null)] });
        Assert.Equal(["Work", "Work 3", "Work 2", "Mail"], c.Accounts.Select(a => a.Name));
        c = MailConfig.Normalized(new MailConfig { Accounts = [A(null), A(null)] });
        Assert.Equal(["Mail", "Mail 2"], c.Accounts.Select(a => a.Name));
        Assert.DoesNotContain(c.Accounts, a => a.Name!.Contains('@'));
        // "," and "|" separate names in a widget's and a rule's list: a name cannot hold them
        c = MailConfig.Normalized(new MailConfig { Accounts = [A("Work|Home"), A("A, B"), A("Work  Mail")] });
        Assert.Equal(["Work Home", "A B", "Work  Mail"], c.Accounts.Select(a => a.Name)); // other spaces kept as typed
    }

    [Fact]
    public async Task TheRuleSeesTheUnreadCountOfTheAccountsItNames()
    {
        _imap.Unseen["INBOX"] = 2;
        var store = Store(Json([Account("Work"), Account("Home")], widget: false, rule: true));
        var monitor = Monitor(store);
        await monitor.StartAsync(CancellationToken.None);
        await Until(monitor.Snapshot, l => l.All(a => a.State == "ok"));
        Assert.Equal(4, monitor.Unread([]).Unread);
        Assert.Equal(2, monitor.Unread(["home"]).Unread);
        Assert.Equal(["Home"], monitor.Unread(["home"]).Accounts);
        Assert.Equal(0, monitor.Unread(["other"]).Unread);
        await monitor.StopAsync(CancellationToken.None);
        Assert.Equal(0, monitor.Unread([]).Unread); // stopped: nothing counted is kept
    }

    [Fact]
    public void ThePhoneMayReadTheCountsButNotTestAnAccount()
    {
        Assert.True(Lan.AllowedOverLan(new PathString("/api/mail")));
        Assert.False(Lan.AllowedOverLan(new PathString("/api/mail/test")));
    }

    private static MailAccount? Normalized(object account) =>
        MailConfig.Normalized(JsonSerializer.Deserialize<MailAccount>(JsonSerializer.Serialize(account), ConfigStore.ReadOpts)!);

    // ---------------------------------------------------------------- the latest unread senders and subjects (#981)

    private static readonly DateTimeOffset Day = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

    /// <summary>A configuration with these Mail widgets on one page, as raw JSON options, and the account Work.</summary>
    private string WithWidgets(bool pageEnabled = true, params string[] options) => $$"""
        {"mail":{"enabled":true,"everySec":60,"accounts":[{{JsonSerializer.Serialize(Account())}}]},
         "pages":[{"id":"home","title":"Home","enabled":true,"widgets":[]},
                  {"id":"p","title":"P","enabled":{{(pageEnabled ? "true" : "false")}},"widgets":[{{string.Join(",", options.Select((o, i) =>
                      $$"""{"id":"m{{i}}","type":"mail","x":0,"y":{{i * 3}},"w":4,"h":3,"options":{{o}}}"""))}}]}]}
        """;

    private void Inbox(params FakeMessage[] messages)
    {
        _imap.Messages["INBOX"] = [.. messages];
        _imap.Unseen["INBOX"] = messages.Count(m => !m.Seen);
    }

    /// <summary>The account Work, with no Mail widget and a rule for unread mail from <paramref name="match"/>.</summary>
    private string WithSenderRule(string match, bool on = true, string mail = "true") => $$"""
        {"mail":{"enabled":{{mail}},"everySec":60,"accounts":[{{JsonSerializer.Serialize(Account())}}]},
         "pages":[{"id":"home","title":"Home","enabled":true,"widgets":[]}],
         "rules":[{"id":"r","name":"Boss","enabled":{{(on ? "true" : "false")}},"when":"mail-from","match":{{JsonSerializer.Serialize(match)}},"then":"notify"}]}
        """;

    [Fact]
    public async Task TheSenderRuleCountsTheUnreadMailOfTheSendersItNames()
    {
        Inbox(new FakeMessage(1, false, "Ana Lima", "ana@example.test", "SUBJECT-1", Day), new FakeMessage(2, true, "Ana Lima", "ana@example.test", "read", Day),
            new FakeMessage(3, false, "Shop", "news@shop.example", "SUBJECT-3", Day), new FakeMessage(4, false, null, "it@example.test", "SUBJECT-4", Day));
        var store = Store(WithSenderRule("ana@example.test"));
        var monitor = Monitor(store);
        await monitor.StartAsync(CancellationToken.None);
        await Until(() => monitor.UnreadFrom(["ANA@example.test"]), n => n > 0);
        Assert.Equal(1, monitor.UnreadFrom(["ana@example.test"]));
        Assert.Equal(2, monitor.UnreadFrom(["@example.test"]));
        Assert.Equal(2, monitor.UnreadFrom(["lima", "shop"]));
        Assert.Equal(0, monitor.UnreadFrom(["na@example.test"])); // a whole address, not its end
        Assert.Equal(0, monitor.UnreadFrom(["@"]));
        Assert.Equal(0, monitor.UnreadFrom([]));
        // the phone's answer has the count, and nothing of what the rule reads
        var answer = JsonSerializer.Serialize(monitor.Snapshot(), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.DoesNotContain("ana", answer, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SUBJECT", answer);
        Assert.All(_log.Lines, l => Assert.DoesNotContain("example.test", l));
        await monitor.StopAsync(CancellationToken.None);
        Assert.Equal(0, monitor.UnreadFrom(["@example.test"]));
        Assert.DoesNotContain(_imap.Commands, c => Verb(c) is "SELECT" or "STORE" or "UID STORE" || c.Contains("BODY", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("ana@example.test", true, "true", true)]
    [InlineData("ana@example.test", false, "true", false)] // the rule is off
    [InlineData("", true, "true", false)] // it names nobody
    [InlineData(" | ", true, "true", false)]
    [InlineData("@", true, "true", false)] // nobody is "@"
    public void SendersAreReadOnlyForAnEnabledRuleThatNamesOne(string match, bool on, string mail, bool read)
    {
        var c = Store(WithSenderRule(match, on, mail)).Get();
        Assert.Equal(read, MailMonitor.SendersWanted(c));
        Assert.Equal(read ? 1 : 0, MailMonitor.InUse(c).Count());
    }

    [Fact]
    public async Task HeadersThatCannotBeReadLeaveTheSenderRuleAsItWas()
    {
        Inbox(new FakeMessage(1, false, "Ana Lima", "ana@example.test", "Hello", Day));
        var store = Store(WithSenderRule("ana@example.test"));
        var monitor = Monitor(store);
        await monitor.StartAsync(CancellationToken.None);
        Assert.Equal(1, await Until(() => monitor.UnreadFrom(["ana@example.test"]), n => n == 1));
        _imap.FailFetchWith = "not now";
        async Task ThreeMore(string verb)
        {
            var before = _imap.Commands.Count(c => Verb(c) == verb);
            Assert.True(await Until(() => _imap.Commands.Count(c => Verb(c) == verb), n => n >= before + 3) >= before + 3);
        }
        await ThreeMore("LOGOUT");
        Assert.Equal(1, monitor.UnreadFrom(["ana@example.test"]));
        // a change of a widget, which starts the count over, does not drop it either
        _imap.FailFetchWith = "still not now";
        Save(store, WithSenderRule("ana@example.test").Replace("\"widgets\":[]", """
            "widgets":[{"id":"m","type":"mail","x":0,"y":0,"w":4,"h":3,"options":{"latest":true}}]
            """));
        await ThreeMore("LOGOUT");
        await ThreeMore("LOGOUT");
        Assert.Equal(1, monitor.UnreadFrom(["ana@example.test"]));
        // nor does a folder that can't be counted, or an account that can't be reached
        _imap.FailStatus = true;
        await ThreeMore("STATUS");
        Assert.Equal(1, monitor.UnreadFrom(["ana@example.test"]));
        _imap.FailStatus = false;
        // read on another device: the next count that works ends it
        _imap.FailFetchWith = null;
        Inbox(new FakeMessage(1, true, "Ana Lima", "ana@example.test", "Hello", Day));
        Assert.Equal(0, await Until(() => monitor.UnreadFrom(["ana@example.test"]), n => n == 0));
        await monitor.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task TurningASenderRuleOnKeepsTheCountForTheOtherRules()
    {
        Inbox(new FakeMessage(1, false, "Ana Lima", "ana@example.test", "Hello", Day));
        var both = WithSenderRule("ana@example.test", on: false).Replace("\"rules\":[", """
            "rules":[{"id":"u","name":"Any","enabled":true,"when":"mail-unread","then":"notify"},
            """);
        var store = Store(both);
        var monitor = Monitor(store);
        await monitor.StartAsync(CancellationToken.None);
        Assert.Equal(1, await Until(() => monitor.Unread([]).Unread, n => n == 1));
        Assert.Equal(0, monitor.UnreadFrom(["ana@example.test"]));
        // from here on the count is never missing, while the account is read anew with the senders
        Save(store, both.Replace("\"enabled\":false", "\"enabled\":true"));
        Assert.Equal(1, await Until(() => { Assert.Equal(1, monitor.Unread([]).Unread); return monitor.UnreadFrom(["ana@example.test"]); }, n => n == 1));
        await monitor.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task AFolderThatIsDeletedEndsWhatTheSenderRuleSawInIt()
    {
        _imap.Unseen["Clients"] = 1;
        _imap.Messages["Clients"] = [new FakeMessage(1, false, "Ana Lima", "ana@example.test", "Hello", Day)];
        var store = Store(WithSenderRule("ana@example.test").Replace("\"folders\":null", "\"folders\":\"Clients\""));
        var monitor = Monitor(store);
        await monitor.StartAsync(CancellationToken.None);
        Assert.Equal(1, await Until(() => monitor.UnreadFrom(["ana@example.test"]), n => n == 1));
        _imap.Unseen.Remove("Clients");
        Assert.Equal(0, await Until(() => monitor.UnreadFrom(["ana@example.test"]), n => n == 0));
        await monitor.StopAsync(CancellationToken.None);
    }

    private static string Verb(string command) => command.Split(' ', 3) switch
    {
        [_, var v, var rest] when v.Equals("UID", StringComparison.OrdinalIgnoreCase) => ("UID " + rest.Split(' ')[0]).ToUpperInvariant(),
        [_, var v, ..] => v.ToUpperInvariant(),
        _ => "",
    };

    [Fact]
    public async Task TheLatestUnreadComeFromHeadersAloneOfAFolderOpenedReadOnly()
    {
        Inbox(new FakeMessage(1, true, "Old", "old@example.test", "Already read", Day),
            new(2, false, "Ana Lima", "ana@example.test", "Invoice 42", Day.AddHours(1)),
            new(3, true, "Read", "read@example.test", "Seen too", Day.AddHours(2)),
            new(4, false, null, "bot@example.test", "Build \u202Egnissap\u202C done", Day.AddHours(3)),
            new(5, false, "Third", "third@example.test", "Third unread", Day.AddHours(4)));
        var store = Store(WithWidgets(true, """{"latest":true,"latestCount":2}"""));
        var monitor = Monitor(store);
        await monitor.StartAsync(CancellationToken.None);
        var view = MailLatest.ForWidget(store.Get(), null, "p", "m0");
        var s = (await Until(() => monitor.Snapshot(store.Get().Mail, view), l => l[0].Latest is { Count: > 0 }))[0];
        await monitor.StopAsync(CancellationToken.None);

        // the newest two unread, newest first; a sender without a name is its address; the override marks are gone
        Assert.Equal([new MailMessage("Third", "Third unread", "INBOX", Day.AddHours(4).ToUnixTimeMilliseconds()),
            new MailMessage("bot@example.test", "Build gnissap done", "INBOX", Day.AddHours(3).ToUnixTimeMilliseconds())], s.Latest);
        Assert.Equal(3, s.Unread);
        var commands = _imap.Commands;
        Assert.Contains(commands, c => Verb(c) == "EXAMINE");
        Assert.DoesNotContain(commands, c => Verb(c) is "SELECT" or "STORE" or "UID STORE" or "EXPUNGE" or "COPY" or "MOVE" or "FETCH");
        // only these items: no body, no structure, no header by name
        foreach (var fetch in commands.Where(c => Verb(c) == "UID FETCH"))
        {
            var items = Regex.Match(fetch, @"\((.*)\)\s*$").Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Assert.All(items, i => Assert.Contains(i.ToUpperInvariant(), new[] { "UID", "ENVELOPE", "INTERNALDATE", "FLAGS" }));
        }
        Assert.All(commands, c => Assert.DoesNotContain("BODY", c, StringComparison.OrdinalIgnoreCase));
        // and nothing about them in the log
        Assert.All(_log.Lines, l => { Assert.DoesNotContain("Invoice", l); Assert.DoesNotContain("Ana", l); });
    }

    [Fact]
    public async Task WithTheOptionOffOrItsPageOffNoFolderIsOpened()
    {
        Inbox(new FakeMessage(1, false, "Ana", "ana@example.test", "Hello", Day));
        foreach (var json in new[] { WithWidgets(true, """{"latest":false}"""), WithWidgets(true, "{}"), WithWidgets(false, """{"latest":true}""") })
        {
            var store = Store(json.Contains("\"enabled\":false,\"widgets\"")
                ? json.Replace("\"widgets\":[]}", "\"widgets\":[{\"id\":\"c\",\"type\":\"mail\",\"x\":0,\"y\":0,\"w\":4,\"h\":3,\"options\":{}}]}") : json);
            var monitor = Monitor(store);
            await monitor.StartAsync(CancellationToken.None);
            var s = (await Until(() => monitor.Snapshot(store.Get().Mail, (Array.Empty<string>(), 3)), l => l[0].State == "ok"))[0];
            await monitor.StopAsync(CancellationToken.None);
            Assert.Equal("ok", s.State);
            Assert.Null(s.Latest);
        }
        Assert.DoesNotContain(_imap.Commands, c => Verb(c) is "EXAMINE" or "UID SEARCH" or "UID FETCH");
    }

    [Fact]
    public async Task EachWidgetGetsTheLatestOnlyWithItsOwnOptionAndItsOwnNumber()
    {
        Inbox(new FakeMessage(1, false, "A", "a@example.test", "One", Day), new(2, false, "B", "b@example.test", "Two", Day.AddHours(1)),
            new(3, false, "C", "c@example.test", "Three", Day.AddHours(2)));
        var store = Store(WithWidgets(true, """{"latest":true,"latestCount":3}""", """{"latest":true,"latestCount":1}""", """{"latest":false}""",
            """{"latest":true,"accounts":"Home"}"""));
        var monitor = Monitor(store);
        await monitor.StartAsync(CancellationToken.None);
        var cfg = store.Get();
        IReadOnlyList<MailAccountStatus> For(string? widget) => monitor.Snapshot(cfg.Mail, MailLatest.ForWidget(cfg, null, "p", widget));
        await Until(() => For("m0"), l => l[0].Latest is { Count: 3 });
        var (all, one, off, other, none, elsewhere) = (For("m0")[0], For("m1")[0], For("m2")[0], For("m3")[0], For(null)[0],
            monitor.Snapshot(cfg.Mail, MailLatest.ForWidget(cfg, null, "home", "m0"))[0]);
        await monitor.StopAsync(CancellationToken.None);
        Assert.Equal(3, all.Latest!.Count);
        Assert.Equal(["Three"], one.Latest!.Select(m => m.Subject));
        Assert.Null(off.Latest); // its option is off, though another widget reads the same account
        Assert.Null(other.Latest); // it lists another account
        Assert.Null(none.Latest); // a request that names no widget
        Assert.Null(elsewhere.Latest); // not that page's widget
        Assert.Equal(3, all.Unread);
    }

    [Fact]
    public void ASmartStackCardIsFoundByItsStackAndItsOwnId()
    {
        var store = Store($$$"""
            {"mail":{"enabled":true,"accounts":[{{{JsonSerializer.Serialize(Account())}}}]},
             "pages":[{"id":"p","title":"P","enabled":true,"widgets":[{"id":"s","type":"stack","x":0,"y":0,"w":4,"h":3,"options":{"widgets":[
               {"id":"on","type":"mail","options":{"latest":true,"latestCount":4}},
               {"id":"off","type":"mail","enabled":false,"options":{"latest":true}}]}}]}]}
            """);
        var cfg = store.Get();
        Assert.Equal(4, MailLatest.ForWidget(cfg, null, "p", "s:on")?.Count);
        Assert.Null(MailLatest.ForWidget(cfg, null, "p", "s:off")); // a card that is off
        Assert.Equal(4, MailLatest.Wanted(cfg)["Work"]);
        // a phone whose own page selection leaves the Mail page out gets nothing from it; another phone does
        var chosen = Store(WithWidgets(true, """{"latest":true}""").TrimEnd().TrimEnd('}') + ""","phones":[{"id":"kitchen","pages":["home"]},{"id":"desk","pages":["home","p"]}]}""").Get();
        Assert.Null(MailLatest.ForWidget(chosen, "kitchen", "p", "m0"));
        Assert.Equal(3, MailLatest.ForWidget(chosen, "desk", "p", "m0")?.Count);
        Assert.Equal(3, MailLatest.ForWidget(chosen, null, "p", "m0")?.Count); // a browser panel shows every page
        var off = Store(WithWidgets(false, """{"latest":true}""")).Get();
        Assert.Null(MailLatest.ForWidget(off, null, "p", "m0")); // on a page that is off
        Assert.Empty(MailLatest.Wanted(off));
    }

    [Fact]
    public async Task AFolderWithManyUnreadIsSearchedFromItsNewestUids_WidenedOnceWhenTooFewAreThere()
    {
        _imap.Messages["INBOX"] = [.. Enumerable.Range(1, 30_000).Select(i => new FakeMessage((uint)i, false, "S", "s@example.test", "M" + i, Day.AddMinutes(i)))];
        _imap.Unseen["INBOX"] = 30_000;
        var store = Store(WithWidgets(true, """{"latest":true,"latestCount":2}"""));
        var monitor = Monitor(store);
        await monitor.StartAsync(CancellationToken.None);
        var view = MailLatest.ForWidget(store.Get(), null, "p", "m0");
        var s = (await Until(() => monitor.Snapshot(store.Get().Mail, view), l => l[0].Latest is { Count: > 0 }))[0];
        await monitor.StopAsync(CancellationToken.None);
        Assert.Equal(["M30000", "M29999"], s.Latest!.Select(m => m.Subject));
        var searches = _imap.Commands.Where(c => Verb(c) == "UID SEARCH").Distinct().ToList();
        Assert.All(searches, c => Assert.Matches(@"UID 29501:30000\b", c)); // the newest 500 were enough

        using var sparse = new FakeImap();
        sparse.Messages["INBOX"] = [.. Enumerable.Range(1, 1_000).Select(i => new FakeMessage((uint)i, i != 7, "S", "s@example.test", "M" + i, Day.AddMinutes(i)))];
        sparse.Unseen["INBOX"] = 1;
        var (ok, _, _, latest) = await CountWithLatest(sparse, 3);
        Assert.True(ok);
        Assert.Equal(["M7"], latest!.Select(m => m.Subject));
        var ranges = sparse.Commands.Where(c => Verb(c) == "UID SEARCH").Select(c => Regex.Match(c, @"UID (\d+:\d+)").Groups[1].Value).ToList();
        Assert.Equal(["501:1000", "1:1000"], ranges); // the newest 500, then once wider; never the whole folder unbounded
    }

    private async Task<(bool Ok, string? Kind, IReadOnlyList<MailFolderCount> Folders, IReadOnlyList<MailMessage>? Latest)> CountWithLatest(FakeImap server, int n)
    {
        var monitor = new MailMonitor(Store(Json([Account()])), _log) { CertificateCheck = server.TrustOnlyMe };
        var a = Normalized(Account(port: server.Port));
        var s = await monitor.CountAsync(a, CancellationToken.None, n);
        return (s.State == "ok", s.ErrorKind, s.Folders, s.Latest);
    }

    [Fact]
    public async Task AFailedFetchKeepsTheCountAndItsTextGoesNowhere()
    {
        const string Secret = "SECRET-SUBJECT-4711";
        Inbox(new FakeMessage(1, false, "Ana", "ana@example.test", Secret, Day));
        _imap.FailFetchWith = $"{Secret} could not be fetched";
        var store = Store(WithWidgets(true, """{"latest":true}"""));
        var monitor = Monitor(store);
        await monitor.StartAsync(CancellationToken.None);
        var view = MailLatest.ForWidget(store.Get(), null, "p", "m0");
        await Until(() => _imap.Commands.Count(c => Verb(c) == "UID FETCH"), n => n >= 2);
        var s = monitor.Snapshot(store.Get().Mail, view);
        await monitor.StopAsync(CancellationToken.None);
        Assert.Equal(("ok", 1, null), (s[0].State, s[0].Unread, s[0].ErrorKind)); // the count stands, with no folder error
        Assert.Empty(s[0].Latest!);
        Assert.DoesNotContain(Secret, JsonSerializer.Serialize(s, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.All(_log.Lines, l => Assert.DoesNotContain(Secret, l));
    }

    [Fact]
    public async Task AConnectionLostWhileReadingHeadersKeepsEveryFoldersCount()
    {
        Inbox(new FakeMessage(1, false, "Ana", "ana@example.test", "Hello", Day));
        _imap.Unseen["Archive"] = 4;
        _imap.DropOnFetch = true;
        var monitor = Monitor(Store(WithWidgets(true, """{"latest":true}""")));
        var account = Normalized(new { name = "Work", host = "localhost", port = _imap.Port, username = User, password = Password, folders = "INBOX, Archive" })!;
        var s = await monitor.CountAsync(account, CancellationToken.None, latest: 3);
        Assert.Equal(("ok", null, 5), (s.State, s.ErrorKind, s.Unread));
        Assert.Empty(s.Latest!);
    }

    [Fact]
    public async Task TurningTheOptionOffStopsReadingHeaders()
    {
        Inbox(new FakeMessage(1, false, "Ana", "ana@example.test", "Hello", Day));
        var store = Store(WithWidgets(true, """{"latest":true}"""));
        var monitor = Monitor(store);
        await monitor.StartAsync(CancellationToken.None);
        await Until(() => _imap.Commands.Count(c => Verb(c) == "UID FETCH"), n => n >= 1);
        Save(store, WithWidgets(true, """{"latest":false}"""));
        // three counts in a row that ended without reading a header after the last one that did
        List<string> SinceLastFetch() => _imap.Commands.Select(Verb).Reverse().TakeWhile(v => v != "UID FETCH").ToList();
        await Until(SinceLastFetch, l => l.Count(v => v == "LOGOUT") >= 4);
        await monitor.StopAsync(CancellationToken.None);
        // from the newest back to the end of the last count with headers: only counts by STATUS
        var later = SinceLastFetch();
        Assert.True(later.Count(v => v == "STATUS") >= 3);
        Assert.DoesNotContain("EXAMINE", later);
    }

    [Theory]
    [InlineData("Ana Lima", "ana@example.test", "Ana Lima")]
    [InlineData(null, "ana@example.test", "ana@example.test")]
    [InlineData("  ", "ana@example.test", "ana@example.test")]
    [InlineData("boss@company.example", "x@elsewhere.example", "x@elsewhere.example")] // a name that poses as another address
    [InlineData("Boss <boss@company.example>", "x@elsewhere.example", "x@elsewhere.example")]
    [InlineData("ana@example.test", "ANA@example.test", "ana@example.test")] // the same address
    [InlineData("A\u200Bna\u202E Lima", "ana@example.test", "Ana Lima")]
    public void TheSenderIsItsNameUnlessThatPosesAsAnotherAddress(string? name, string address, string expected) =>
        Assert.Equal(expected, MailLatest.Sender(name, address));

    [Fact]
    public void SubjectsLoseHiddenAndControlCharactersAndAreCut()
    {
        Assert.Equal("Pay now", MailLatest.Clean("Pay\u2066 \u2067now\u2069\u200D", 200));
        // joiners stay where a word or an emoji needs one, and only there
        Assert.Equal("\u0645\u06CC\u200C\u062E\u0648\u0627\u0647\u0645", MailLatest.Clean("\u0645\u06CC\u200C\u200C\u062E\u0648\u0627\u0647\u0645", 200));
        Assert.Equal("\U0001F468\u200D\U0001F4BB hi", MailLatest.Clean("\U0001F468\u200D\U0001F4BB \u200Dh\u200Di\u200C", 200));
        Assert.Equal("a b", MailLatest.Clean("a\r\n\tb\u0007", 200));
        Assert.Equal("", MailLatest.Clean("\u200B\uFEFF", 200));
        Assert.Equal(new string('x', 200), MailLatest.Clean(new string('x', 500), MailLatest.SubjectMax));
        var emoji = new string('x', 199) + "\U0001F600";
        Assert.Equal(new string('x', 199), MailLatest.Clean(emoji, 200)); // never half of a pair
        Assert.Equal(0, MailLatest.Count(null));
        Assert.Equal(MailLatest.MaxCount, MailLatest.Count(new Dictionary<string, JsonElement> { ["latest"] = JsonSerializer.SerializeToElement(true), ["latestCount"] = JsonSerializer.SerializeToElement(99) }));
        Assert.Equal(MailLatest.DefaultCount, MailLatest.Count(new Dictionary<string, JsonElement> { ["latest"] = JsonSerializer.SerializeToElement(true) }));
    }

    // ---------------------------------------------------------------- an in-process IMAP server

    /// <summary>
    /// Just enough IMAP4rev1 for the monitor: a greeting, CAPABILITY, STARTTLS, LOGIN, LIST, STATUS … (UNSEEN) and LOGOUT,
    /// and for the latest senders EXAMINE, UID SEARCH and UID FETCH, over TLS with a certificate of its own. Every command
    /// is recorded; anything else (SELECT, STORE…) is answered BAD.
    /// </summary>
    private sealed class FakeImap : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly X509Certificate2 _cert = MakeCert();
        private readonly bool _implicitTls, _startTls;
        private readonly List<string> _commands = [];
        private int _connections, _logins;
        public readonly Dictionary<string, int> Unseen = new(StringComparer.OrdinalIgnoreCase) { ["INBOX"] = 0, ["Archive"] = 0 };
        public string Password = MailMonitorTests.Password;
        /// <summary>The messages of a folder, oldest first: their UID, whether they were read, who sent them, the subject and when.</summary>
        public readonly Dictionary<string, List<FakeMessage>> Messages = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>A FETCH that ends in NO with this text, after sending its data (a server line can quote a subject).</summary>
        public string? FailFetchWith;
        /// <summary>Every STATUS ends in NO.</summary>
        public volatile bool FailStatus;
        /// <summary>A FETCH that drops the connection instead of an answer.</summary>
        public bool DropOnFetch;
        private string? _examined;
        /// <summary>Offer AUTH=PLAIN and AUTH=LOGIN once secure, as most real servers do.</summary>
        public bool Sasl;
        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        public int Connections => Volatile.Read(ref _connections);
        public int Logins => Volatile.Read(ref _logins);
        public IReadOnlyList<string> Commands { get { lock (_commands) return _commands.ToList(); } }

        public FakeImap(bool implicitTls = true, bool startTls = false)
        {
            (_implicitTls, _startTls) = (implicitTls, startTls);
            _listener.Start();
            _ = Task.Run(Accept);
        }

        /// <summary>Accepts this server's own certificate only, so a test still goes through a real TLS handshake.</summary>
        public bool TrustOnlyMe(object sender, X509Certificate? cert, X509Chain? chain, SslPolicyErrors errors) =>
            cert is not null && cert.GetCertHashString() == _cert.GetCertHashString();

        private static X509Certificate2 MakeCert()
        {
            using var key = RSA.Create(2048);
            var req = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            return X509CertificateLoader.LoadPkcs12(cert.Export(X509ContentType.Pkcs12), null);
        }

        private async Task Accept()
        {
            while (true)
            {
                TcpClient c;
                try { c = await _listener.AcceptTcpClientAsync(); } catch { return; }
                Interlocked.Increment(ref _connections);
                _ = Task.Run(() => Serve(c));
            }
        }

        private async Task Serve(TcpClient c)
        {
            using var _ = c;
            Stream stream = c.GetStream();
            try
            {
                if (_implicitTls) stream = await Tls(stream);
                var caps = "IMAP4rev1" + (_startTls && !_implicitTls ? " STARTTLS" : "");
                var secureCaps = "IMAP4rev1" + (Sasl ? " AUTH=PLAIN AUTH=LOGIN" : "");
                var (reader, writer) = Wrap(stream);
                await writer.WriteAsync($"* OK [CAPABILITY {(_implicitTls ? secureCaps : caps)}] fake ready\r\n");
                var secure = _implicitTls;
                while (await reader.ReadLineAsync() is { } line)
                {
                    lock (_commands) _commands.Add(line);
                    var parts = line.Split(' ', 3);
                    if (parts.Length < 2) continue;
                    var (tag, verb, rest) = (parts[0], parts[1].ToUpperInvariant(), parts.Length > 2 ? parts[2] : "");
                    switch (verb)
                    {
                        case "CAPABILITY":
                            await writer.WriteAsync($"* CAPABILITY {(secure ? secureCaps : caps)}\r\n{tag} OK done\r\n");
                            break;
                        case "STARTTLS" when _startTls && !secure:
                            await writer.WriteAsync($"{tag} OK begin TLS\r\n");
                            stream = await Tls(stream);
                            (reader, writer) = Wrap(stream);
                            secure = true;
                            break;
                        case "LOGIN":
                            Interlocked.Increment(ref _logins);
                            var args = Regex.Matches(rest, "\"((?:[^\"\\\\]|\\\\.)*)\"|(\\S+)").Select(m => m.Groups[1].Success ? Regex.Unescape(m.Groups[1].Value) : m.Groups[2].Value).ToList();
                            await writer.WriteAsync(args.Count == 2 && args[0] == User && args[1] == Password
                                ? $"{tag} OK [CAPABILITY IMAP4rev1] logged in\r\n" : $"{tag} NO [AUTHENTICATIONFAILED] invalid credentials\r\n");
                            break;
                        case "AUTHENTICATE" when Sasl:
                        {
                            // every mechanism counts as a sign-in attempt; only PLAIN with the right password succeeds
                            Interlocked.Increment(ref _logins);
                            var mech = rest.Split(' ')[0].ToUpperInvariant();
                            var initial = rest.Contains(' ') ? rest[(rest.IndexOf(' ') + 1)..] : null;
                            if (initial is null)
                            {
                                await writer.WriteAsync("+ \r\n");
                                initial = await reader.ReadLineAsync() ?? "";
                            }
                            var ok = false;
                            if (mech == "PLAIN")
                            {
                                try
                                {
                                    var f = Encoding.UTF8.GetString(Convert.FromBase64String(initial)).Split('\0');
                                    ok = f.Length == 3 && f[1] == User && f[2] == Password;
                                }
                                catch (FormatException) { }
                            }
                            await writer.WriteAsync(ok ? $"{tag} OK [CAPABILITY IMAP4rev1] logged in\r\n" : $"{tag} NO [AUTHENTICATIONFAILED] invalid credentials\r\n");
                            break;
                        }
                        case "LIST":
                            var name = Regex.Match(rest, "(?:\"([^\"]*)\"|(\\S+))\\s*$") is { Success: true } m ? (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value) : "";
                            if (name.Length == 0) await writer.WriteAsync("* LIST (\\Noselect) \"/\" \"\"\r\n");
                            else if (Unseen.ContainsKey(name)) await writer.WriteAsync($"* LIST (\\HasNoChildren) \"/\" {Unseen.Keys.First(k => k.Equals(name, StringComparison.OrdinalIgnoreCase))}\r\n");
                            await writer.WriteAsync($"{tag} OK list done\r\n");
                            break;
                        case "STATUS":
                            var folder = rest.Split(' ')[0].Trim('"');
                            await writer.WriteAsync(!FailStatus & Unseen.TryGetValue(folder, out var n)
                                ? $"* STATUS {folder} (UNSEEN {n})\r\n{tag} OK status done\r\n" : $"{tag} NO no such folder\r\n");
                            break;
                        case "EXAMINE":
                        {
                            _examined = Unseen.Keys.FirstOrDefault(k => k.Equals(rest.Trim().Trim('"'), StringComparison.OrdinalIgnoreCase));
                            if (_examined is null) { await writer.WriteAsync($"{tag} NO no such folder\r\n"); break; }
                            var list = Messages.GetValueOrDefault(_examined) ?? [];
                            var next = list.Count == 0 ? 1 : list.Max(x => x.Uid) + 1;
                            await writer.WriteAsync($"* {list.Count} EXISTS\r\n* 0 RECENT\r\n* OK [UIDVALIDITY 1] valid\r\n* OK [UIDNEXT {next}] next\r\n"
                                + $"* FLAGS (\\Seen \\Answered \\Flagged \\Deleted \\Draft)\r\n* OK [PERMANENTFLAGS ()] none\r\n{tag} OK [READ-ONLY] examined\r\n");
                            break;
                        }
                        case "UID" when rest.StartsWith("SEARCH ", StringComparison.OrdinalIgnoreCase) && _examined is not null:
                        {
                            var range = Regex.Match(rest, @"UID (\d+):(\d+)", RegexOptions.IgnoreCase);
                            var unseenOnly = Regex.IsMatch(rest, @"\bUNSEEN\b", RegexOptions.IgnoreCase);
                            var hits = (Messages.GetValueOrDefault(_examined) ?? []).Where(x => (!unseenOnly || !x.Seen)
                                && (!range.Success || (x.Uid >= uint.Parse(range.Groups[1].Value) && x.Uid <= uint.Parse(range.Groups[2].Value))));
                            await writer.WriteAsync($"* SEARCH {string.Join(' ', hits.Select(x => x.Uid))}\r\n{tag} OK searched\r\n");
                            break;
                        }
                        case "UID" when rest.StartsWith("FETCH ", StringComparison.OrdinalIgnoreCase) && _examined is not null:
                        {
                            if (DropOnFetch) return;
                            var fm = Regex.Match(rest, @"^FETCH (\S+) \((.*)\)$", RegexOptions.IgnoreCase);
                            var wanted = Uids(fm.Groups[1].Value);
                            var list = Messages.GetValueOrDefault(_examined) ?? [];
                            var sb = new StringBuilder();
                            for (var i = 0; i < list.Count; i++)
                                if (wanted.Contains(list[i].Uid))
                                    sb.Append($"* {i + 1} FETCH (UID {list[i].Uid} INTERNALDATE \"{list[i].Date.ToString("dd-MMM-yyyy HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)} +0000\" ENVELOPE {list[i].Envelope()})\r\n");
                            sb.Append(FailFetchWith is { } failure ? $"{tag} NO {failure}\r\n" : $"{tag} OK fetched\r\n");
                            await writer.WriteAsync(sb.ToString());
                            break;
                        }
                        case "UNSELECT" or "CLOSE":
                            _examined = null;
                            await writer.WriteAsync($"{tag} OK closed\r\n");
                            break;
                        case "NOOP":
                            await writer.WriteAsync($"{tag} OK\r\n");
                            break;
                        case "LOGOUT":
                            await writer.WriteAsync($"* BYE\r\n{tag} OK bye\r\n");
                            return;
                        default:
                            await writer.WriteAsync($"{tag} BAD not here\r\n");
                            break;
                    }
                }
            }
            catch (Exception e) when (e is IOException or System.Security.Authentication.AuthenticationException or ObjectDisposedException) { }
        }

        private static HashSet<uint> Uids(string set)
        {
            var uids = new HashSet<uint>();
            foreach (var part in set.Split(','))
                if (part.Split(':') is [var a, var b]) for (var u = Math.Min(uint.Parse(a), uint.Parse(b)); u <= Math.Max(uint.Parse(a), uint.Parse(b)); u++) uids.Add(u); // either way round
                else uids.Add(uint.Parse(part));
            return uids;
        }

        private async Task<Stream> Tls(Stream inner)
        {
            var ssl = new SslStream(inner, leaveInnerStreamOpen: true);
            await ssl.AuthenticateAsServerAsync(_cert);
            return ssl;
        }

        private static (StreamReader, StreamWriter) Wrap(Stream s) =>
            (new StreamReader(s, new UTF8Encoding(false), false, 1024, leaveOpen: true), new StreamWriter(s, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true, NewLine = "\r\n" });

        public void Dispose()
        {
            _listener.Stop();
            _cert.Dispose();
        }
    }

    /// <summary>A message of the fake server; its envelope as IMAP writes it, words outside ASCII as encoded words.</summary>
    private sealed record FakeMessage(uint Uid, bool Seen, string? FromName, string FromAddress, string Subject, DateTimeOffset Date)
    {
        private static string Q(string? s) => s is null ? "NIL"
            : s.All(c => c is >= ' ' and < (char)127) ? "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""
            : "\"=?UTF-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(s)) + "?=\"";

        public string Envelope()
        {
            var at = FromAddress.Split('@');
            var from = $"(({Q(FromName)} NIL {Q(at[0])} {Q(at.Length > 1 ? at[1] : "")}))";
            return $"({Q(Date.ToString("r"))} {Q(Subject)} {from} {from} {from} ((NIL NIL \"me\" \"example.test\")) NIL NIL NIL {Q($"<{Uid}@example.test>")})";
        }
    }
}
