import type { JobStatus } from './api/types'

export function formatDate(value: string) {
  return new Date(value).toLocaleString(undefined, { month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit' })
}

export function trimUrl(value: string) {
  try {
    const parsed = new URL(value)
    return `${parsed.hostname}${parsed.pathname === '/' ? '' : parsed.pathname}`
  } catch {
    return value
  }
}

export function depthLabel(depth: number) {
  if (depth === 1) return 'Surface'
  return depth === 2 ? 'Balanced' : 'Deep'
}

export function emptyJobMessage(status: JobStatus) {
  if (status === 'Queued') return 'Waiting in queue'
  return status === 'Running' ? 'Finding the first page' : 'No pages discovered'
}

export function progressPercent(status: JobStatus, pagesCrawled: number, maxPages: number) {
  if (status === 'Completed' || status === 'Failed' || status === 'Canceled') return 100
  return Math.min(100, (pagesCrawled / Math.max(1, maxPages)) * 100)
}
