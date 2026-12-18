import type { JobStatus, PageStatus } from '../api/types'

/** Props for {@link StatusBadge}. */
export type StatusBadgeProps = {
  /** Job or page status to display; also selects the badge color via CSS class. */
  status: JobStatus | PageStatus
}

/**
 * Pill showing a crawl job or page status with a colored dot.
 *
 * @param props - See {@link StatusBadgeProps}.
 * @returns The status badge element.
 */
export function StatusBadge({ status }: Readonly<StatusBadgeProps>) {
  return <span className={`status-badge ${status.toLowerCase()}`}><i aria-hidden="true" />{status}</span>
}
