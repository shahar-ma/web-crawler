import { describe, expect, it } from 'vitest'
import { isActive, type JobStatus } from './types'

describe('isActive', () => {
  it.each<[JobStatus, boolean]>([
    ['Queued', true],
    ['Running', true],
    ['Completed', false],
    ['Failed', false],
    ['Canceled', false],
  ])('%s -> %s', (status, expected) => {
    expect(isActive({ status })).toBe(expected)
  })
})
