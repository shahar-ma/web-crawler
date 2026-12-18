import type { Job } from '../api/types'
import { depthLabel, formatDate, trimUrl } from '../format'
import type { DashboardViewModel } from '../hooks/useCrawlDashboard'
import { Icon, type IconName } from './Icon'
import { StatusBadge } from './StatusBadge'

/** Props for {@link StatCard}. */
export type StatCardProps = {
  /** Metric name shown above the value. */
  label: string
  /** Metric value, rendered with locale thousands separators. */
  value: number
  /** Icon shown in the card's colored tile. */
  icon: IconName
  /** CSS tone class coloring the icon tile (for example `blue` or `mint`). */
  tone: string
  /** Small caption under the value explaining the metric's scope. */
  note: string
}

/**
 * Single metric card in the overview stats grid.
 *
 * @param props - See {@link StatCardProps}.
 * @returns The stat card element.
 */
export function StatCard({ label, value, icon, tone, note }: Readonly<StatCardProps>) {
  return <div className="stat-card"><div className={`stat-icon ${tone}`}><Icon name={icon} /></div><span className="stat-label">{label}</span><strong className="stat-value">{value.toLocaleString()}</strong><span className="stat-note">{note}</span></div>
}

/** Props for {@link StatsGrid}. */
export type StatsGridProps = {
  /** Recent jobs; only the count is shown, as the total-jobs metric. */
  jobs: Job[]
  /** Aggregate counts computed by the dashboard hook. */
  stats: DashboardViewModel['stats']
}

/**
 * Row of four metric cards: total jobs, pages discovered, in progress,
 * and completed.
 *
 * @param props - See {@link StatsGridProps}.
 * @returns The stats grid section element.
 */
export function StatsGrid({ jobs, stats }: Readonly<StatsGridProps>) {
  return <section className="stats-grid" aria-label="Crawl metrics">
    <StatCard label="Total jobs" value={jobs.length} icon="grid" tone="blue" note="Latest 20 jobs" />
    <StatCard label="Pages discovered" value={stats.pages} icon="globe" tone="mint" note="Across recent jobs" />
    <StatCard label="In progress" value={stats.active} icon="pulse" tone="amber" note="Queued or crawling" />
    <StatCard label="Completed" value={stats.completed} icon="clock" tone="violet" note="Successful crawls" />
  </section>
}

/** Props for {@link CrawlForm}. */
export type CrawlFormProps = {
  /** Dashboard state and actions; the form uses the URL, depth, and submit members. */
  dashboard: DashboardViewModel
}

/**
 * "Start a crawl" panel: URL input, depth selector (1 to 3), and submit
 * button, all controlled by the dashboard view model.
 *
 * @param props - See {@link CrawlFormProps}.
 * @returns The start-a-crawl panel element.
 */
export function CrawlForm({ dashboard }: Readonly<CrawlFormProps>) {
  const { url, maxDepth, submitting, onSubmitJob, onUrlChange, onDepthChange } = dashboard
  return <section className="panel start-panel">
    <div className="panel-heading">
      <div><span className="panel-kicker">NEW EXPLORATION</span><h2>Start a crawl</h2></div>
      <span className="panel-icon"><Icon name="globe" /></span>
    </div>
    <p className="panel-description">Add a public website to map its pages and connections.</p>
    <form onSubmit={onSubmitJob} className="crawl-form">
      <label htmlFor="url">Website URL</label>
      <div className="input-wrap"><span className="input-prefix" aria-hidden="true">↗</span><input id="url" type="url" required maxLength={2048} placeholder="https://example.com" value={url} onChange={event => onUrlChange(event.target.value)} /></div>
      <label htmlFor="depth">Maximum crawl depth <span className="label-hint">How many clicks to follow</span></label>
      <div className="depth-control" id="depth" role="group" aria-label="Maximum crawl depth">
        {[1, 2, 3].map(depth => <button key={depth} type="button" aria-pressed={maxDepth === depth} className={maxDepth === depth ? 'depth-option selected' : 'depth-option'} onClick={() => onDepthChange(depth)}><span>{depth}</span><small>{depthLabel(depth)}</small></button>)}
      </div>
      <div className="crawl-note"><span aria-hidden="true">i</span> Crawls are limited to 25 pages, same-site redirects, and public hosts. robots.txt is honoured.</div>
      <button type="submit" className="primary-button" disabled={submitting}><Icon name="plus" size={17} />{submitting ? 'Starting crawl…' : 'Start crawling'}<Icon name="arrow" size={16} /></button>
    </form>
  </section>
}

/** Props for {@link RecentJobs}. */
export type RecentJobsProps = {
  /** Recent jobs to list, newest first; an empty list shows the empty state. */
  jobs: Job[]
  /**
   * Opens a job's details view.
   * @param id - Id of the clicked job.
   */
  onOpenJob: (id: string) => void
}

/**
 * "Recent crawls" panel listing recent jobs as clickable rows with status
 * badges, or an empty state before the first crawl.
 *
 * @param props - See {@link RecentJobsProps}.
 * @returns The recent-crawls panel element.
 */
export function RecentJobs({ jobs, onOpenJob }: Readonly<RecentJobsProps>) {
  return <section className="panel recent-panel" id="jobs">
    <div className="panel-heading">
      <div><span className="panel-kicker">YOUR ACTIVITY</span><h2>Recent crawls</h2></div>
      <span className="recent-count">{jobs.length} {jobs.length === 1 ? 'job' : 'jobs'}</span>
    </div>
    {jobs.length === 0 ? <div className="empty-state"><div className="empty-icon"><Icon name="globe" size={22} /></div><strong>Your crawl history starts here</strong><p>Start your first crawl to see its results and progress.</p></div> :
      <div className="job-list">
        {jobs.map(job => <button type="button" className="job-row" key={job.id} onClick={() => onOpenJob(job.id)}>
          <span className="job-favicon"><Icon name="globe" size={17} /></span>
          <span className="job-main"><strong>{trimUrl(job.rootUrl)}</strong><small>{formatDate(job.createdAt)} · {job.pagesCrawled} {job.pagesCrawled === 1 ? 'page' : 'pages'}</small></span>
          <StatusBadge status={job.status} /><Icon name="chevron" size={17} />
        </button>)}
      </div>}
  </section>
}

/** Props for {@link OverviewPanels}. */
export type OverviewPanelsProps = {
  /** Dashboard state and actions passed through to both panels. */
  dashboard: DashboardViewModel
}

/**
 * The two overview panels side by side: {@link CrawlForm} and
 * {@link RecentJobs}.
 *
 * @param props - See {@link OverviewPanelsProps}.
 * @returns Both panel elements as a fragment.
 */
export function OverviewPanels({ dashboard }: Readonly<OverviewPanelsProps>) {
  return <>
    <CrawlForm dashboard={dashboard} />
    <RecentJobs jobs={dashboard.jobs} onOpenJob={dashboard.onOpenJob} />
  </>
}
