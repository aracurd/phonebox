using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace PhoneBox.Agent.Tests;

public class KeyedQuotaReaderTests
{
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage>? respond = null) : HttpMessageHandler
    {
        public List<string> Urls { get; } = [];
        public List<string?> Keys { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Urls.Add(request.RequestUri!.AbsoluteUri);
            Keys.Add(request.Headers.Authorization?.Parameter);
            return Task.FromResult(respond?.Invoke(request) ?? new HttpResponseMessage(HttpStatusCode.Unauthorized));
        }
    }

    [Fact]
    public async Task AKeyRefusedByOneSiteIsStillTriedAtTheOtherOne()
    {
        var handler = new Handler();
        var http = new HttpClient(handler);
        var site = "https://a.example/usage";
        var spec = new KeyedQuotaSpec
        {
            Id = "x", Name = "X", DefaultPlan = "Plan", NoKeyMessage = "no key",
            Url = () => site, HealthyMs = 180_000, Parse = (_, _) => null,
        };
        var reader = new KeyedQuotaReader(spec, () => http, () => "key-1", () => true, NullLogger.Instance);

        await reader.TickAsync(1_000_000, default);
        // a minute later the same key at the same site is held back (the refusal window), not sent again
        await reader.TickAsync(1_061_000, default);
        Assert.Equal(["https://a.example/usage"], handler.Urls);

        // the other site is another address: the refusal of the first one does not stand in for it
        site = "https://b.example/usage";
        await reader.TickAsync(1_122_000, default);
        Assert.Equal(["https://a.example/usage", "https://b.example/usage"], handler.Urls);
        Assert.Contains("did not accept", reader.Current!.Error);
    }

    [Fact]
    public async Task HidingAndShowingRestoresTheLastReadingBeforeTheNextCheck()
    {
        var shown = true;
        var handler = new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") });
        var http = new HttpClient(handler);
        var spec = new KeyedQuotaSpec
        {
            Id = "x", Name = "X", DefaultPlan = "Plan", NoKeyMessage = "no key",
            Url = () => "https://a.example/usage", HealthyMs = 180_000,
            Parse = (_, _) => new KeyedReading([new QuotaLimit("Session", 25, null, 18_000, "normal")], "Pro", null),
        };
        var reader = new KeyedQuotaReader(spec, () => http, () => "key-1", () => shown, NullLogger.Instance);

        await reader.TickAsync(1_000_000, default);
        var reading = reader.Current;
        Assert.NotNull(reading);
        Assert.Single(handler.Urls);

        shown = false;
        await reader.TickAsync(1_060_000, default);
        Assert.Null(reader.Current);
        Assert.Single(handler.Urls);

        shown = true;
        await reader.TickAsync(1_120_000, default);
        Assert.Same(reading, reader.Current);
        Assert.Single(handler.Urls);

        await reader.TickAsync(1_180_000, default);
        Assert.Equal(2, handler.Urls.Count);
        Assert.Equal(1_180_000, reader.Current!.UpdatedAt);
    }

    [Fact]
    public async Task HidingAndShowingRestoresAnErrorCardWithItsLastLimits()
    {
        var shown = true;
        var status = HttpStatusCode.OK;
        var handler = new Handler(_ => new HttpResponseMessage(status) { Content = new StringContent("{}") });
        var http = new HttpClient(handler);
        var spec = new KeyedQuotaSpec
        {
            Id = "x", Name = "X", DefaultPlan = "Plan", NoKeyMessage = "no key",
            Url = () => "https://a.example/usage", HealthyMs = 180_000,
            Parse = (_, _) => new KeyedReading([new QuotaLimit("Session", 40, null, 18_000, "normal")], "Pro", null),
        };
        var reader = new KeyedQuotaReader(spec, () => http, () => "key-1", () => shown, NullLogger.Instance);

        await reader.TickAsync(1_000_000, default);
        status = HttpStatusCode.InternalServerError;
        await reader.TickAsync(1_180_000, default);
        var errorCard = reader.Current;
        Assert.NotNull(errorCard);
        Assert.Contains("500", errorCard.Error);
        Assert.Equal(40, Assert.Single(errorCard.Limits).Percent);

        shown = false;
        await reader.TickAsync(1_200_000, default);
        Assert.Null(reader.Current);

        shown = true;
        await reader.TickAsync(1_210_000, default);
        Assert.Same(errorCard, reader.Current);
        Assert.Contains("500", reader.Current!.Error);
        Assert.Equal(40, Assert.Single(reader.Current.Limits).Percent);
        Assert.Equal(2, handler.Urls.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACardOfAKeyOrAddressChangedWhileHiddenIsNotPutBack(bool changeKey)
    {
        var shown = true;
        var key = "key-1";
        var site = "https://a.example/usage";
        // the reply names the key and the address it was asked with, so each card shows which one it was read with
        var handler = new Handler(r => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(r.Headers.Authorization!.Parameter + "|" + r.RequestUri!.AbsoluteUri),
        });
        var http = new HttpClient(handler);
        var spec = new KeyedQuotaSpec
        {
            Id = "x", Name = "X", DefaultPlan = "Plan", NoKeyMessage = "no key",
            Url = () => site, HealthyMs = 180_000,
            Parse = (body, _) => new KeyedReading([new QuotaLimit("Session", body == "key-1|https://a.example/usage" ? 25 : 70, null, 18_000, "normal")], "Pro", null),
        };
        var reader = new KeyedQuotaReader(spec, () => http, () => key, () => shown, NullLogger.Instance);

        await reader.TickAsync(1_000_000, default);
        Assert.Equal(25, Assert.Single(reader.Current!.Limits).Percent);

        shown = false;
        await reader.TickAsync(1_060_000, default);
        if (changeKey) key = "key-2";
        else site = "https://b.example/usage";

        // shown again before the next check: the card of the old key (or address) is not put back under the new one
        shown = true;
        await reader.TickAsync(1_120_000, default);
        Assert.Null(reader.Current);
        Assert.Single(handler.Urls);

        // the next check fills it with the new key (or address)
        await reader.TickAsync(1_180_000, default);
        Assert.Equal(2, handler.Urls.Count);
        Assert.Equal(70, Assert.Single(reader.Current!.Limits).Percent);

        // and that card comes back after another hide and show, as it was read with the key that is still set
        shown = false;
        await reader.TickAsync(1_200_000, default);
        shown = true;
        await reader.TickAsync(1_210_000, default);
        Assert.Equal(70, Assert.Single(reader.Current!.Limits).Percent);
        Assert.Equal(2, handler.Urls.Count);
    }

    [Fact]
    public async Task ANoKeyCardIsNotPutBackOnceAKeyWasSetWhileHidden()
    {
        var shown = true;
        string? key = null;
        var handler = new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") });
        var http = new HttpClient(handler);
        var spec = new KeyedQuotaSpec
        {
            Id = "x", Name = "X", DefaultPlan = "Plan", NoKeyMessage = "no key",
            Url = () => "https://a.example/usage", HealthyMs = 180_000,
            Parse = (_, _) => new KeyedReading([new QuotaLimit("Session", 25, null, 18_000, "normal")], "Pro", null),
        };
        var reader = new KeyedQuotaReader(spec, () => http, () => key, () => shown, NullLogger.Instance);

        await reader.TickAsync(1_000_000, default);
        Assert.Equal("no key", reader.Current!.Error);

        // hidden and shown again with still no key: the no-key card comes back
        shown = false;
        await reader.TickAsync(1_010_000, default);
        shown = true;
        await reader.TickAsync(1_020_000, default);
        Assert.Equal("no key", reader.Current!.Error);

        // a key set while hidden: the no-key card is not put back, and the next check reads the key
        shown = false;
        await reader.TickAsync(1_030_000, default);
        key = "key-1";
        shown = true;
        await reader.TickAsync(1_040_000, default);
        Assert.Null(reader.Current);
        Assert.Empty(handler.Urls);

        await reader.TickAsync(1_060_000, default);
        Assert.Null(reader.Current!.Error);
        Assert.Single(handler.Urls);
    }

    [Fact]
    public async Task ARefusedKeyIsHeldBackAcrossAnotherRefusedKeyUntilItsThirtyMinutesPass()
    {
        var key = "key-1";
        var handler = new Handler();
        var http = new HttpClient(handler);
        var spec = new KeyedQuotaSpec
        {
            Id = "x", Name = "X", DefaultPlan = "Plan", NoKeyMessage = "no key",
            Url = () => "https://a.example/usage", HealthyMs = 180_000, Parse = (_, _) => null,
        };
        var reader = new KeyedQuotaReader(spec, () => http, () => key, () => true, NullLogger.Instance);

        await reader.TickAsync(1_000_000, default);
        key = "key-2";
        await reader.TickAsync(1_061_000, default);
        key = "key-1";
        await reader.TickAsync(1_122_000, default);

        Assert.Equal(["key-1", "key-2"], handler.Keys);
        Assert.Contains("did not accept", reader.Current!.Error);

        await reader.TickAsync(2_800_000, default);
        Assert.Equal(["key-1", "key-2", "key-1"], handler.Keys);
    }

    [Fact]
    public async Task ExpiredRefusalRecordsArePruned()
    {
        var key = "key-1";
        var status = HttpStatusCode.Unauthorized;
        var handler = new Handler(_ => new HttpResponseMessage(status) { Content = new StringContent("{}") });
        var http = new HttpClient(handler);
        var spec = new KeyedQuotaSpec
        {
            Id = "x", Name = "X", DefaultPlan = "Plan", NoKeyMessage = "no key",
            Url = () => "https://a.example/usage", HealthyMs = 180_000,
            Parse = (_, _) => new KeyedReading([], "Pro", null),
        };
        var reader = new KeyedQuotaReader(spec, () => http, () => key, () => true, NullLogger.Instance);

        await reader.TickAsync(1_000_000, default);
        Assert.Equal(1, reader.RefusalCount);

        key = "key-2";
        await reader.TickAsync(1_061_000, default);
        Assert.Equal(2, reader.RefusalCount);

        // At 2_800_000 key-1's 30 minutes have passed while key-2's have not.
        key = "key-3";
        status = HttpStatusCode.OK;
        await reader.TickAsync(2_800_000, default);
        Assert.Equal(1, reader.RefusalCount);

        // After the healthy interval both records are over 30 minutes old.
        await reader.TickAsync(2_980_000, default);
        Assert.Equal(0, reader.RefusalCount);
    }
}
