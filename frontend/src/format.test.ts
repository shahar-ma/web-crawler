import { describe, expect, it } from 'vitest'
import { depthLabel, emptyJobMessage, formatDate, progressPercent, trimUrl } from './format'

describe('formatDate', () => {
  it('formats an ISO timestamp with month, day, and time', () => {
    const formatted = formatDate('2026-12-18T13:05:00')
    expect(formatted).toContain('Dec')
    expect(formatted).toContain('18')
    expect(formatted).toMatch(/1:05/)
  })
})

describe('trimUrl', () => {
  it('drops the scheme and a bare root path', () => {
    expect(trimUrl('https://example.com/')).toBe('example.com')
    expect(trimUrl('https://example.com')).toBe('example.com')
  })

  it('keeps a non-root path', () => {
    expect(trimUrl('https://example.com/docs/guide')).toBe('example.com/docs/guide')
  })

  it('returns unparseable values unchanged', () => {
    expect(trimUrl('not a url')).toBe('not a url')
  })
})

describe('depthLabel', () => {
  it('labels the three depth choices', () => {
    expect(depthLabel(1)).toBe('Surface')
    expect(depthLabel(2)).toBe('Balanced')
    expect(depthLabel(3)).toBe('Deep')
  })
})

describe('emptyJobMessage', () => {
  it('matches the job status', () => {
    expect(emptyJobMessage('Queued')).toBe('Waiting in queue')
    expect(emptyJobMessage('Running')).toBe('Finding the first page')
    expect(emptyJobMessage('Completed')).toBe('No pages discovered')
    expect(emptyJobMessage('Failed')).toBe('No pages discovered')
    expect(emptyJobMessage('Canceled')).toBe('No pages discovered')
  })
})

describe('progressPercent', () => {
  it('is always 100 for terminal jobs', () => {
    expect(progressPercent('Completed', 3, 25)).toBe(100)
    expect(progressPercent('Failed', 0, 25)).toBe(100)
    expect(progressPercent('Canceled', 0, 25)).toBe(100)
  })

  it('scales by pages crawled against the cap for active jobs', () => {
    expect(progressPercent('Running', 5, 25)).toBe(20)
    expect(progressPercent('Queued', 0, 25)).toBe(0)
  })

  it('caps at 100 and never divides by zero', () => {
    expect(progressPercent('Running', 30, 25)).toBe(100)
    expect(progressPercent('Running', 1, 0)).toBe(100)
  })
})
