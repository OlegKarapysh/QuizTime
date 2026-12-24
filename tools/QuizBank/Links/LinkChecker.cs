using System.Net;
using QuizBank.Model;
using QuizBank.Validation;

namespace QuizBank.Links;

public sealed record LinkReport(IReadOnlyList<Diagnostic> Errors, int Links, int Questions)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// Opens every source link of the given questions and checks that the page loads and, when the link has an
/// anchor, that the page has an element with that id. Each page is fetched once. Pages that still get 429 after
/// <see cref="PageFetcher"/>'s retries are tried again after a pause, in at most <see cref="MaxRounds"/> rounds.
/// </summary>
public sealed class LinkChecker
{
    public const int MaxRounds = 3;

    private const int Parallelism = 4;
    private static readonly TimeSpan RateLimitPause = TimeSpan.FromMinutes(1);

    private readonly PageFetcher _fetcher;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    /// <param name="delay">Waits between requests and retries; tests pass one that doesn't sleep.</param>
    /// <param name="requestTimeout">How long one request may take; 30 seconds by default.</param>
    public LinkChecker(HttpMessageHandler handler, Func<TimeSpan, CancellationToken, Task>? delay = null, TimeSpan? requestTimeout = null)
    {
        _delay = delay ?? Task.Delay;
        _fetcher = new PageFetcher(handler, _delay, requestTimeout ?? TimeSpan.FromSeconds(30));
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

        var pageUrls = links.Select(link => PageAnchor.PageUrl(link.Url)).Distinct().ToList();
        var pages = new PageResult[pageUrls.Count];
        var options = new ParallelOptions { MaxDegreeOfParallelism = Parallelism, CancellationToken = cancellationToken };
        var pending = Enumerable.Range(0, pageUrls.Count).ToList();
        for (var round = 1; ; round++)
        {
            await Parallel.ForEachAsync(pending, options, async (i, token) => pages[i] = await _fetcher.FetchAsync(pageUrls[i], round, token));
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
            var page = pageByUrl[PageAnchor.PageUrl(url)];
            var problem = page.Error ?? PageAnchor.Problem(url, page.Html!);
            if (problem is null) continue;

            var position = file.Document.PositionOf(pointer);
            errors.Add(new Diagnostic(file.Path, position.Line, position.Column, problem));
        }

        return new LinkReport(errors, links.Count, questions.Count);
    }
}
