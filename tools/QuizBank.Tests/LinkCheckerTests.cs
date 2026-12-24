using System.Net;
using QuizBank.Links;

namespace QuizBank.Tests;

/// <summary>The link checker against a fake HTTP handler: no network, no waiting.</summary>
public sealed class LinkCheckerTests : IDisposable
{
    private const string SampleUrl = "https://learn.microsoft.com/dotnet/api/system.string.intern?view=net-10.0";
    private const string Page = """
        <html><head><meta name="description"></head><body><h2 id="remarks">Remarks</h2><a name='legacy'></a>
        <h3 id=bare>x</h3><div data-id="overview" data-bi-name="examples"><input name="search"></div></body></html>
        """;

    private readonly TestRepo _repo = new();
    private readonly List<TimeSpan> _delays = [];

    // The waits other than the gap between two requests to one site.
    private IEnumerable<TimeSpan> RetryWaits => _delays.Where(delay => delay != PageFetcher.RequestGap);

    public void Dispose() => _repo.Dispose();

    [Fact]
    public async Task Working_links_pass()
    {
        var handler = new FakeHandler(_ => Html(Page));

        var report = await CheckAsync(handler);

        Assert.Empty(report.Errors);
        Assert.Equal((1, 1), (report.Links, report.Questions));
        Assert.Equal([SampleUrl], handler.Requests);
    }

