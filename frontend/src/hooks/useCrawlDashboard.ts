import { useCallback, useEffect, useMemo, useState, type SubmitEvent } from 'react'
import { api, isAbortError, messageOf } from '../api/client'
import { isActive, type CrawlLink, type Job, type Page } from '../api/types'
import { progressPercent } from '../format'

const ACTIVE_POLL_MS = 2000
const IDLE_POLL_MS = 8000
const ERROR_POLL_MS = 5000

export type DashboardViewModel = {
  jobs: Job[]
  selectedJob: Job | null
  url: string
  maxDepth: number
  submitting: boolean
  error: string
  expandedPage: string | null
  linkCache: Record<string, CrawlLink[]>
  loadingLinks: Record<string, boolean>
  apiHealthy: boolean
  stats: { active: number; pages: number; completed: number }
  progress: number
  onNavigateHome: () => void
  onUrlChange: (value: string) => void
  onDepthChange: (depth: number) => void
  onSubmitJob: (event: SubmitEvent<HTMLFormElement>) => void
  onOpenJob: (id: string) => void
  onCancelJob: () => void
  onToggleLinks: (page: Page) => void
  onDismissError: () => void
}

export function useCrawlDashboard(): DashboardViewModel {
  const [jobs, setJobs] = useState<Job[]>([])
  const [selectedJob, setSelectedJob] = useState<Job | null>(null)
  const [url, setUrl] = useState('')
  const [maxDepth, setMaxDepth] = useState(2)
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState('')
  const [expandedPage, setExpandedPage] = useState<string | null>(null)
  const [linkCache, setLinkCache] = useState<Record<string, CrawlLink[]>>({})
  const [loadingLinks, setLoadingLinks] = useState<Record<string, boolean>>({})
  const [apiHealthy, setApiHealthy] = useState(false)
  const selectedJobId = selectedJob?.id

  // Returns how long to wait before the next poll: fast while work is in flight, slow when idle.
  const refresh = useCallback(async (signal: AbortSignal): Promise<number> => {
    try {
      await api.checkHealth(signal)
      const recent = await api.listJobs(signal)
      const detail = selectedJobId ? await api.getJob(selectedJobId, signal) : null
      if (signal.aborted) return IDLE_POLL_MS
      setJobs(recent)
      if (detail) setSelectedJob(detail)
      setApiHealthy(true)
      setError('')
      return recent.some(isActive) || (detail && isActive(detail)) ? ACTIVE_POLL_MS : IDLE_POLL_MS
    } catch (reason) {
      if (isAbortError(reason) || signal.aborted) return IDLE_POLL_MS
      setApiHealthy(false)
      setError(messageOf(reason, 'The API is unavailable.'))
      return ERROR_POLL_MS
    }
  }, [selectedJobId])

  useEffect(() => {
    const controller = new AbortController()
    let timer: number | undefined
    const tick = async () => {
      const delay = await refresh(controller.signal)
      if (!controller.signal.aborted) timer = window.setTimeout(() => void tick(), delay)
    }
    timer = window.setTimeout(() => void tick(), 0)
    return () => {
      controller.abort()
      window.clearTimeout(timer)
    }
  }, [refresh])

  const stats = useMemo(() => ({
    active: jobs.filter(isActive).length,
    pages: jobs.reduce((sum, job) => sum + job.pagesCrawled, 0),
    completed: jobs.filter(job => job.status === 'Completed').length,
  }), [jobs])

  const resetDetail = () => {
    setExpandedPage(null)
    setLinkCache({})
    setLoadingLinks({})
  }

  async function submitJob(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    setSubmitting(true)
    setError('')
    try {
      const job = await api.createJob(url, maxDepth)
      setSelectedJob(job)
      resetDetail()
      setUrl('')
    } catch (reason) {
      setError(messageOf(reason, 'Could not start the crawl.'))
    } finally {
      setSubmitting(false)
    }
  }

  async function openJob(id: string) {
    try {
      setSelectedJob(await api.getJob(id))
      resetDetail()
      setError('')
    } catch (reason) {
      setError(messageOf(reason, 'Could not open this crawl job.'))
    }
  }

  async function cancelJob() {
    if (!selectedJob) return
    try {
      await api.cancelJob(selectedJob.id)
      await openJob(selectedJob.id)
    } catch (reason) {
      setError(messageOf(reason, 'Could not cancel this crawl.'))
    }
  }

  async function toggleLinks(page: Page) {
    if (expandedPage === page.id) {
      setExpandedPage(null)
      return
    }
    setExpandedPage(page.id)
    if (linkCache[page.id] || !selectedJob) return
    setLoadingLinks(current => ({ ...current, [page.id]: true }))
    try {
      const links = await api.getLinks(selectedJob.id, page.id)
      setLinkCache(current => ({ ...current, [page.id]: links }))
    } catch (reason) {
      setError(messageOf(reason, 'Could not load page links.'))
    } finally {
      setLoadingLinks(current => ({ ...current, [page.id]: false }))
    }
  }

  const progress = selectedJob
    ? progressPercent(selectedJob.status, selectedJob.pagesCrawled, selectedJob.maxPages)
    : 0

  return {
    jobs,
    selectedJob,
    url,
    maxDepth,
    submitting,
    error,
    expandedPage,
    linkCache,
    loadingLinks,
    apiHealthy,
    stats,
    progress,
    onNavigateHome: () => setSelectedJob(null),
    onUrlChange: setUrl,
    onDepthChange: setMaxDepth,
    onSubmitJob: submitJob,
    onOpenJob: openJob,
    onCancelJob: cancelJob,
    onToggleLinks: toggleLinks,
    onDismissError: () => setError(''),
  }
}
