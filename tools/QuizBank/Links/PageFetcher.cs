using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using QuizBank.Validation;

namespace QuizBank.Links;

/// <summary>A page's HTML, or why it couldn't be read.</summary>
public sealed record PageResult(string? Html, string? Error, bool RateLimited = false);

/// <summary>
/// Reads pages: keeps the requests to one site apart, and retries timeouts, 429 and 5xx with backoff. Any other
/// failure is final.
/// </summary>
/// <param name="delay">Waits between requests and retries.</param>
/// <param name="requestTimeout">How long one request may take.</param>
public sealed class PageFetcher(HttpMessageHandler handler, Func<TimeSpan, CancellationToken, Task> delay, TimeSpan requestTimeout)
{
    private const int MaxAttempts = 3;
    private const string UserAgent = "QuizTime-check-links/1.0 (+https://github.com/OlegKarapysh/QuizTime)";

    /// <summary>
    /// The least time between two requests to one site. Learn starts to answer 429 after about 85 requests at full
    /// speed, and doesn't say what its limit is or how long to wait.
    /// </summary>
    public static readonly TimeSpan RequestGap = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan FirstRetryDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MaxRetryAfter = TimeSpan.FromSeconds(60);

    private readonly HttpMessageInvoker _http = new(handler, disposeHandler: false);
    private readonly ConcurrentDictionary<string, SiteTurns> _turnsBySite = new();

    /// <param name="round">Which round of attempts this is, from 1; the error counts the attempts of all of them.</param>
    public async Task<PageResult> FetchAsync(string url, int round, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            string transient;
            var rateLimited = false;
            TimeSpan? retryAfter = null;
            await WaitForTurnAsync(new Uri(url).Host, cancellationToken);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(requestTimeout);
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
                transient = string.Create(CultureInfo.InvariantCulture, $"timed out after {requestTimeout.TotalSeconds:0.#} seconds");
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
            await delay(retryAfter ?? FirstRetryDelay * Math.Pow(2, attempt - 1), cancellationToken);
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
            if (turns.HadRequest) await delay(RequestGap, cancellationToken);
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
}
