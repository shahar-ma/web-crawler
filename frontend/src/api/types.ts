/**
 * Lifecycle state of a crawl job, as reported by the API.
 * `Queued` and `Running` are active; the rest are terminal.
 */
export type JobStatus = 'Queued' | 'Running' | 'Completed' | 'Failed' | 'Canceled'

/** Outcome of crawling a single page within a job. */
export type PageStatus = 'Completed' | 'Failed' | 'Skipped'

/** One page visited (or attempted) as part of a crawl job. */
export type Page = {
  /** Unique identifier of the page record. */
  id: string
  /** The normalized absolute URL of the page. */
  url: string
  /** Link depth from the job's root URL; the root page is depth 0. */
  depth: number
  /** The page's HTML title, or `null` if absent or not fetched. */
  title: string | null
  /** Outcome of crawling this page. */
  status: PageStatus
  /** Why the page failed or was skipped, or `null` on success. */
  error: string | null
  /** Number of links found on the page, internal and external. */
  totalLinks: number
  /** Number of links on the page that point to the same site. */
  internalLinks: number
  /** Fraction of links that are internal, from 0 to 1; 0 when the page has no links. */
  domainLinkRatio: number
  /** ISO 8601 timestamp of when the page was crawled. */
  crawledAt: string
}

/** A crawl job: the unit of work submitted through the API and executed by the worker. */
export type Job = {
  /** Unique identifier of the job. */
  id: string
  /** The absolute public URL where the crawl starts. */
  rootUrl: string
  /** Maximum link depth from {@link Job.rootUrl}; the root page itself is depth 0. */
  maxDepth: number
  /** Current lifecycle state. */
  status: JobStatus
  /** ISO 8601 timestamp of when the job was created. */
  createdAt: string
  /** ISO 8601 timestamp of when a worker claimed the job, or `null` while queued. */
  startedAt: string | null
  /** ISO 8601 timestamp of when the job reached a terminal state, or `null` while active. */
  completedAt: string | null
  /** Human-readable reason the job failed, or `null` if it did not fail. */
  failureReason: string | null
  /** Number of pages crawled so far. */
  pagesCrawled: number
  /** Maximum number of pages this job may crawl. */
  maxPages: number
  /** Pages of the job; present on the job-detail response, absent in list responses. */
  pages?: Page[]
}

/** One hyperlink extracted from a crawled page. */
export type CrawlLink = {
  /** The absolute URL the link points to. */
  targetUrl: string
  /** The link's visible text, or `null` if it has none. */
  anchorText: string | null
  /** `true` when the target is on the same origin as the job's root URL. */
  isInternal: boolean
}

/**
 * Whether a job is still in flight (`Queued` or `Running`), and therefore
 * worth polling for updates.
 *
 * @param job - Anything carrying a job status.
 * @returns `true` while the job is queued or running.
 */
export const isActive = (job: Pick<Job, 'status'>) => job.status === 'Queued' || job.status === 'Running'
