using System.Net;

namespace Chronicle.Plugin.Trakt.Tests;

/// <summary>
/// A list Trakt stops serving partway must fail, not come back short: Chronicle records a sync as done when the lists come
/// back, and every later sync asks only for newer history, so a short list lost the missing pages for good.
/// </summary>
public class PartialListTests
{
    private sealed class Pages(Func<int, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            var page = int.Parse(System.Web.HttpUtility.ParseQueryString(request.RequestUri!.Query)["page"] ?? "1");
            return Task.FromResult(answer(page));
        }
    }

    private static HttpResponseMessage Page(string json, int pageCount)
    {
        var r = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
        r.Headers.Add("X-Pagination-Page-Count", pageCount.ToString());
        return r;
    }

    private static TraktClient Client(HttpMessageHandler handler)
    {
        var limiter = new TraktRateLimiterTests.Fake().Limiter;
        var client = new TraktClient("id", "secret", new HttpClient(handler) { BaseAddress = new Uri("https://api.trakt.tv") }, limiter);
        client.SetTokens("access", "refresh", DateTimeOffset.UtcNow.AddDays(30).ToUnixTimeSeconds());
        return client;
    }

    [Fact]
    public async Task AHistoryPageThatFails_FailsTheWholeHistory()
    {
        var handler = new Pages(page => page == 1
            ? Page("""[{"id":1,"watched_at":"2026-01-01T00:00:00Z","type":"movie"}]""", pageCount: 3)
            : new HttpResponseMessage(HttpStatusCode.BadGateway));

        await Assert.ThrowsAsync<HttpRequestException>(() => Client(handler).GetWatchHistoryAsync(null, CancellationToken.None));
    }

    [Fact]
    public async Task AWatchlistPageThatFails_FailsTheWholeWatchlist()
    {
        var handler = new Pages(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        await Assert.ThrowsAsync<HttpRequestException>(() => Client(handler).GetWatchlistAsync(CancellationToken.None));
    }

    [Fact]
    public async Task AllPagesAnswered_ReturnsEveryPage()
    {
        var handler = new Pages(page => Page($$"""[{"id":{{page}},"watched_at":"2026-01-01T00:00:00Z","type":"movie"}]""", pageCount: 2));

        var history = await Client(handler).GetWatchHistoryAsync(null, CancellationToken.None);

        Assert.Equal(2, history.Count);
    }
}
