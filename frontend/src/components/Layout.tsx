import type { Job } from '../api/types'
import { Icon } from './Icon'

export function Sidebar({ selectedJob, apiHealthy, onNavigateHome }: Readonly<{
  selectedJob: Job | null
  apiHealthy: boolean
  onNavigateHome: () => void
}>) {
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

export function TopBar({ selectedJob }: Readonly<{ selectedJob: Job | null }>) {
  return <header className="topbar">
    <nav className="breadcrumbs" aria-label="Breadcrumb"><span>Workspace</span><Icon name="chevron" size={14} /><strong aria-current="page">{selectedJob ? 'Job details' : 'Overview'}</strong></nav>
    <div className="topbar-right"><span className="live-indicator"><i aria-hidden="true" /> Live updates</span><span className="avatar" aria-hidden="true">US</span></div>
  </header>
}

export function WelcomeRow({ selectedJob }: Readonly<{ selectedJob: Job | null }>) {
  return <section className="welcome-row">
    <div>
      <div className="eyebrow"><span className="eyebrow-line" /> CRAWL CONSOLE</div>
      <h1>{selectedJob ? 'Crawl details' : 'Good crawling starts here.'}</h1>
      <p>{selectedJob ? selectedJob.rootUrl : 'Explore a domain, follow its internal links, and see what connects.'}</p>
    </div>
    <a className="docs-link" href="/swagger" target="_blank" rel="noreferrer">API reference <Icon name="external" size={15} /></a>
  </section>
}

export function PageFooter({ apiHealthy }: Readonly<{ apiHealthy: boolean }>) {
  return <footer className="page-footer"><span>UrlCrawler <i>·</i> JOB-BASED WEB CRAWLER</span><span><span className={`footer-dot ${apiHealthy ? '' : 'offline'}`} aria-hidden="true" /> API &amp; SQL {apiHealthy ? 'healthy' : 'unavailable'}</span></footer>
}
