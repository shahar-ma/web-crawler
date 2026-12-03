import type { Job } from '../api/types'
import { depthLabel, formatDate, trimUrl } from '../format'
import type { DashboardViewModel } from '../hooks/useCrawlDashboard'
import { Icon, type IconName } from './Icon'
import { StatusBadge } from './StatusBadge'

export function StatCard({ label, value, icon, tone, note }: Readonly<{ label: string; value: number; icon: IconName; tone: string; note: string }>) {
  return <div className="stat-card"><div className={`stat-icon ${tone}`}><Icon name={icon} /></div><span className="stat-label">{label}</span><strong className="stat-value">{value.toLocaleString()}</strong><span className="stat-note">{note}</span></div>
}

export function StatsGrid({ jobs, stats }: Readonly<{ jobs: Job[]; stats: DashboardViewModel['stats'] }>) {
  return <section className="stats-grid" aria-label="Crawl metrics">
    <StatCard label="Total jobs" value={jobs.length} icon="grid" tone="blue" note="Latest 20 jobs" />
    <StatCard label="Pages discovered" value={stats.pages} icon="globe" tone="mint" note="Across recent jobs" />
    <StatCard label="In progress" value={stats.active} icon="pulse" tone="amber" note="Queued or crawling" />
    <StatCard label="Completed" value={stats.completed} icon="clock" tone="violet" note="Successful crawls" />
  </section>
}

export function CrawlForm({ dashboard }: Readonly<{ dashboard: DashboardViewModel }>) {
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

export function RecentJobs({ jobs, onOpenJob }: Readonly<{ jobs: Job[]; onOpenJob: (id: string) => void }>) {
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

export function OverviewPanels({ dashboard }: Readonly<{ dashboard: DashboardViewModel }>) {
  return <>
    <CrawlForm dashboard={dashboard} />
    <RecentJobs jobs={dashboard.jobs} onOpenJob={dashboard.onOpenJob} />
  </>
}
