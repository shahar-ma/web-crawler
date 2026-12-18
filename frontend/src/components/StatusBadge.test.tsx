import { render, screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { StatusBadge } from './StatusBadge'

describe('StatusBadge', () => {
  it('shows the status text with a status color class', () => {
    render(<StatusBadge status="Running" />)
    const badge = screen.getByText('Running')
    expect(badge).toBeInTheDocument()
    expect(badge).toHaveClass('status-badge', 'running')
  })

  it('renders page statuses too', () => {
    render(<StatusBadge status="Skipped" />)
    expect(screen.getByText('Skipped')).toHaveClass('skipped')
  })
})
