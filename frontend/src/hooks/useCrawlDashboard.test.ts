import { act, renderHook, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { api } from '../api/client'
import type { Job, Page } from '../api/types'
import { useCrawlDashboard } from './useCrawlDashboard'

vi.mock('../api/client', () => ({
  api: {
    checkHealth: vi.fn(),
    listJobs: vi.fn(),
    getJob: vi.fn(),
    createJob: vi.fn(),
    cancelJob: vi.fn(),
    getLinks: vi.fn(),
  },
  isAbortError: (reason: unknown) => reason instanceof DOMException && reason.name === 'AbortError',
  messageOf: (reason: unknown, fallback: string) => (reason instanceof Error ? reason.message : fallback),
}))

const checkHealth = vi.mocked(api.checkHealth)
const listJobs = vi.mocked(api.listJobs)
const getJob = vi.mocked(api.getJob)
const getLinks = vi.mocked(api.getLinks)

function job(overrides: Partial<Job> = {}): Job {
  return {
    id: 'job-1',
    rootUrl: 'https://example.com',
    maxDepth: 2,
    status: 'Completed',
    createdAt: '2026-12-18T12:00:00Z',
    startedAt: '2026-12-18T12:00:05Z',
    completedAt: '2026-12-18T12:01:00Z',
    failureReason: null,
    pagesCrawled: 5,
    maxPages: 25,
    ...overrides,
  }
}

beforeEach(() => {
  vi.clearAllMocks()
  checkHealth.mockResolvedValue(undefined)
  listJobs.mockResolvedValue([])
})

afterEach(() => {
  vi.useRealTimers()
})

describe('useCrawlDashboard polling', () => {
  it('loads jobs on mount and reports healthy', async () => {
    listJobs.mockResolvedValue([job()])
    const { result } = renderHook(() => useCrawlDashboard())

    await waitFor(() => expect(result.current.apiHealthy).toBe(true))
    expect(result.current.jobs).toHaveLength(1)
    expect(result.current.stats).toEqual({ active: 0, pages: 5, completed: 1 })
    expect(result.current.error).toBe('')
  })

  it('polls every 8s when idle', async () => {
    vi.useFakeTimers()
    renderHook(() => useCrawlDashboard())

    await act(async () => { await vi.advanceTimersByTimeAsync(0) })
    expect(listJobs).toHaveBeenCalledTimes(1)

    await act(async () => { await vi.advanceTimersByTimeAsync(7999) })
    expect(listJobs).toHaveBeenCalledTimes(1)

    await act(async () => { await vi.advanceTimersByTimeAsync(1) })
    expect(listJobs).toHaveBeenCalledTimes(2)
  })

  it('polls every 2s while a job is active', async () => {
    vi.useFakeTimers()
    listJobs.mockResolvedValue([job({ status: 'Running' })])
    renderHook(() => useCrawlDashboard())

    await act(async () => { await vi.advanceTimersByTimeAsync(0) })
    expect(listJobs).toHaveBeenCalledTimes(1)

    await act(async () => { await vi.advanceTimersByTimeAsync(2000) })
    expect(listJobs).toHaveBeenCalledTimes(2)
  })

  it('shows the error, marks unhealthy, and retries after 5s', async () => {
    vi.useFakeTimers()
    checkHealth.mockRejectedValueOnce(new Error('connection refused'))
    const { result } = renderHook(() => useCrawlDashboard())

    await act(async () => { await vi.advanceTimersByTimeAsync(0) })
    expect(result.current.apiHealthy).toBe(false)
    expect(result.current.error).toBe('connection refused')

    await act(async () => { await vi.advanceTimersByTimeAsync(5000) })
    expect(checkHealth).toHaveBeenCalledTimes(2)
    expect(result.current.apiHealthy).toBe(true)
    expect(result.current.error).toBe('')
  })
})

describe('useCrawlDashboard link cache', () => {
  it('fetches page links once and reuses the cache on re-expand', async () => {
    const page: Page = {
      id: 'page-1',
      url: 'https://example.com',
      depth: 0,
      title: 'Example',
      status: 'Completed',
      error: null,
      totalLinks: 1,
      internalLinks: 1,
      domainLinkRatio: 1,
      crawledAt: '2026-12-18T12:00:10Z',
    }
    getJob.mockResolvedValue(job({ pages: [page] }))
    getLinks.mockResolvedValue([{ targetUrl: 'https://example.com/about', anchorText: 'About', isInternal: true }])
    const { result } = renderHook(() => useCrawlDashboard())
    await waitFor(() => expect(result.current.apiHealthy).toBe(true))

    await act(async () => { result.current.onOpenJob('job-1') })
    await waitFor(() => expect(result.current.selectedJob?.id).toBe('job-1'))

    await act(async () => { result.current.onToggleLinks(page) })
    await waitFor(() => expect(result.current.linkCache['page-1']).toHaveLength(1))
    expect(getLinks).toHaveBeenCalledTimes(1)

    act(() => { result.current.onToggleLinks(page) })
    expect(result.current.expandedPage).toBeNull()

    await act(async () => { result.current.onToggleLinks(page) })
    expect(result.current.expandedPage).toBe('page-1')
    expect(getLinks).toHaveBeenCalledTimes(1)
  })
})
