export type JobStatus = 'Queued' | 'Running' | 'Completed' | 'Failed' | 'Canceled'
export type PageStatus = 'Completed' | 'Failed' | 'Skipped'

export type Page = {
  id: string
  url: string
  depth: number
  title: string | null
  status: PageStatus
  error: string | null
  totalLinks: number
  internalLinks: number
  domainLinkRatio: number
  crawledAt: string
}

export type Job = {
  id: string
  rootUrl: string
  maxDepth: number
  status: JobStatus
  createdAt: string
  startedAt: string | null
  completedAt: string | null
  failureReason: string | null
  pagesCrawled: number
  maxPages: number
  pages?: Page[]
}

export type CrawlLink = { targetUrl: string; anchorText: string | null; isInternal: boolean }

export const isActive = (job: Pick<Job, 'status'>) => job.status === 'Queued' || job.status === 'Running'
