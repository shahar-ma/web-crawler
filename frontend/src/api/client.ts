import type { CrawlLink, Job } from './types'

/** An API failure with a user-readable message and the HTTP status that caused it. */
export class ApiError extends Error {
  /** The HTTP status code returned by the API. */
  status: number

  /**
   * @param message - User-readable description of the failure.
   * @param status - The HTTP status code returned by the API.
   */
  constructor(message: string, status: number) {
    super(message)
    this.name = 'ApiError'
    this.status = status
  }
}

async function toApiError(response: Response, fallback: string): Promise<ApiError> {
  // The rate limiter answers 429 with an empty body, so do not try to parse it as a problem document.
  if (response.status === 429) {
    return new ApiError('Too many crawls requested. Please wait a minute and try again.', 429)
  }
  try {
    const problem = await response.json()
    const details = Object.values(problem.errors ?? {}).flat().join(' ')
    return new ApiError(details || problem.title || fallback, response.status)
  } catch {
    return new ApiError(fallback, response.status)
  }
}

async function request<T>(path: string, fallback: string, init?: RequestInit): Promise<T> {
  const response = await fetch(path, init)
  if (!response.ok) throw await toApiError(response, fallback)
  return (await response.json()) as T
}

/**
 * Whether a caught value is the `AbortError` raised when a fetch is canceled
 * through an `AbortSignal`. Aborts are expected during polling cleanup and
 * should not be shown to the user as errors.
 *
 * @param reason - The caught value to classify.
 * @returns `true` when the value is an abort error.
 */
export const isAbortError = (reason: unknown) => reason instanceof DOMException && reason.name === 'AbortError'

/**
 * Extracts a displayable message from a caught value.
 *
 * @param reason - The caught value.
 * @param fallback - Message to use when the value is not an `Error`.
 * @returns The error's message, or the fallback.
 */
export const messageOf = (reason: unknown, fallback: string) => (reason instanceof Error ? reason.message : fallback)

/**
 * The UrlCrawler API client. Every method rejects with an {@link ApiError}
 * carrying a user-readable message on failure, including the rate limiter's
 * empty-body 429 response. Methods that accept an `AbortSignal` can be
 * canceled by the caller, which rejects with an abort error instead.
 */
export const api = {
  /**
   * Checks API and database health via `GET /health`.
   *
   * @param signal - Optional signal to cancel the request.
   * @throws {@link ApiError} when the health check fails.
   */
  async checkHealth(signal?: AbortSignal): Promise<void> {
    const response = await fetch('/health', { signal })
    if (!response.ok) throw new ApiError('The API or database health check failed.', response.status)
  },
  /**
   * Lists the 20 most recent crawl jobs, newest first.
   *
   * @param signal - Optional signal to cancel the request.
   * @returns The recent jobs, without their pages.
   * @throws {@link ApiError} when the list cannot be loaded.
   */
  listJobs: (signal?: AbortSignal) =>
    request<Job[]>('/api/jobs?pageSize=20', 'Could not load crawl jobs.', { signal }),
  /**
   * Loads one job including its crawled pages.
   *
   * @param id - Identifier of the job.
   * @param signal - Optional signal to cancel the request.
   * @returns The job with its pages.
   * @throws {@link ApiError} when the job cannot be loaded.
   */
  getJob: (id: string, signal?: AbortSignal) =>
    request<Job>(`/api/jobs/${id}`, 'Could not open this crawl job.', { signal }),
  /**
   * Submits a new crawl job.
   *
   * @param url - Absolute public HTTP or HTTPS URL to start from.
   * @param maxDepth - Maximum link depth to follow from the root URL.
   * @returns The created job, in `Queued` state.
   * @throws {@link ApiError} with the validation or rate-limit reason on failure.
   */
  createJob: (url: string, maxDepth: number) =>
    request<Job>('/api/jobs', 'Could not start the crawl.', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ url, maxDepth }),
    }),
  /**
   * Requests cancellation of an active job. Canceling a job that already
   * reached a terminal state is not an error.
   *
   * @param id - Identifier of the job to cancel.
   * @throws {@link ApiError} when the cancel request fails.
   */
  async cancelJob(id: string): Promise<void> {
    const response = await fetch(`/api/jobs/${id}/cancel`, { method: 'POST' })
    if (!response.ok) throw await toApiError(response, 'Could not cancel this crawl.')
  },
  /**
   * Loads up to 100 links extracted from one crawled page.
   *
   * @param jobId - Identifier of the job the page belongs to.
   * @param pageId - Identifier of the page.
   * @param signal - Optional signal to cancel the request.
   * @returns The page's links.
   * @throws {@link ApiError} when the links cannot be loaded.
   */
  getLinks: (jobId: string, pageId: string, signal?: AbortSignal) =>
    request<CrawlLink[]>(`/api/jobs/${jobId}/pages/${pageId}/links?pageSize=100`, 'Could not load page links.', { signal }),
}
