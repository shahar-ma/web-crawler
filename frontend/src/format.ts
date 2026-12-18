import type { JobStatus } from './api/types'

/**
 * Formats an ISO 8601 timestamp for display, for example "Dec 18, 1:05 PM",
 * in the viewer's locale and time zone.
 *
 * @param value - ISO 8601 timestamp from the API.
 * @returns The formatted date and time.
 */
export function formatDate(value: string) {
  return new Date(value).toLocaleString(undefined, { month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit' })
}

/**
 * Shortens a URL for display to host plus path, dropping the scheme and a
 * bare "/" path. Values that do not parse as URLs are returned unchanged.
 *
 * @param value - The URL to shorten.
 * @returns The display form of the URL.
 */
export function trimUrl(value: string) {
  try {
    const parsed = new URL(value)
    return `${parsed.hostname}${parsed.pathname === '/' ? '' : parsed.pathname}`
  } catch {
    return value
  }
}

/**
 * Human label for a crawl-depth choice in the start form.
 *
 * @param depth - Maximum link depth: 1, 2, or 3.
 * @returns "Surface" for 1, "Balanced" for 2, and "Deep" otherwise.
 */
export function depthLabel(depth: number) {
  if (depth === 1) return 'Surface'
  return depth === 2 ? 'Balanced' : 'Deep'
}

/**
 * Placeholder text for a job that has no pages to show yet.
 *
 * @param status - Current job status.
 * @returns The message matching the status.
 */
export function emptyJobMessage(status: JobStatus) {
  if (status === 'Queued') return 'Waiting in queue'
  return status === 'Running' ? 'Finding the first page' : 'No pages discovered'
}

/**
 * Crawl progress as a percentage for the progress bar. Terminal jobs are
 * always 100; active jobs scale by pages crawled against the page cap.
 *
 * @param status - Current job status.
 * @param pagesCrawled - Pages crawled so far.
 * @param maxPages - Maximum pages the job may crawl.
 * @returns Progress from 0 to 100.
 */
export function progressPercent(status: JobStatus, pagesCrawled: number, maxPages: number) {
  if (status === 'Completed' || status === 'Failed' || status === 'Canceled') return 100
  return Math.min(100, (pagesCrawled / Math.max(1, maxPages)) * 100)
}
