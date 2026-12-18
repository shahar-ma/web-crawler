using UrlCrawler.Domain;

namespace UrlCrawler.Worker;

/// <summary>
/// Processes one crawl request delivered by the message broker. Implementations claim the job before
/// crawling, so duplicate or redelivered requests for a job that is already being crawled are no-ops.
/// </summary>
public interface ICrawlProcessor
{
    /// <summary>Claims and crawls the job identified by <paramref name="message"/>, if it can be claimed.</summary>
    /// <param name="message">The crawl request, carrying the job id and the optional W3C trace parent to continue.</param>
    /// <param name="cancellationToken">Cancels the crawl, typically on host shutdown.</param>
    /// <returns>A task that completes when the job is finished, failed, canceled, or not claimed.</returns>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="cancellationToken"/> was canceled; the job is left resumable by a later delivery.
    /// </exception>
    Task ProcessAsync(CrawlRequested message, CancellationToken cancellationToken);
}
