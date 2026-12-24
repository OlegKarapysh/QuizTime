using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using QuizBank.Model;
using QuizBank.Validation;

namespace QuizBank.Links;

public sealed record LinkReport(IReadOnlyList<Diagnostic> Errors, int Links, int Questions)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// Opens every source link of the given questions and checks that the page loads and, when the link has an
/// anchor, that the page has an element with that id. Each page is fetched once, and requests to one site are at
/// least <see cref="RequestGap"/> apart. Timeouts, 429 and 5xx are retried with backoff; any other failure, a 404
/// included, fails at once. Pages that still get 429 are tried again after a pause, in at most
/// <see cref="MaxRounds"/> rounds.
/// </summary>
public sealed partial class LinkChecker
{
    public const int MaxAttempts = 3;
    public const int MaxRounds = 3;
    public const string UserAgent = "QuizTime-check-links/1.0 (+https://github.com/OlegKarapysh/QuizTime)";

    /// <summary>
    /// The least time between two requests to one site. Learn starts to answer 429 after about 85 requests at full
    /// speed, and doesn't say what its limit is or how long to wait.
    /// </summary>
    public static readonly TimeSpan RequestGap = TimeSpan.FromSeconds(1);

    private const int Parallelism = 4;
    private static readonly TimeSpan FirstRetryDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MaxRetryAfter = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RateLimitPause = TimeSpan.FromMinutes(1);

    private readonly HttpMessageInvoker _http;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly TimeSpan _requestTimeout;
    private readonly ConcurrentDictionary<string, SiteTurns> _turnsBySite = new();

    /// <param name="delay">Waits between requests and retries; tests pass one that doesn't sleep.</param>
    /// <param name="requestTimeout">How long one request may take; 30 seconds by default.</param>
    public LinkChecker(HttpMessageHandler handler, Func<TimeSpan, CancellationToken, Task>? delay = null, TimeSpan? requestTimeout = null)
    {
        _http = new HttpMessageInvoker(handler, disposeHandler: false);
        _delay = delay ?? Task.Delay;
        _requestTimeout = requestTimeout ?? TimeSpan.FromSeconds(30);
    }

    /// <summary>A handler for real runs: follows redirects and decompresses.</summary>
    public static HttpMessageHandler CreateDefaultHandler() => new SocketsHttpHandler
    {
        AllowAutoRedirect = true,
        AutomaticDecompression = DecompressionMethods.All,
    };

    public async Task<LinkReport> CheckAsync(IReadOnlyList<BankFile<Question>> questions, CancellationToken cancellationToken)
    {
        var links = questions
            .SelectMany(file => file.Value.Sources.Select((source, i) => (File: file, Pointer: $"/sources/{i}/url", source.Url)))
            .ToList();

        var pageUrls = links.Select(link => PageUrl(link.Url)).Distinct().ToList();
        var pages = new PageResult[pageUrls.Count];
        var options = new ParallelOptions { MaxDegreeOfParallelism = Parallelism, CancellationToken = cancellationToken };
        var pending = Enumerable.Range(0, pageUrls.Count).ToList();
        for (var round = 1; ; round++)
        {
            await Parallel.ForEachAsync(pending, options, async (i, token) => pages[i] = await FetchAsync(pageUrls[i], round, token));
            pending = pending.Where(i => pages[i].RateLimited).ToList();
            if (pending.Count == 0 || round == MaxRounds) break;

            // Learn refuses every page once a run passes its request limit, and for longer than one page's backoff
            // lasts. One pause for all of them, not a long one per page, keeps a blocked run short.
            await _delay(RateLimitPause, cancellationToken);
        }

        var pageByUrl = pageUrls.Zip(pages).ToDictionary(p => p.First, p => p.Second);

        var errors = new List<Diagnostic>();
        foreach (var (file, pointer, url) in links)
        {
            var page = pageByUrl[PageUrl(url)];
            var problem = page.Error ?? MissingAnchor(url, page.Html!);
            if (problem is null) continue;

            var position = file.Document.PositionOf(pointer);
            errors.Add(new Diagnostic(file.Path, position.Line, position.Column, problem));
        }

        return new LinkReport(errors, links.Count, questions.Count);
    }

    private sealed record PageResult(string? Html, string? Error, bool RateLimited = false);

    private async Task<PageResult> FetchAsync(string url, int round, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            string transient;
            var rateLimited = false;
            TimeSpan? retryAfter = null;
            await WaitForTurnAsync(new Uri(url).Host, cancellationToken);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_requestTimeout);
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.UserAgent.ParseAdd(UserAgent);
                request.Headers.Accept.ParseAdd("text/html");
                // Learn goes on refusing a connection it has answered with 429. A new one sometimes gets through sooner.
                request.Headers.ConnectionClose = true;
                using var response = await _http.SendAsync(request, timeout.Token);

