import type { CrawlLink, Job } from './types'

export class ApiError extends Error {
  status: number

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

export const isAbortError = (reason: unknown) => reason instanceof DOMException && reason.name === 'AbortError'

export const messageOf = (reason: unknown, fallback: string) => (reason instanceof Error ? reason.message : fallback)

export const api = {
  async checkHealth(signal?: AbortSignal): Promise<void> {
    const response = await fetch('/health', { signal })
    if (!response.ok) throw new ApiError('The API or database health check failed.', response.status)
  },
  listJobs: (signal?: AbortSignal) =>
    request<Job[]>('/api/jobs?pageSize=20', 'Could not load crawl jobs.', { signal }),
  getJob: (id: string, signal?: AbortSignal) =>
    request<Job>(`/api/jobs/${id}`, 'Could not open this crawl job.', { signal }),
  createJob: (url: string, maxDepth: number) =>
    request<Job>('/api/jobs', 'Could not start the crawl.', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ url, maxDepth }),
    }),
  async cancelJob(id: string): Promise<void> {
    const response = await fetch(`/api/jobs/${id}/cancel`, { method: 'POST' })
    if (!response.ok) throw await toApiError(response, 'Could not cancel this crawl.')
  },
  getLinks: (jobId: string, pageId: string, signal?: AbortSignal) =>
    request<CrawlLink[]>(`/api/jobs/${jobId}/pages/${pageId}/links?pageSize=100`, 'Could not load page links.', { signal }),
}
