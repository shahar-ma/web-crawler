import type { Job } from '../api/types'
import { Icon } from './Icon'

/** Props for {@link Sidebar}. */
export type SidebarProps = {
  /** Job open in the details view, or `null` on the overview; drives nav highlighting. */
  selectedJob: Job | null
  /** True when the API last answered its health check; drives the system-status card. */
  apiHealthy: boolean
  /** Returns to the overview; wired to the brand button and both nav items. */
  onNavigateHome: () => void
}

/**
 * Left navigation rail: brand button, workspace nav, and API system status.
 *
 * @param props - See {@link SidebarProps}.
 * @returns The sidebar element.
 */
export function Sidebar({ selectedJob, apiHealthy, onNavigateHome }: Readonly<SidebarProps>) {
  return <aside className="sidebar">
    <button type="button" className="brand" onClick={onNavigateHome}>
      <span className="brand-mark"><Icon name="pulse" size={21} /></span>
      <span>url<span className="brand-light">crawler</span><small>CRAWL CONTROL</small></span>
    </button>
    <div className="side-label">WORKSPACE</div>
    <nav className="side-nav" aria-label="Main navigation">
      <button type="button" className={`nav-item ${selectedJob ? '' : 'active'}`} aria-current={selectedJob ? undefined : 'page'} onClick={onNavigateHome}><Icon name="grid" /> Overview</button>
      <button type="button" className="nav-item" onClick={onNavigateHome}><Icon name="globe" /> Crawl jobs</button>
    </nav>
    <div className="sidebar-bottom">
      <div className="system-card" role="status">
        <span className={`status-dot ${apiHealthy ? '' : 'offline'}`} aria-hidden="true" />
        <div><strong>System status</strong><small>{apiHealthy ? 'API & database online' : 'Waiting for API connection'}</small></div>
      </div>
      <div className="sidebar-foot">A focused workspace for the open web.<br /><span>UrlCrawler · 1.0</span></div>
    </div>
  </aside>
}

/** Props for {@link TopBar}. */
export type TopBarProps = {
  /** Job open in the details view, or `null` on the overview; selects the breadcrumb label. */
  selectedJob: Job | null
}

/**
 * Top bar with the workspace breadcrumb and live-updates indicator.
 *
 * @param props - See {@link TopBarProps}.
 * @returns The header element.
 */
export function TopBar({ selectedJob }: Readonly<TopBarProps>) {
  return <header className="topbar">
    <nav className="breadcrumbs" aria-label="Breadcrumb"><span>Workspace</span><Icon name="chevron" size={14} /><strong aria-current="page">{selectedJob ? 'Job details' : 'Overview'}</strong></nav>
    <div className="topbar-right"><span className="live-indicator"><i aria-hidden="true" /> Live updates</span><span className="avatar" aria-hidden="true">US</span></div>
  </header>
}

/** Props for {@link WelcomeRow}. */
export type WelcomeRowProps = {
  /** Job open in the details view, or `null` on the overview; selects heading and subtext. */
  selectedJob: Job | null
}

/**
 * Page heading row: overview greeting, or the selected job's root URL in
 * the details view, plus a link to the Swagger API reference.
 *
 * @param props - See {@link WelcomeRowProps}.
 * @returns The heading section element.
 */
export function WelcomeRow({ selectedJob }: Readonly<WelcomeRowProps>) {
  return <section className="welcome-row">
    <div>
      <div className="eyebrow"><span className="eyebrow-line" /> CRAWL CONSOLE</div>
      <h1>{selectedJob ? 'Crawl details' : 'Good crawling starts here.'}</h1>
      <p>{selectedJob ? selectedJob.rootUrl : 'Explore a domain, follow its internal links, and see what connects.'}</p>
    </div>
    <a className="docs-link" href="/swagger" target="_blank" rel="noreferrer">API reference <Icon name="external" size={15} /></a>
  </section>
}

/** Props for {@link PageFooter}. */
export type PageFooterProps = {
  /** True when the API last answered its health check; drives the footer health text. */
  apiHealthy: boolean
}

/**
 * Page footer with the product name and API/SQL health summary.
 *
 * @param props - See {@link PageFooterProps}.
 * @returns The footer element.
 */
export function PageFooter({ apiHealthy }: Readonly<PageFooterProps>) {
  return <footer className="page-footer"><span>UrlCrawler <i>·</i> JOB-BASED WEB CRAWLER</span><span><span className={`footer-dot ${apiHealthy ? '' : 'offline'}`} aria-hidden="true" /> API &amp; SQL {apiHealthy ? 'healthy' : 'unavailable'}</span></footer>
}
