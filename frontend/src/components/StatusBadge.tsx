import type { JobStatus, PageStatus } from '../api/types'

export function StatusBadge({ status }: Readonly<{ status: JobStatus | PageStatus }>) {
  return <span className={`status-badge ${status.toLowerCase()}`}><i aria-hidden="true" />{status}</span>
}