                if (response.IsSuccessStatusCode)
                {
                    return ChangedView(url, response.RequestMessage?.RequestUri) is { } problem
                        ? new PageResult(null, problem)
                        : new PageResult(await ReadHtmlAsync(response.Content, timeout.Token), null);
                }

                var status = $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}".TrimEnd();
                if (!IsTransient(response.StatusCode)) return new PageResult(null, $"'{url}' returned {status}.");
                transient = $"got {status}";
                retryAfter = RetryAfter(response);
                rateLimited = response.StatusCode == HttpStatusCode.TooManyRequests;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                transient = string.Create(CultureInfo.InvariantCulture, $"timed out after {_requestTimeout.TotalSeconds:0.#} seconds");
            }
            catch (HttpRequestException e)
            {
                transient = $"failed: {e.Message}";
            }

            if (attempt == MaxAttempts)
            {
                var advice = rateLimited ? " The site is limiting requests; try again later." : "";
                return new PageResult(null, $"'{url}' failed {round * MaxAttempts} times; the last attempt {transient}.{advice}", rateLimited);
            }

            // 2 s, then 4 s, unless the server says how long to wait.
            await _delay(retryAfter ?? FirstRetryDelay * Math.Pow(2, attempt - 1), cancellationToken);
        }
    }

    private static async Task<string> ReadHtmlAsync(HttpContent content, CancellationToken cancellationToken)
    {
        try
        {
            return await content.ReadAsStringAsync(cancellationToken);
        }
        catch (InvalidOperationException) when (content.Headers.ContentType is { CharSet: not null } type)
        {
            // .NET doesn't know the charset the site names, such as the common misspelling utf8. Without one it reads UTF-8.
            type.CharSet = null;
            return await content.ReadAsStringAsync(cancellationToken);
        }
    }

    private sealed class SiteTurns
    {
        public SemaphoreSlim Gate { get; } = new(1);
        public bool HadRequest { get; set; }
    }

    // Counts the gap from when the site's next request asks for its turn, not from the last request. That can wait
    // a little longer than needed, but it takes no clock, so tests see the same waits every time.
    private async Task WaitForTurnAsync(string site, CancellationToken cancellationToken)
    {
        var turns = _turnsBySite.GetOrAdd(site, _ => new SiteTurns());
        await turns.Gate.WaitAsync(cancellationToken);
        try
        {
            if (turns.HadRequest) await _delay(RequestGap, cancellationToken);
            turns.HadRequest = true;
        }
        finally
        {
            turns.Gate.Release();
        }
    }

    private static bool IsTransient(HttpStatusCode status) =>
        status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests || (int)status >= 500;

    private static TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        var wait = header?.Delta ?? (header?.Date is { } date ? date - DateTimeOffset.UtcNow : null);
        return wait is { } w ? TimeSpan.FromTicks(Math.Clamp(w.Ticks, 0, MaxRetryAfter.Ticks)) : null;
    }

    /// <summary>
    /// Learn redirects a page that doesn't exist in the pinned version (?view=net-10.0) to one that does, such as
    /// ?view=netframework-4.8.1. The page loads, but it documents another version.
    /// </summary>
    private static string? ChangedView(string url, Uri? finalUri)
    {
        if (finalUri is null || BankValidator.ViewOf(new Uri(url)) is not { } view) return null;

        return BankValidator.ViewOf(finalUri) == view
            ? null
            : $"'{url}' redirects to '{finalUri}', so the page doesn't exist in view '{view}'; cite a page that does.";
    }

    private static string PageUrl(string url) => url.Split('#', 2)[0];

    private static string? MissingAnchor(string url, string html)
    {
        var parts = url.Split('#', 2);
        if (parts.Length < 2) return null;

        // The browser resolves text to highlight (#section:~:text=...) and GitHub's line anchors (#L10-L20); the HTML has neither.
        var anchor = Uri.UnescapeDataString(parts[1].Split(":~:", 2)[0]);
        if (anchor.Length == 0) return null;
        if (parts[0].StartsWith("https://github.com/", StringComparison.Ordinal) && GitHubLineAnchor().IsMatch(anchor)) return null;

        // A fragment targets an element's id or an <a name>; data-id, <meta name> and the like don't count.
        var escaped = Regex.Escape(anchor);
        var pattern = $"""(?i:\sid|<a\b[^>]*\sname)\s*=\s*(?:"{escaped}"|'{escaped}'|{escaped}(?=[\s/>]))""";
        return Regex.IsMatch(html, pattern)
            ? null
            : $"Anchor '#{anchor}' is not on '{parts[0]}'; link to a section id that exists on the page.";
    }

    [GeneratedRegex(@"^L\d+(?:C\d+)?(?:-L\d+(?:C\d+)?)?$")]
    private static partial Regex GitHubLineAnchor();
}
