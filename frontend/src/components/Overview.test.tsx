import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import type { DashboardViewModel } from '../hooks/useCrawlDashboard'
import { CrawlForm } from './Overview'

function dashboard(overrides: Partial<DashboardViewModel> = {}): DashboardViewModel {
  return {
    jobs: [],
    selectedJob: null,
    url: '',
    maxDepth: 2,
    submitting: false,
    error: '',
    expandedPage: null,
    linkCache: {},
    loadingLinks: {},
    apiHealthy: true,
    stats: { active: 0, pages: 0, completed: 0 },
    progress: 0,
    onNavigateHome: vi.fn(),
    onUrlChange: vi.fn(),
    onDepthChange: vi.fn(),
    onSubmitJob: vi.fn(event => event.preventDefault()),
    onOpenJob: vi.fn(),
    onCancelJob: vi.fn(),
    onToggleLinks: vi.fn(),
    onDismissError: vi.fn(),
    ...overrides,
  }
}

describe('CrawlForm', () => {
  it('reports URL edits and depth choices', async () => {
    const user = userEvent.setup()
    const model = dashboard()
    render(<CrawlForm dashboard={model} />)

    await user.type(screen.getByLabelText(/website url/i), 'x')
    expect(model.onUrlChange).toHaveBeenCalledWith('x')

    await user.click(screen.getByRole('button', { name: /deep/i }))
    expect(model.onDepthChange).toHaveBeenCalledWith(3)
  })

  it('submits through the dashboard handler and disables while submitting', async () => {
    const user = userEvent.setup()
    const model = dashboard({ url: 'https://example.com' })
    const { rerender } = render(<CrawlForm dashboard={model} />)

    await user.click(screen.getByRole('button', { name: /start crawling/i }))
    expect(model.onSubmitJob).toHaveBeenCalledTimes(1)

    rerender(<CrawlForm dashboard={dashboard({ submitting: true })} />)
    expect(screen.getByRole('button', { name: /starting crawl/i })).toBeDisabled()
  })
})
