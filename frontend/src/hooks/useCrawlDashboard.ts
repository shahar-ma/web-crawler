import { useCallback, useEffect, useMemo, useState, type SubmitEvent } from 'react'
import { api, isAbortError, messageOf } from '../api/client'
import { isActive, type CrawlLink, type Job, type Page } from '../api/types'
import { progressPercent } from '../format'

const ACTIVE_POLL_MS = 2000
const IDLE_POLL_MS = 8000
const ERROR_POLL_MS = 5000

/**
 * Everything the dashboard UI renders and every action it can trigger, as
 * returned by {@link useCrawlDashboard}. Components receive this object (or
 * slices of it) as props and stay purely presentational.
 */
export type DashboardViewModel = {
  /** Recent crawl jobs, newest first as returned by the API. */
  jobs: Job[]
  /** Job open in the details view, or `null` on the overview. */
  selectedJob: Job | null
  /** Current value of the new-crawl URL input. */
  url: string
  /** Selected maximum crawl depth for the next job (1 to 3). */
  maxDepth: number
  /** True while a create-job request is in flight. */
  submitting: boolean
  /** User-readable error message to display, or an empty string when there is none. */
  error: string
  /** Id of the page whose links are expanded in the details view, or `null`. */
  expandedPage: string | null
  /** Links already fetched per page id, cached so re-expanding does not refetch. */
  linkCache: Record<string, CrawlLink[]>
  /** True per page id while that page's links are being fetched. */
  loadingLinks: Record<string, boolean>
  /** True when the last health check succeeded. */
  apiHealthy: boolean
  /** Aggregate counts over {@link DashboardViewModel.jobs} for the stat cards. */
  stats: {
    /** Jobs currently queued or running. */
    active: number
    /** Total pages crawled across the recent jobs. */
    pages: number
    /** Jobs that finished successfully. */
    completed: number
  }
  /** Completion percentage (0 to 100) of the selected job, or 0 with no selection. */
  progress: number
  /** Returns to the overview by clearing the selected job. */
  onNavigateHome: () => void
  /**
   * Updates the new-crawl URL input.
   * @param value - The input's new value.
   */
  onUrlChange: (value: string) => void
  /**
   * Updates the selected maximum crawl depth.
   * @param depth - The chosen depth (1 to 3).
   */
  onDepthChange: (depth: number) => void
  /**
   * Submits the new-crawl form: creates the job and opens its details view.
   * @param event - The form submit event; its default navigation is prevented.
   */
  onSubmitJob: (event: SubmitEvent<HTMLFormElement>) => void
  /**
   * Opens a job in the details view, resetting any expanded page state.
   * @param id - Id of the job to open.
   */
  onOpenJob: (id: string) => void
  /** Cancels the selected job, then reloads it so the UI shows the canceled state. */
  onCancelJob: () => void
  /**
   * Expands or collapses a page's link list, fetching the links on first expand.
   * @param page - The page whose links are toggled.
   */
  onToggleLinks: (page: Page) => void
  /** Clears the displayed error message. */
  onDismissError: () => void
}

/**
 * Owns all dashboard state and API interaction: polls health, recent jobs,
 * and the selected job (every 2s while a job is active, 8s when idle, 5s
 * after an error), and exposes form, navigation, cancellation, and
 * link-expansion actions as a {@link DashboardViewModel}.
 *
 * @returns The current dashboard state and actions for the UI to render.
 */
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