    [Fact]
    public async Task Missing_page_fails_at_once()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));

        var report = await CheckAsync(handler);

        Assert.Equal(
            $"{TestRepo.QuestionPath}:{_repo.LineOf(TestRepo.QuestionPath, "url:")}:10: '{SampleUrl}' returned HTTP 404 Not Found.",
            Assert.Single(report.Errors).ToString());
        Assert.Single(handler.Requests);
        Assert.Empty(_delays);
    }

    [Theory]
    [InlineData("remarks")]
    [InlineData("legacy")]
    [InlineData("bare")]
    public Task Anchors_match_ids_and_names(string anchor) => AssertAnchorAsync(anchor, found: true);

    [Fact]
    public async Task Missing_anchor_is_reported()
    {
        _repo.Replace(TestRepo.QuestionPath, SampleUrl, SampleUrl + "#examples");

        var report = await CheckAsync(new FakeHandler(_ => Html(Page)));

        Assert.Equal(
            $"Anchor '#examples' is not on '{SampleUrl}'; link to a section id that exists on the page.",
            Assert.Single(report.Errors).Message);
    }

    [Theory]
    [InlineData("remarks:~:text=Remarks", true)]
    [InlineData("examples:~:text=Remarks", false)]
    public Task Text_to_highlight_after_an_anchor_is_not_part_of_it(string anchor, bool found) => AssertAnchorAsync(anchor, found);

    [Fact]
    public Task Anchors_are_case_sensitive() => AssertAnchorAsync("Remarks", found: false);

    [Theory]
    [InlineData("description")]
    [InlineData("overview")]
    [InlineData("examples")]
    [InlineData("search")]
    public Task Other_names_and_data_ids_are_not_anchors(string anchor) => AssertAnchorAsync(anchor, found: false);

    [Fact]
    public async Task Redirect_to_another_view_fails()
    {
        // Learn sends a page that doesn't exist in the pinned version to one that does.
        const string fallback = "https://learn.microsoft.com/dotnet/api/system.string.intern?view=netframework-4.8.1&viewFallbackFrom=net-10.0";
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(Page),
            RequestMessage = new HttpRequestMessage(HttpMethod.Get, fallback),
        });

        var report = await CheckAsync(handler);

        Assert.Equal(
            $"'{SampleUrl}' redirects to '{fallback}', so the page doesn't exist in view 'net-10.0'; cite a page that does.",
            Assert.Single(report.Errors).Message);
    }

    [Fact]
    public async Task Redirect_within_the_view_passes()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(Page),
            RequestMessage = new HttpRequestMessage(HttpMethod.Get, SampleUrl.Replace("/dotnet/", "/en-us/dotnet/")),
        });

        var report = await CheckAsync(handler);

        Assert.Empty(report.Errors);
    }

    [Fact]
    public async Task Transient_errors_are_retried_with_backoff()
    {
        var responses = new Queue<HttpResponseMessage>(
            [new(HttpStatusCode.ServiceUnavailable), new(HttpStatusCode.TooManyRequests), Html(Page)]);
        var handler = new FakeHandler(_ => responses.Dequeue());

        var report = await CheckAsync(handler);

        Assert.Empty(report.Errors);
        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal([TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)], RetryWaits);
    }

    [Fact]
    public async Task Retry_after_is_honoured_up_to_a_minute()
    {
        var first = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        first.Headers.RetryAfter = new(TimeSpan.FromSeconds(7));
        var second = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        second.Headers.RetryAfter = new(TimeSpan.FromMinutes(10));
        var responses = new Queue<HttpResponseMessage>([first, second, Html(Page)]);

        var report = await CheckAsync(new FakeHandler(_ => responses.Dequeue()));

        Assert.Empty(report.Errors);
        Assert.Equal([TimeSpan.FromSeconds(7), TimeSpan.FromMinutes(1)], RetryWaits);
    }

    [Fact]
    public async Task Retry_after_can_be_a_date()
    {
        var first = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        first.Headers.RetryAfter = new(DateTimeOffset.UtcNow.AddHours(1));
        var second = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        second.Headers.RetryAfter = new(DateTimeOffset.UtcNow.AddHours(-1));
        var responses = new Queue<HttpResponseMessage>([first, second, Html(Page)]);

        var report = await CheckAsync(new FakeHandler(_ => responses.Dequeue()));

        Assert.Empty(report.Errors);
        Assert.Equal([TimeSpan.FromMinutes(1), TimeSpan.Zero], RetryWaits);
    }

    [Fact]
    public async Task Persistent_server_errors_fail_after_three_attempts()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        var report = await CheckAsync(handler);

        Assert.Equal($"'{SampleUrl}' failed 3 times; the last attempt got HTTP 500 Internal Server Error.", Assert.Single(report.Errors).Message);
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task Requests_to_one_site_are_spaced_out()
    {
        const string secondUrl = "https://learn.microsoft.com/dotnet/api/system.string.concat?view=net-10.0";
        const string otherSiteUrl = "https://www.postgresql.org/docs/16/sql-select.html";
        AddSource(secondUrl);
        AddSource(otherSiteUrl);
        var gap = new TaskCompletionSource();
        var firstRequests = new CountdownEvent(2);
        var handler = new FakeHandler(_ =>
        {
            if (!firstRequests.IsSet) firstRequests.Signal();
            return Html(Page);
        });

        var run = CheckAsync(handler, wait: gap.Task);
        Assert.True(firstRequests.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));

        // One request per site goes out at once. The second Learn page waits for the gap, the other site doesn't.
        Assert.Contains(otherSiteUrl, handler.Requests);
        Assert.Equal(2, handler.Requests.Count);
        gap.SetResult();
        Assert.Empty((await run).Errors);
        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal([PageFetcher.RequestGap], _delays);
    }

    [Fact]
    public async Task Retries_are_spaced_out_too()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests));

        await CheckAsync(handler);

        Assert.Equal(9, handler.Requests.Count);
        Assert.Equal(8, _delays.Count(delay => delay == PageFetcher.RequestGap));
    }

    [Fact]
    public async Task Every_request_gets_a_new_connection()
    {
        var closes = new List<bool?>();
        var handler = new FakeHandler(request =>
        {
            closes.Add(request.Headers.ConnectionClose);
            return new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        });

        await CheckAsync(handler);

        Assert.Equal(Enumerable.Repeat<bool?>(true, 9), closes);
    }

    [Fact]
    public async Task Rate_limited_pages_are_retried_after_a_pause()
    {
        const string limitedUrl = "https://learn.microsoft.com/dotnet/api/system.string.concat?view=net-10.0";
        AddSource(limitedUrl);
        var refusals = 0;
        var handler = new FakeHandler(request => request.RequestUri!.ToString() == limitedUrl && ++refusals <= 3
            ? new HttpResponseMessage(HttpStatusCode.TooManyRequests)
            : Html(Page));

        var report = await CheckAsync(handler);

        Assert.Empty(report.Errors);
        Assert.Equal([TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromMinutes(1)], RetryWaits);
        Assert.Equal(4, handler.Requests.Count(url => url == limitedUrl));
        Assert.Single(handler.Requests, SampleUrl);
    }

    [Fact]
    public async Task Persistent_rate_limiting_fails_after_three_rounds()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests));

        var report = await CheckAsync(handler);

        Assert.Equal(
            $"'{SampleUrl}' failed 9 times; the last attempt got HTTP 429 Too Many Requests. The site is limiting requests; try again later.",
            Assert.Single(report.Errors).Message);
        Assert.Equal(9, handler.Requests.Count);
        Assert.Equal(2, _delays.Count(delay => delay == TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public async Task Network_errors_are_retried()
    {
        var handler = new FakeHandler(_ => throw new HttpRequestException("Connection refused"));

        var report = await CheckAsync(handler);

        Assert.Equal($"'{SampleUrl}' failed 3 times; the last attempt failed: Connection refused.", Assert.Single(report.Errors).Message);
    }

    [Fact]
    public async Task Timeouts_are_retried()
    {
        var handler = new FakeHandler(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return Html(Page);
        });

        var report = await CheckAsync(handler, requestTimeout: TimeSpan.FromMilliseconds(100));

        Assert.Equal($"'{SampleUrl}' failed 3 times; the last attempt timed out after 0.1 seconds.", Assert.Single(report.Errors).Message);
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task Page_with_a_charset_dotnet_does_not_know_is_read()
    {
        _repo.Replace(TestRepo.QuestionPath, SampleUrl, SampleUrl + "#remarks");
        var handler = new FakeHandler(_ =>
        {
            var response = Html(Page);
            response.Content.Headers.ContentType!.CharSet = "utf8";
            return response;
        });

        var report = await CheckAsync(handler);

        Assert.Empty(report.Errors);
    }

    [Fact]
    public async Task Each_page_is_fetched_once()
    {
        AddSource(SampleUrl + "#remarks");
        AddSource(SampleUrl + "#legacy");
        var handler = new FakeHandler(_ => Html(Page));

        var report = await CheckAsync(handler);

        Assert.Empty(report.Errors);
        Assert.Equal(3, report.Links);
        Assert.Equal([SampleUrl], handler.Requests);
    }

    [Theory]
    [InlineData("https://github.com/dotnet/runtime/blob/v10.0.0/src/Example.cs#L10-L20")]
    [InlineData("https://www.postgresql.org/docs/16/sql-select.html#:~:text=ORDER%20BY")]
    public async Task Anchors_the_browser_resolves_are_not_looked_up(string url)
    {
        _repo.Replace(TestRepo.QuestionPath, SampleUrl, url);

        var report = await CheckAsync(new FakeHandler(_ => Html("<html></html>")));

        Assert.Empty(report.Errors);
    }

    private async Task AssertAnchorAsync(string anchor, bool found)
    {
        _repo.Replace(TestRepo.QuestionPath, SampleUrl, $"{SampleUrl}#{anchor}");

        var report = await CheckAsync(new FakeHandler(_ => Html(Page)));

        Assert.Equal(found, report.Errors.Count == 0);
    }

    private void AddSource(string url) =>
        _repo.Replace(TestRepo.QuestionPath, "verification:", $"""
              - kind: further
                title: More
                url: {url}
                look_for: The same page again
                checked: 2026-10-29
            verification:
            """);

    /// <param name="wait">What every wait takes; nothing by default.</param>
    private Task<LinkReport> CheckAsync(HttpMessageHandler handler, TimeSpan? requestTimeout = null, Task? wait = null)
    {
        var checker = new LinkChecker(handler, (delay, _) =>
        {
            lock (_delays) _delays.Add(delay);
            return wait ?? Task.CompletedTask;
        }, requestTimeout);
        return checker.CheckAsync(_repo.Questions(), TestContext.Current.CancellationToken);
    }

    private static HttpResponseMessage Html(string html) => new(HttpStatusCode.OK) { Content = new StringContent(html) };
}

/// <summary>Answers every request with a callback and records the URLs asked for.</summary>
internal sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
{
    public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : this((request, _) => Task.FromResult(respond(request)))
    {
    }

    public List<string> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        lock (Requests) Requests.Add(request.RequestUri!.ToString());
        return respond(request, cancellationToken);
    }
}
