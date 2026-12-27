using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

// Tests for the GitHub counters feature (gh-1808): parsing of counters from GraphQL,
// team auto-detection, error handling, opt-in via widget options.
public sealed class GitHubCounterTests
{
    [Fact]
    public void FullGraphQLResponseParsesAllCounters()
    {
        // Full GraphQL response with all counter data
        var json = """
        {
            "data": {
                "viewer": {
                    "login": "testuser",
                    "organizations": {
                        "nodes": [
                            {
                                "login": "org1",
                                "teams": {
                                    "nodes": [{ "slug": "team1" }, { "slug": "team2" }]
                                }
                            }
                        ]
                    },
                    "pullRequests": {
                        "nodes": [
                            {
                                "number": 1,
                                "title": "PR 1",
                                "isDraft": false,
                                "updatedAt": "2026-12-16T10:00:00Z",
                                "reviewDecision": "APPROVED",
                                "repository": { "nameWithOwner": "testuser/repo1" },
                                "commits": { "nodes": [{ "commit": { "statusCheckRollup": { "state": "SUCCESS" } } }] },
                                "reviewThreads": {
                                    "nodes": [
                                        {
                                            "isResolved": false,
                                            "comments": { "nodes": [{ "viewerDidAuthor": false }] }
                                        }
                                    ]
                                }
                            },
                            {
                                "number": 2,
                                "title": "PR 2",
                                "isDraft": false,
                                "updatedAt": "2026-12-16T09:00:00Z",
                                "reviewDecision": "CHANGES_REQUESTED",
                                "repository": { "nameWithOwner": "testuser/repo2" },
                                "commits": { "nodes": [{ "commit": { "statusCheckRollup": { "state": "FAILURE" } } }] },
                                "reviewThreads": {
                                    "nodes": []
                                }
                            }
                        ]
                    }
                },
                "toReviewMe": { "issueCount": 5 },
                "toReviewTeam": { "issueCount": 3 },
                "myPrsCount": { "issueCount": 10 },
                "needsMeChanges": { "issueCount": 2 },
                "ciFailed": { "issueCount": 1 },
                "search": {
                    "nodes": []
                }
            }
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var counters = GitHubMonitor.ParseCounters(doc.RootElement.GetProperty("data"), doc.RootElement, hasTeamsError: false);

        Assert.NotNull(counters);
        Assert.Equal(5, counters.ToReview.Me);
        Assert.Equal(3, counters.ToReview.Team);
        Assert.True(counters.ToReview.Available);
        Assert.Equal(10, counters.MyPrs);
        Assert.Equal(2, counters.NeedsMe.ChangesRequested);
        // PR 1 has reviewDecision APPROVED (not CHANGES_REQUESTED) and has an unresolved thread with last comment NOT from viewer
        // PR 2 has reviewDecision CHANGES_REQUESTED so it's skipped for unansweredThreads
        // So we should have 1 unanswered thread from PR 1
        Assert.Equal(1, counters.NeedsMe.UnansweredThreads);
        Assert.Equal(1, counters.CiFailed);
    }

    [Fact]
    public void PartialGraphQLErrorOnTeamsMarksToReviewUnavailable()
    {
        // GraphQL response with an error on the teams/organizations field
        var json = """
        {
            "data": {
                "viewer": {
                    "login": "testuser",
                    "pullRequests": {
                        "nodes": []
                    }
                },
                "toReviewMe": { "issueCount": 3 },
                "toReviewTeam": { "issueCount": 0 },
                "myPrsCount": { "issueCount": 5 },
                "needsMeChanges": { "issueCount": 1 },
                "ciFailed": { "issueCount": 0 },
                "search": {
                    "nodes": []
                }
            },
            "errors": [
                {
                    "message": "Resource protected by organization SAML enforcement. You must grant your Personal Access token access to this organization.",
                    "type": "FORBIDDEN",
                    "path": ["viewer", "organizations"],
                    "locations": [{ "line": 3, "column": 9 }]
                }
            ]
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var counters = GitHubMonitor.ParseCounters(doc.RootElement.GetProperty("data"), doc.RootElement, hasTeamsError: true);

        Assert.NotNull(counters);
        Assert.Equal(3, counters.ToReview.Me);
        // Team counter should be 0 when unavailable, but Available flag is false
        Assert.Equal(0, counters.ToReview.Team);
        Assert.False(counters.ToReview.Available);
        Assert.Equal(5, counters.MyPrs);
        Assert.Equal(1, counters.NeedsMe.ChangesRequested);
        Assert.Equal(0, counters.NeedsMe.UnansweredThreads);
        Assert.Equal(0, counters.CiFailed);
    }

    [Fact]
    public void UnresolvedThreadWithoutViewerReplyCountsAsUnanswered()
    {
        var json = """
        {
            "data": {
                "viewer": {
                    "login": "testuser",
                    "organizations": { "nodes": [] },
                    "pullRequests": {
                        "nodes": [
                            {
                                "number": 1,
                                "title": "PR with unresolved thread",
                                "isDraft": false,
                                "updatedAt": "2026-12-16T10:00:00Z",
                                "reviewDecision": null,
                                "repository": { "nameWithOwner": "testuser/repo1" },
                                "commits": { "nodes": [] },
                                "reviewThreads": {
                                    "nodes": [
                                        {
                                            "isResolved": false,
                                            "comments": { "nodes": [{ "viewerDidAuthor": false }] }
                                        }
                                    ]
                                }
                            }
                        ]
                    }
                },
                "toReviewMe": { "issueCount": 0 },
                "toReviewTeam": { "issueCount": 0 },
                "myPrsCount": { "issueCount": 0 },
                "needsMeChanges": { "issueCount": 0 },
                "ciFailed": { "issueCount": 0 },
                "search": {
                    "nodes": []
                }
            }
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var counters = GitHubMonitor.ParseCounters(doc.RootElement.GetProperty("data"), doc.RootElement, hasTeamsError: false);

        Assert.NotNull(counters);
        Assert.Equal(1, counters.NeedsMe.UnansweredThreads);
    }

    [Fact]
    public void ResolvedThreadDoesNotCountAsUnanswered()
    {
        var json = """
        {
            "data": {
                "viewer": {
                    "login": "testuser",
                    "organizations": { "nodes": [] },
                    "pullRequests": {
                        "nodes": [
                            {
                                "number": 1,
                                "title": "PR with resolved thread",
                                "isDraft": false,
                                "updatedAt": "2026-12-16T10:00:00Z",
                                "reviewDecision": null,
                                "repository": { "nameWithOwner": "testuser/repo1" },
                                "commits": { "nodes": [] },
                                "reviewThreads": {
                                    "nodes": [
                                        {
                                            "isResolved": true,
                                            "comments": { "nodes": [{ "viewerDidAuthor": false }] }
                                        }
                                    ]
                                }
                            }
                        ]
                    }
                },
                "toReviewMe": { "issueCount": 0 },
                "toReviewTeam": { "issueCount": 0 },
                "myPrsCount": { "issueCount": 0 },
                "needsMeChanges": { "issueCount": 0 },
                "ciFailed": { "issueCount": 0 },
                "search": {
                    "nodes": []
                }
            }
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var counters = GitHubMonitor.ParseCounters(doc.RootElement.GetProperty("data"), doc.RootElement, hasTeamsError: false);

        Assert.NotNull(counters);
        Assert.Equal(0, counters.NeedsMe.UnansweredThreads);
    }

    [Fact]
    public void ThreadWithViewerReplyDoesNotCountAsUnanswered()
    {
        var json = """
        {
            "data": {
                "viewer": {
                    "login": "testuser",
                    "organizations": { "nodes": [] },
                    "pullRequests": {
                        "nodes": [
                            {
                                "number": 1,
                                "title": "PR with viewer-replied thread",
                                "isDraft": false,
                                "updatedAt": "2026-12-16T10:00:00Z",
                                "reviewDecision": null,
                                "repository": { "nameWithOwner": "testuser/repo1" },
                                "commits": { "nodes": [] },
                                "reviewThreads": {
                                    "nodes": [
                                        {
                                            "isResolved": false,
                                            "comments": { "nodes": [{ "viewerDidAuthor": true }] }
                                        }
                                    ]
                                }
                            }
                        ]
                    }
                },
                "toReviewMe": { "issueCount": 0 },
                "toReviewTeam": { "issueCount": 0 },
                "myPrsCount": { "issueCount": 0 },
                "needsMeChanges": { "issueCount": 0 },
                "ciFailed": { "issueCount": 0 },
                "search": {
                    "nodes": []
                }
            }
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var counters = GitHubMonitor.ParseCounters(doc.RootElement.GetProperty("data"), doc.RootElement, hasTeamsError: false);

        Assert.NotNull(counters);
        Assert.Equal(0, counters.NeedsMe.UnansweredThreads);
    }

    [Fact]
    public void ChangesRequestedPrNotDoubleCountedInUnansweredThreads()
    {
        var json = """
        {
            "data": {
                "viewer": {
                    "login": "testuser",
                    "organizations": { "nodes": [] },
                    "pullRequests": {
                        "nodes": [
                            {
                                "number": 1,
                                "title": "PR with changes requested",
                                "isDraft": false,
                                "updatedAt": "2026-12-16T10:00:00Z",
                                "reviewDecision": "CHANGES_REQUESTED",
                                "repository": { "nameWithOwner": "testuser/repo1" },
                                "commits": { "nodes": [] },
                                "reviewThreads": {
                                    "nodes": [
                                        {
                                            "isResolved": false,
                                            "comments": { "nodes": [{ "viewerDidAuthor": false }] }
                                        }
                                    ]
                                }
                            }
                        ]
                    }
                },
                "toReviewMe": { "issueCount": 0 },
                "toReviewTeam": { "issueCount": 0 },
                "myPrsCount": { "issueCount": 0 },
                "needsMeChanges": { "issueCount": 1 },
                "ciFailed": { "issueCount": 0 },
                "search": {
                    "nodes": []
                }
            }
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var counters = GitHubMonitor.ParseCounters(doc.RootElement.GetProperty("data"), doc.RootElement, hasTeamsError: false);

        Assert.NotNull(counters);
        // CHANGES_REQUESTED PR should not contribute to unansweredThreads
        Assert.Equal(0, counters.NeedsMe.UnansweredThreads);
        Assert.Equal(1, counters.NeedsMe.ChangesRequested);
    }

    [Fact]
    public void MentionsCountedFromNotifications()
    {
        var json = """
        [
            {"reason":"mention","updated_at":"2026-12-16T12:00:00Z","repository":{"full_name":"me/app"},
             "subject":{"title":"Fix login","url":"https://api.github.com/repos/me/app/pulls/42","type":"PullRequest"}},
            {"reason":"team_mention","updated_at":"2026-12-16T11:00:00Z","repository":{"full_name":"org/lib"},
             "subject":{"title":"v2.0","url":"https://api.github.com/repos/org/lib/releases/123","type":"Release"}},
            {"reason":"review_requested","updated_at":"2026-12-16T10:00:00Z","repository":{"full_name":"org/lib"},
             "subject":{"title":"Crash on start","url":"https://api.github.com/repos/org/lib/issues/7","type":"Issue"}}
        ]
        """;

        using var doc = JsonDocument.Parse(json);
        var count = GitHubMonitor.CountMentions(doc.RootElement);

        Assert.Equal(2, count);
    }

    [Fact]
    public void MentionsNotCountedForOtherReasons()
    {
        var json = """
        [
            {"reason":"review_requested","updated_at":"2026-12-16T12:00:00Z","repository":{"full_name":"me/app"},
             "subject":{"title":"Fix login","url":"https://api.github.com/repos/me/app/pulls/42","type":"PullRequest"}},
            {"reason":"subscribed","updated_at":"2026-12-16T11:00:00Z","repository":{"full_name":"org/lib"},
             "subject":{"title":"v2.0","url":"https://api.github.com/repos/org/lib/releases/123","type":"Release"}},
            {"reason":"author","updated_at":"2026-12-16T10:00:00Z","repository":{"full_name":"org/lib"},
             "subject":{"title":"Crash on start","url":"https://api.github.com/repos/org/lib/issues/7","type":"Issue"}}
        ]
        """;

        using var doc = JsonDocument.Parse(json);
        var count = GitHubMonitor.CountMentions(doc.RootElement);

        Assert.Equal(0, count);
    }

    // Opt-in tests for counters (similar to notification opt-in tests)
    private static ConfigStore ConfigWithCounters(bool? countToReview, bool? countMyPrs, bool? countNeedsMe, bool? countCiFailed, bool? countMentions)
    {
        var dir = Directory.CreateTempSubdirectory("pb-ghcounters-").FullName;
        var path = Path.Combine(dir, "config.json");
        var options = new Dictionary<string, object>();
        if (countToReview is not null) options["countToReview"] = countToReview;
        if (countMyPrs is not null) options["countMyPrs"] = countMyPrs;
        if (countNeedsMe is not null) options["countNeedsMe"] = countNeedsMe;
        if (countCiFailed is not null) options["countCiFailed"] = countCiFailed;
        if (countMentions is not null) options["countMentions"] = countMentions;
        var configObj = new { 
            pages = new[] { 
                new { 
                    id = "p", 
                    title = "p", 
                    enabled = true,
                    widgets = new[] { new { id = "g", type = "github", x = 0, y = 0, w = 5, h = 6, options } } 
                } 
            } 
        };
        File.WriteAllText(path, JsonSerializer.Serialize(configObj));
        var store = new ConfigStore(path);
        // Force the config to be read so the file content is cached and we can safely delete the directory
        _ = store.Get();
        try { Directory.Delete(dir, recursive: true); }
        catch { }
        return store;
    }

    [Theory]
    [InlineData(null, null, null, null, null, false)]  // all default (off)
    [InlineData(false, false, false, false, false, false)]  // all explicitly off
    [InlineData(true, null, null, null, null, true)]  // countToReview on
    [InlineData(null, true, null, null, null, true)]  // countMyPrs on
    [InlineData(null, null, true, null, null, true)]  // countNeedsMe on
    [InlineData(null, null, null, true, null, true)]  // countCiFailed on
    [InlineData(null, null, null, null, true, true)]  // countMentions on
    public void CountersWantedOnlyWhenAnyCounterOptionIsOn(
        bool? countToReview, bool? countMyPrs, bool? countNeedsMe, bool? countCiFailed, bool? countMentions,
        bool countersWanted)
    {
        var gh = new GitHubMonitor(Microsoft.Extensions.Logging.Abstractions.NullLogger<GitHubMonitor>.Instance, 
            ConfigWithCounters(countToReview, countMyPrs, countNeedsMe, countCiFailed, countMentions));
        Assert.Equal(countersWanted, gh.CountersWanted);
    }

    [Fact]
    public void AllOptionsOffReturnsNullCountersInSnapshot()
    {
        var gh = new GitHubMonitor(Microsoft.Extensions.Logging.Abstractions.NullLogger<GitHubMonitor>.Instance, 
            ConfigWithCounters(null, null, null, null, null));
        typeof(GitHubMonitor).GetField("_snap", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(gh, new GhSnapshot("me", 3, [], [], 0, null)
                { Counters = new GhCounters { ToReview = new GhToReview(1, 2, true), MyPrs = 5, NeedsMe = new GhNeedsMe(1, 1), CiFailed = 0, Mentions = 0 } });
        var snap = gh.Snapshot();
        Assert.NotNull(snap);
        Assert.Null(snap.Counters);
    }

    [Fact]
    public void OneOptionOnReturnsCountersInSnapshot()
    {
        var gh = new GitHubMonitor(Microsoft.Extensions.Logging.Abstractions.NullLogger<GitHubMonitor>.Instance, 
            ConfigWithCounters(true, null, null, null, null));
        typeof(GitHubMonitor).GetField("_snap", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(gh, new GhSnapshot("me", 3, [], [], 0, null)
                { Counters = new GhCounters { ToReview = new GhToReview(1, 2, true), MyPrs = 5, NeedsMe = new GhNeedsMe(1, 1), CiFailed = 0, Mentions = 0 } });
        var snap = gh.Snapshot();
        Assert.NotNull(snap);
        Assert.NotNull(snap.Counters);
        Assert.Equal(1, snap.Counters.ToReview.Me);
    }

    // Test for CountersWantedBy with various config scenarios
    private static AgentConfig Load(string json)
    {
        var dir = Directory.CreateTempSubdirectory("pb-ghcounters-optin-").FullName;
        try
        {
            var path = Path.Combine(dir, "config.json");
            File.WriteAllText(path, json);
            return new ConfigStore(path).Get();
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Theory]
    [InlineData("""{"pages":[{"id":"h","enabled":true,"widgets":[]},{"id":"a","enabled":false,"widgets":[{"id":"g","type":"github","options":{"countToReview":true}}]}]}""", false)]
    [InlineData("""{"pages":[{"id":"a","enabled":true,"widgets":[{"id":"g","type":"github","options":{"countToReview":"yes"}}]}]}""", false)]
    [InlineData("""{"pages":[{"id":"a","enabled":true,"widgets":[{"id":"g","type":"github-stars","options":{"countToReview":true}}]}]}""", false)]
    [InlineData("""{"pages":[{"id":"a","enabled":true,"widgets":[{"id":"s","type":"stack","options":{"widgets":[{"id":"g","type":"github","enabled":false,"options":{"countToReview":true}}]}}]}]}""", false)]
    [InlineData("""{"pages":[{"id":"a","enabled":true,"widgets":[{"id":"s","type":"stack","options":{"widgets":[{"id":"g","type":"github","enabled":true,"options":{"countToReview":true}}]}}]}]}""", true)]
    [InlineData("""{"pages":[{"id":"a","enabled":true,"widgets":[{"id":"g","type":"github","options":{"countMyPrs":true}}]}]}""", true)]
    [InlineData("""{"pages":[{"id":"a","enabled":true,"widgets":[{"id":"g","type":"github","options":{"countNeedsMe":true,"countCiFailed":true}}]}]}""", true)]
    [InlineData("""{"pages":[{"id":"a","enabled":true,"widgets":[{"id":"g","type":"github","options":{"countMentions":true}}]}]}""", true)]
    public void OnlyAnEnabledGitHubWidgetWithAnyCounterOptionAsks(string json, bool wanted) =>
        Assert.Equal(wanted, GitHubMonitor.CountersWantedBy(Load(json)));

    [Fact]
    public void ParseCountersHandlesMissingFieldsGracefully()
    {
        // Minimal GraphQL response with missing optional fields
        var json = """
        {
            "data": {
                "viewer": {
                    "login": "testuser",
                    "pullRequests": {
                        "nodes": []
                    }
                },
                "toReviewMe": { "issueCount": 2 },
                "myPrsCount": { "issueCount": 3 },
                "search": {
                    "nodes": []
                }
            }
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var counters = GitHubMonitor.ParseCounters(doc.RootElement.GetProperty("data"), doc.RootElement, hasTeamsError: false);

        Assert.NotNull(counters);
        Assert.Equal(2, counters.ToReview.Me);
        Assert.Equal(0, counters.ToReview.Team);
        Assert.True(counters.ToReview.Available);
        Assert.Equal(3, counters.MyPrs);
        // A missing alias means "unavailable" (null), never 0 (maintainer review point 2)
        Assert.Null(counters.NeedsMe.ChangesRequested);
        Assert.Equal(0, counters.NeedsMe.UnansweredThreads);
        Assert.Null(counters.CiFailed);
    }

    [Fact]
    public void ParseCountersWithEmptyPullRequests()
    {
        var json = """
        {
            "data": {
                "viewer": {
                    "login": "testuser",
                    "organizations": { "nodes": [] },
                    "pullRequests": {
                        "nodes": []
                    }
                },
                "toReviewMe": { "issueCount": 0 },
                "toReviewTeam": { "issueCount": 0 },
                "myPrsCount": { "issueCount": 0 },
                "needsMeChanges": { "issueCount": 0 },
                "ciFailed": { "issueCount": 0 },
                "search": {
                    "nodes": []
                }
            }
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var counters = GitHubMonitor.ParseCounters(doc.RootElement.GetProperty("data"), doc.RootElement, hasTeamsError: false);

        Assert.NotNull(counters);
        Assert.Equal(0, counters.ToReview.Me);
        Assert.Equal(0, counters.ToReview.Team);
        Assert.Equal(0, counters.MyPrs);
        Assert.Equal(0, counters.NeedsMe.ChangesRequested);
        Assert.Equal(0, counters.NeedsMe.UnansweredThreads);
        Assert.Equal(0, counters.CiFailed);
    }

    // Tests for HasTeamsError (C3)
    [Fact]
    public void HasTeamsErrorReturnsTrueForViewerOrganizationsError()
    {
        var json = """
        {
            "data": {},
            "errors": [
                {"path": ["viewer", "organizations"]}
            ]
        }
        """;
        using var doc = JsonDocument.Parse(json);
        Assert.True(GitHubMonitor.HasTeamsError(doc.RootElement));
    }

    [Fact]
    public void HasTeamsErrorReturnsTrueForViewerTeamsError()
    {
        var json = """
        {
            "data": {},
            "errors": [
                {"path": ["viewer", "teams"]}
            ]
        }
        """;
        using var doc = JsonDocument.Parse(json);
        Assert.True(GitHubMonitor.HasTeamsError(doc.RootElement));
    }

    [Fact]
    public void HasTeamsErrorReturnsFalseForOtherErrors()
    {
        var json = """
        {
            "data": {},
            "errors": [
                {"path": ["toReviewMe"]}
            ]
        }
        """;
        using var doc = JsonDocument.Parse(json);
        Assert.False(GitHubMonitor.HasTeamsError(doc.RootElement));
    }

    [Fact]
    public void HasTeamsErrorReturnsFalseWhenNoErrors()
    {
        var json = """
        {
            "data": {}
        }
        """;
        using var doc = JsonDocument.Parse(json);
        Assert.False(GitHubMonitor.HasTeamsError(doc.RootElement));
    }

    // Tests for TryParseJsonWithData (round-2 finding: {"data": null, "errors": […]} from gh exit 1 must NOT be usable)
    [Fact]
    public void TryParseJsonWithDataAcceptsRealPayload()
    {
        var json = """
        {
            "data": { "viewer": { "login": "testuser" } }
        }
        """;
        Assert.True(GitHubMonitor.TryParseJsonWithData(json, out var doc, out _));
        doc.Dispose();
    }

    [Fact]
    public void TryParseJsonWithDataRejectsNullData()
    {
        var json = """
        {
            "data": null,
            "errors": [ {"message": "Field 'organizations' doesn't exist"} ]
        }
        """;
        Assert.False(GitHubMonitor.TryParseJsonWithData(json, out var doc, out _));
        doc?.Dispose();
    }

    [Fact]
    public void TryParseJsonWithDataRejectsMissingViewer()
    {
        var json = """
        {
            "data": { "toReviewMe": { "issueCount": 3 } }
        }
        """;
        Assert.False(GitHubMonitor.TryParseJsonWithData(json, out var doc, out _));
        doc?.Dispose();
    }

    [Fact]
    public void TryParseJsonWithDataRejectsNonJson()
    {
        Assert.False(GitHubMonitor.TryParseJsonWithData("not json at all", out var doc, out _));
        doc?.Dispose();
    }

    [Fact]
    public void MultipleUnresolvedThreadsOnSamePrCountedOnce()
    {
        var json = """
        {
            "data": {
                "viewer": {
                    "login": "testuser",
                    "organizations": { "nodes": [] },
                    "pullRequests": {
                        "nodes": [
                            {
                                "number": 1,
                                "title": "PR with multiple unresolved threads",
                                "isDraft": false,
                                "updatedAt": "2026-12-16T10:00:00Z",
                                "reviewDecision": null,
                                "repository": { "nameWithOwner": "testuser/repo1" },
                                "commits": { "nodes": [] },
                                "reviewThreads": {
                                    "nodes": [
                                        {
                                            "isResolved": false,
                                            "comments": { "nodes": [{ "viewerDidAuthor": false }] }
                                        },
                                        {
                                            "isResolved": false,
                                            "comments": { "nodes": [{ "viewerDidAuthor": false }] }
                                        },
                                        {
                                            "isResolved": false,
                                            "comments": { "nodes": [{ "viewerDidAuthor": false }] }
                                        }
                                    ]
                                }
                            }
                        ]
                    }
                },
                "toReviewMe": { "issueCount": 0 },
                "toReviewTeam": { "issueCount": 0 },
                "myPrsCount": { "issueCount": 0 },
                "needsMeChanges": { "issueCount": 0 },
                "ciFailed": { "issueCount": 0 },
                "search": {
                    "nodes": []
                }
            }
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var counters = GitHubMonitor.ParseCounters(doc.RootElement.GetProperty("data"), doc.RootElement, hasTeamsError: false);

        // Multiple unresolved threads on the same PR should count as 1 (per-PR, not per-thread)
        Assert.NotNull(counters);
        Assert.Equal(1, counters.NeedsMe.UnansweredThreads);
    }

    // Tests for BuildQuery and ParseTeams
    [Fact]
    public void BuildQueryWithTeamsContainsTeamReviewRequestedQualifiers()
    {
        var teams = new List<string> { "org1/team1", "org2/team2" };
        var query = GitHubMonitor.BuildQuery(teams);

        // Check that the query contains the team qualifiers with OR
        Assert.Contains("team-review-requested:org1/team1", query);
        Assert.Contains("team-review-requested:org2/team2", query);
        Assert.Contains("OR", query);
        // Check that it uses issueCount
        Assert.Contains("issueCount", query);
        // Check that it does NOT contain the invalid @me for team review
        Assert.DoesNotContain("team-review-requested:@me", query);
        // Check that it does NOT contain totalCount
        Assert.DoesNotContain("totalCount", query);
    }

    [Fact]
    public void BuildQueryWithEmptyTeamsOmitsToReviewTeamAlias()
    {
        var query = GitHubMonitor.BuildQuery([]);

        // When there are no teams, the toReviewTeam alias should not be present
        Assert.DoesNotContain("toReviewTeam:", query);
        // But toReviewMe should still be there
        Assert.Contains("toReviewMe:", query);
    }

    [Fact]
    public void BuildQueryWithSingleTeam()
    {
        var teams = new List<string> { "myorg/myteam" };
        var query = GitHubMonitor.BuildQuery(teams);

        Assert.Contains("team-review-requested:myorg/myteam", query);
        // Should not have OR when there's only one team
        Assert.DoesNotContain(" OR ", query);
    }

    [Fact]
    public void ParseTeamsReturnsOrgTeamStrings()
    {
        var json = """
        {
            "login": "testuser",
            "organizations": {
                "nodes": [
                    {
                        "login": "org1",
                        "teams": {
                            "nodes": [{ "slug": "team1" }, { "slug": "team2" }]
                        }
                    },
                    {
                        "login": "org2",
                        "teams": {
                            "nodes": [{ "slug": "team3" }]
                        }
                    }
                ]
            }
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var teams = GitHubMonitor.ParseTeams(doc.RootElement);

        Assert.NotNull(teams);
        Assert.Equal(3, teams.Count);
        Assert.Contains("org1/team1", teams);
        Assert.Contains("org1/team2", teams);
        Assert.Contains("org2/team3", teams);
    }

    [Fact]
    public void ParseTeamsReturnsNullOnMissingOrganizations()
    {
        var json = """
        {
            "login": "testuser"
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var teams = GitHubMonitor.ParseTeams(doc.RootElement);

        Assert.Null(teams);
    }

    [Fact]
    public void ParseTeamsHandlesEmptyOrganizations()
    {
        var json = """
        {
            "login": "testuser",
            "organizations": { "nodes": [] }
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var teams = GitHubMonitor.ParseTeams(doc.RootElement);

        Assert.NotNull(teams);
        Assert.Empty(teams);
    }

    [Fact]
    public void ParseTeamsHandlesMissingTeams()
    {
        var json = """
        {
            "login": "testuser",
            "organizations": {
                "nodes": [
                    { "login": "org1" }
                ]
            }
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var teams = GitHubMonitor.ParseTeams(doc.RootElement);

        Assert.NotNull(teams);
        Assert.Empty(teams);
    }

    [Fact]
    public void BuildQueryEscapesNothingForSafeSlugs()
    {
        // Team slugs with valid characters should not be escaped/quoted
        var teams = new List<string> { "my-org/my-team_123" };
        var query = GitHubMonitor.BuildQuery(teams);

        // Should contain the team exactly as provided
        Assert.Contains("team-review-requested:my-org/my-team_123", query);
    }

    [Fact]
    public void BuildQueryWithUnsafeSlugsAreFilteredOut()
    {
        // Slugs with spaces or special chars should be filtered out
        var teams = new List<string> { "org/team", "org/bad team", "org/team;drop table" };
        var query = GitHubMonitor.BuildQuery(teams);

        // Only the safe slug should be in the query
        Assert.Contains("team-review-requested:org/team", query);
        Assert.DoesNotContain("bad team", query);
        Assert.DoesNotContain(";drop", query);
    }

    // --- Review fixes on PR #1890 (maintainer points) ---

    [Fact]
    public void HasTeamsErrorIgnoresNumericPathIndexes()
    {
        // GitHub error paths hold list positions as numbers: ["viewer","organizations","nodes",0,"teams"]
        var json = """
        {
            "data": {},
            "errors": [
                {"path": ["viewer", "organizations", "nodes", 0, "teams"], "message": "FORBIDDEN"}
            ]
        }
        """;
        using var doc = JsonDocument.Parse(json);
        Assert.True(GitHubMonitor.HasTeamsError(doc.RootElement)); // must not throw on the numeric 0
    }

    [Fact]
    public void ParseCountersErroredAliasIsNullNotZero()
    {
        var json = """
        {
            "data": {
                "toReviewMe": { "issueCount": 2 },
                "myPrsCount": { "issueCount": 3 },
                "ciFailed": null
            },
            "errors": [
                {"path": ["ciFailed"], "message": "rate limited"}
            ]
        }
        """;
        using var doc = JsonDocument.Parse(json);
        var counters = GitHubMonitor.ParseCounters(doc.RootElement.GetProperty("data"), doc.RootElement, hasTeamsError: false);
        Assert.NotNull(counters);
        Assert.Null(counters.CiFailed);          // errored alias → unavailable
        Assert.Equal(2, counters.ToReview.Me);     // others intact
        Assert.Equal(3, counters.MyPrs);
    }

    [Fact]
    public void ToReviewUnavailableWhenTeamsUnknownOrCapped()
    {
        var json = """
        {
            "data": {
                "toReviewMe": { "issueCount": 2 },
                "toReviewTeam": { "issueCount": 1 }
            }
        }
        """;
        using var doc = JsonDocument.Parse(json);
        var data = doc.RootElement.GetProperty("data");
        Assert.False(GitHubMonitor.ParseCounters(data, doc.RootElement, hasTeamsError: false, teamsKnown: false).ToReview.Available);
        Assert.False(GitHubMonitor.ParseCounters(data, doc.RootElement, hasTeamsError: false, teamsKnown: true, teamsCapped: true).ToReview.Available);
        Assert.True(GitHubMonitor.ParseCounters(data, doc.RootElement, hasTeamsError: false, teamsKnown: true, teamsCapped: false).ToReview.Available);
    }

    [Fact]
    public void ZeroTeamsIsAKnownAnswerNotUnknown()
    {
        // organizations present but empty + teamsKnown=true → To review available with team 0 (review point 2)
        var json = """
        {
            "data": {
                "viewer": { "login": "u", "organizations": { "nodes": [] }, "pullRequests": { "nodes": [] } },
                "toReviewMe": { "issueCount": 2 }
            }
        }
        """;
        using var doc = JsonDocument.Parse(json);
        var c = GitHubMonitor.ParseCounters(doc.RootElement.GetProperty("data"), doc.RootElement, hasTeamsError: false, teamsKnown: true);
        Assert.NotNull(c);
        Assert.True(c.ToReview.Available);
        Assert.Equal(2, c.ToReview.Me);
        Assert.Equal(0, c.ToReview.Team);
    }

    [Fact]
    public void CacheTeamsDiscardsUnfilteredFirstPollAndLearnsLogin()
    {
        var gh = new GitHubMonitor(Microsoft.Extensions.Logging.Abstractions.NullLogger<GitHubMonitor>.Instance);
        var teamsJson = """
        {"viewer": {"login": "octocat", "organizations": {"nodes": [{"login": "org1", "teams": {"nodes": [{"slug": "team1"}]}}]}}}
        """;
        using var doc = JsonDocument.Parse(teamsJson);
        var data = doc.RootElement; // ParseTeams accepts the viewer element directly
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var teamsField = typeof(GitHubMonitor).GetField("_teams", flags)!;
        var knownField = typeof(GitHubMonitor).GetField("_teamsKnown", flags)!;
        var loginField = typeof(GitHubMonitor).GetField("_lastViewerLogin", flags)!;
        // first poll: login unknown → the unfiltered team result must NOT be cached, but the login is learned
        gh.CacheTeams(data, "octocat", loginKnown: false);
        Assert.Equal("octocat", loginField.GetValue(gh));
        Assert.False((bool)knownField.GetValue(gh)!);
        Assert.Empty((IReadOnlyList<string>)teamsField.GetValue(gh)!);
        // second poll: login known → filtered result is cached
        gh.CacheTeams(data, "octocat", loginKnown: true);
        Assert.True((bool)knownField.GetValue(gh)!);
        Assert.Equal(new[] { "org1/team1" }, (IReadOnlyList<string>)teamsField.GetValue(gh)!);
    }

    [Fact]
    public void CacheTeamsEmptyOrgListIsAKnownAnswer()
    {
        var gh = new GitHubMonitor(Microsoft.Extensions.Logging.Abstractions.NullLogger<GitHubMonitor>.Instance);
        var json = """{"viewer": {"login": "octocat", "organizations": {"nodes": []}}}""";
        using var doc = JsonDocument.Parse(json);
        gh.CacheTeams(doc.RootElement, "octocat", loginKnown: false); // learns the login
        gh.CacheTeams(doc.RootElement, "octocat", loginKnown: true);  // zero teams = known
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        Assert.True((bool)typeof(GitHubMonitor).GetField("_teamsKnown", flags)!.GetValue(gh)!);
        Assert.Empty((IReadOnlyList<string>)typeof(GitHubMonitor).GetField("_teams", flags)!.GetValue(gh)!);
    }

    [Fact]
    public void BuildQueryKeepsSearchesInsideTheOperation()
    {
        // Regression: the first raw string must NOT close `query {` — the search aliases are appended after it
        // and the final raw string closes the operation. Unbalanced braces made GitHub reject the whole query.
        foreach (var teams in new[] { (IReadOnlyList<string>)[], new List<string> { "org1/team1" } })
        {
            var query = GitHubMonitor.BuildQuery(teams, "octocat");
            Assert.Equal(query.Count(c => c == '{'), query.Count(c => c == '}'));
            Assert.True(query.IndexOf("toReviewMe:") < query.LastIndexOf('}'));
            Assert.True(query.TrimEnd().EndsWith("}"));
        }
    }

    [Fact]
    public void BuildQueryMeCounterUsesUserReviewRequested()
    {
        var query = GitHubMonitor.BuildQuery([]);
        // the "me" counter must not double-count team requests: user-review-requested excludes them
        Assert.Contains("toReviewMe: search(query: \"is:pr is:open archived:false user-review-requested:@me\"", query);
        // the displayed PR list keeps the wider review-requested:@me
        Assert.Contains("search(query: \"is:pr is:open archived:false review-requested:@me\", type: ISSUE, first: 8)", query);
    }

    [Fact]
    public void BuildQueryRestrictsTeamsToViewerMemberships()
    {
        Assert.Contains("teams(first: 100, userLogins: [\"octocat\"])", GitHubMonitor.BuildQuery([], "octocat"));
        // an invalid login must never reach the query text
        Assert.DoesNotContain("userLogins", GitHubMonitor.BuildQuery([], "bad login\";drop"));
        Assert.Contains("teams(first: 100)", GitHubMonitor.BuildQuery([], null));
    }

    [Fact]
    public void SnapshotSerializationOmitsCountersWhenNull()
    {
        var opts = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var snap = new GhSnapshot("me", 3, [], [], 0, null); // Counters = null
        var json = JsonSerializer.Serialize(snap, opts);
        Assert.DoesNotContain("counters", json); // all-off payload is exactly today's
        var withCounters = snap with { Counters = new GhCounters { MyPrs = 4 } };
        var json2 = JsonSerializer.Serialize(withCounters, opts);
        Assert.Contains("\"counters\"", json2);
        Assert.Contains("\"myPrs\":4", json2);
    }

    [Fact]
    public async Task FetchFallsBackToBaseQueryWhenExtendedQueryFails()
    {
        var baseResponse = """
        {"data": {"viewer": {"login": "testuser", "pullRequests": {"nodes": []}}, "search": {"nodes": []}}}
        """;
        var queries = new List<string>();
        var gh = new GitHubMonitor(Microsoft.Extensions.Logging.Abstractions.NullLogger<GitHubMonitor>.Instance);
        gh.GhRunner = (args, ct) =>
        {
            if (args[0] == "api" && args[1] == "graphql")
            {
                queries.Add(args[3].Substring("query=".Length));
                if (queries.Count == 1) throw new GhProcessException("not json", "gh: boom"); // extended query: transport-level failure
                return Task.FromResult(baseResponse); // base query
            }
            return Task.FromResult("[]"); // notifications
        };
        var snap = await gh.Fetch(withNotes: false, withCounters: true, CancellationToken.None);
        Assert.Equal(2, queries.Count);                    // extended then fallback
        Assert.Contains("issueCount", queries[0]);
        Assert.DoesNotContain("issueCount", queries[1]);     // fallback is the plain base query
        Assert.Null(snap.Counters);                         // never zeros after a fallback
        Assert.Equal("testuser", snap.User);
    }

    [Fact]
    public async Task FetchWithCountersOffUsesBaseQueryVerbatim()
    {
        var baseResponse = """
        {"data": {"viewer": {"login": "testuser", "pullRequests": {"nodes": []}}, "search": {"nodes": []}}}
        """;
        string? captured = null;
        var gh = new GitHubMonitor(Microsoft.Extensions.Logging.Abstractions.NullLogger<GitHubMonitor>.Instance);
        gh.GhRunner = (args, ct) =>
        {
            if (args[0] == "api" && args[1] == "graphql") captured = args[3].Substring("query=".Length);
            return Task.FromResult(args[1] == "graphql" ? baseResponse : "[]");
        };
        var snap = await gh.Fetch(withNotes: false, withCounters: false, CancellationToken.None);
        Assert.NotNull(captured);
        Assert.DoesNotContain("issueCount", captured);    // counters off → query text unchanged
        Assert.DoesNotContain("organizations", captured);
        Assert.Null(snap.Counters);
    }
}
