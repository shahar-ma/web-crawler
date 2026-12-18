import { isActive, type CrawlLink, type Job, type Page } from '../api/types'
import { emptyJobMessage, formatDate, trimUrl } from '../format'
import type { DashboardViewModel } from '../hooks/useCrawlDashboard'
import { Icon } from './Icon'
import { StatusBadge } from './StatusBadge'

/** Props for {@link JobDetails}. */
export type JobDetailsProps = {
  /** Dashboard state and actions; supplies progress, link expansion, and cancellation. */
  dashboard: DashboardViewModel
  /** The job being inspected, including its discovered pages. */
  job: Job
}

/**
 * Job details panel: status and cancel action, start time, depth limit,
 * page count with progress bar, failure reason, and the discovered-pages
 * list with expandable per-page links.
 *
 * @param props - See {@link JobDetailsProps}.
 * @returns The results panel element.
 */
export function JobDetails({ dashboard, job }: Readonly<JobDetailsProps>) {
  const pages = job.pages ?? []
  return <section className="panel results-panel">
    <div className="results-heading">
      <div><span className="panel-kicker">JOB {job.id.slice(0, 8).toUpperCase()}</span><h2>Discovered pages</h2></div>
      <div className="results-actions"><StatusBadge status={job.status} />{isActive(job) && <button type="button" className="quiet-button danger" onClick={dashboard.onCancelJob}>Cancel crawl</button>}</div>
    </div>
    <div className="job-overview">
      <div><span>STARTED</span><strong>{job.startedAt ? formatDate(job.startedAt) : 'Waiting for worker'}</strong></div>
      <div><span>DEPTH LIMIT</span><strong>{job.maxDepth} levels</strong></div>
      <div><span>PAGES FOUND</span><strong>{job.pagesCrawled} <small>/ {job.maxPages}</small></strong></div>
      <div className="progress-track" role="progressbar" aria-label="Crawl progress" aria-valuemin={0} aria-valuemax={100} aria-valuenow={Math.round(dashboard.progress)}><span style={{ width: `${dashboard.progress}%` }} /></div>
    </div>
    {job.failureReason && <div className="failure-note" role="alert">{job.failureReason}</div>}
    <PageList pages={pages} expandedPage={dashboard.expandedPage} links={dashboard.linkCache} loadingLinks={dashboard.loadingLinks} onToggle={dashboard.onToggleLinks} />
    {pages.length === 0 && <div className="empty-pages"><span className="loading-orbit" aria-hidden="true" /><strong>{emptyJobMessage(job.status)}</strong><p>Results will appear here as the worker processes this job.</p></div>}
  </section>
}

/** Props for {@link PageList}. */
type PageListProps = {
  /** Pages discovered by the job; an empty list renders nothing. */
  pages: Page[]
  /** Id of the page whose links are expanded, or `null`. */
  expandedPage: string | null
  /** Links already fetched per page id. */
  links: Record<string, CrawlLink[]>
  /** True per page id while that page's links are being fetched. */
  loadingLinks: Record<string, boolean>
  /**
   * Expands or collapses a page's link list.
   * @param page - The page whose links are toggled.
   */
  onToggle: (page: Page) => void
}

/**
 * Table-like list of a job's discovered pages, one {@link PageEntry} each.
 *
 * @param props - See {@link PageListProps}.
 * @returns The page list element, or `null` when there are no pages yet.
 */
function PageList({ pages, expandedPage, links, loadingLinks, onToggle }: Readonly<PageListProps>) {
  if (pages.length === 0) return null
  return <div className="page-list">
    <div className="page-list-header" aria-hidden="true"><span>PAGE / TITLE</span><span>DEPTH</span><span>LINKS</span><span>DOMAIN RATIO</span><span>STATUS</span></div>
    {pages.map(page => <PageEntry key={page.id} page={page} expanded={expandedPage === page.id}
      links={links[page.id]} loading={loadingLinks[page.id] === true} onToggle={onToggle} />)}
  </div>
}

/** Props for {@link PageEntry}. */
type PageEntryProps = {
  /** The discovered page this row describes. */
  page: Page
  /** True when this page's link list is expanded. */
  expanded: boolean
  /** Links fetched for this page, or `undefined` if not fetched yet. */
  links: CrawlLink[] | undefined
  /** True while this page's links are being fetched. */
  loading: boolean
  /**
   * Expands or collapses this page's link list.
   * @param page - This row's page.
   */
  onToggle: (page: Page) => void
}

/**
 * One discovered-page row: title and URL indented by depth, link counts
 * with an expand toggle, internal-link ratio, and status, plus the
 * expanded list of internal/external links when open.
 *
 * @param props - See {@link PageEntryProps}.
 * @returns The page entry element.
 */
function PageEntry({ page, expanded, links, loading, onToggle }: Readonly<PageEntryProps>) {
  const panelId = `links-${page.id}`
  const pageLinks = links ?? []
  return <div className="page-entry">
    <div className={`page-row ${expanded ? 'expanded' : ''}`}>
      <div className="page-url-cell" style={{ paddingLeft: 12 + page.depth * 22 }}>
        <span className={`page-node ${page.depth === 0 ? 'root' : ''}`} aria-hidden="true" />
        <span className="page-title-wrap"><strong title={page.url}>{page.title || trimUrl(page.url)}</strong><small title={page.url}>{page.url}</small></span>
      </div>
      <span className="depth-cell">L{page.depth}</span>
      <button type="button" className="links-button" onClick={() => onToggle(page)} disabled={page.totalLinks === 0}
        aria-expanded={expanded} aria-controls={panelId} aria-label={`${page.internalLinks} internal of ${page.totalLinks} links, show discovered links`}
        title="Show discovered links">{page.internalLinks}<span> / {page.totalLinks}</span></button>
      <span className="ratio-cell">{page.domainLinkRatio.toLocaleString(undefined, { style: 'percent', maximumFractionDigits: 0 })}</span>
      <StatusBadge status={page.status} />
    </div>
    {page.error && <div className="page-error">{page.error}</div>}
    {expanded && <div className="link-details" id={panelId}>
      {loading && !links && <span>Loading links…</span>}
      {!loading && pageLinks.length === 0 && <span>No links on this page.</span>}
      {pageLinks.map((link, index) =>
        <a key={`${link.targetUrl}-${index}`} href={link.targetUrl} target="_blank" rel="noreferrer" className={link.isInternal ? 'internal-link' : 'external-link'}><span>{link.isInternal ? 'INTERNAL' : 'EXTERNAL'}</span><strong>{link.anchorText || link.targetUrl}</strong><Icon name="external" size={13} /></a>)}
    </div>}
  </div>
}
