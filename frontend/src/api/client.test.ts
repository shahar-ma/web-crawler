import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError, api, isAbortError, messageOf } from './client'

const fetchMock = vi.fn<typeof fetch>()

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  })
}

beforeEach(() => {
  fetchMock.mockReset()
  vi.stubGlobal('fetch', fetchMock)
})

afterEach(() => {
  vi.unstubAllGlobals()
})

describe('api.listJobs', () => {
  it('requests the first page of 20 jobs and returns the body', async () => {
    const jobs = [{ id: 'job-1' }]
    fetchMock.mockResolvedValue(jsonResponse(jobs))

    await expect(api.listJobs()).resolves.toEqual(jobs)
    expect(fetchMock).toHaveBeenCalledWith('/api/jobs?pageSize=20', { signal: undefined })
  })

  it('surfaces validation details from a problem document', async () => {
    fetchMock.mockResolvedValue(jsonResponse({
      title: 'Validation failed',
      errors: { url: ['URL must be public.'], maxDepth: ['Depth is required.'] },
    }, 400))

    await expect(api.createJob('http://localhost', 2)).rejects.toMatchObject({
      name: 'ApiError',
      status: 400,
      message: 'URL must be public. Depth is required.',
    })
  })

  it('falls back to the problem title when there are no field errors', async () => {
    fetchMock.mockResolvedValue(jsonResponse({ title: 'Job not found' }, 404))

    await expect(api.getJob('missing')).rejects.toMatchObject({
      status: 404,
      message: 'Job not found',
    })
  })

  it('uses the caller fallback when the error body is not JSON', async () => {
    fetchMock.mockResolvedValue(new Response('oops', { status: 500 }))

    await expect(api.listJobs()).rejects.toMatchObject({
      status: 500,
      message: 'Could not load crawl jobs.',
    })
  })

  it('special-cases the empty-body 429 rate-limit response', async () => {
    fetchMock.mockResolvedValue(new Response(null, { status: 429 }))

    await expect(api.createJob('https://example.com', 2)).rejects.toMatchObject({
      status: 429,
      message: 'Too many crawls requested. Please wait a minute and try again.',
    })
  })
})

describe('api.createJob', () => {
  it('posts the URL and depth as JSON', async () => {
    fetchMock.mockResolvedValue(jsonResponse({ id: 'job-1', status: 'Queued' }, 201))

    await api.createJob('https://example.com', 3)

    expect(fetchMock).toHaveBeenCalledWith('/api/jobs', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ url: 'https://example.com', maxDepth: 3 }),
    })
  })
})

describe('api.checkHealth and api.cancelJob', () => {
  it('resolves when the health check succeeds', async () => {
    fetchMock.mockResolvedValue(new Response(null, { status: 200 }))
    await expect(api.checkHealth()).resolves.toBeUndefined()
    expect(fetchMock).toHaveBeenCalledWith('/health', { signal: undefined })
  })

  it('rejects with ApiError when the health check fails', async () => {
    fetchMock.mockResolvedValue(new Response(null, { status: 503 }))
    await expect(api.checkHealth()).rejects.toBeInstanceOf(ApiError)
  })

  it('posts to the cancel endpoint', async () => {
    fetchMock.mockResolvedValue(new Response(null, { status: 204 }))
    await api.cancelJob('job-9')
    expect(fetchMock).toHaveBeenCalledWith('/api/jobs/job-9/cancel', { method: 'POST' })
  })
})

describe('isAbortError and messageOf', () => {
  it('recognizes abort errors only', () => {
    expect(isAbortError(new DOMException('aborted', 'AbortError'))).toBe(true)
    expect(isAbortError(new DOMException('nope', 'NotFoundError'))).toBe(false)
    expect(isAbortError(new Error('AbortError'))).toBe(false)
    expect(isAbortError('AbortError')).toBe(false)
  })

  it('extracts Error messages and falls back otherwise', () => {
    expect(messageOf(new ApiError('boom', 500), 'fallback')).toBe('boom')
    expect(messageOf('boom', 'fallback')).toBe('fallback')
    expect(messageOf(undefined, 'fallback')).toBe('fallback')
  })
})
