import './App.css'
import './a11y.css'
import { JobDetails } from './components/JobDetails'
import { PageFooter, Sidebar, TopBar, WelcomeRow } from './components/Layout'
import { OverviewPanels, StatsGrid } from './components/Overview'
import { useCrawlDashboard } from './hooks/useCrawlDashboard'

/**
 * Root dashboard component. Shows the overview (stats, start form, recent
 * crawls) or, when a job is selected, its detail view. All state and polling
 * live in {@link useCrawlDashboard}.
 */
function App() {
  const dashboard = useCrawlDashboard()
  const { jobs, selectedJob, apiHealthy, error, stats, onNavigateHome, onDismissError } = dashboard

  return <div className="app-shell">
    <Sidebar selectedJob={selectedJob} apiHealthy={apiHealthy} onNavigateHome={onNavigateHome} />
    <main className="main-content">
      <TopBar selectedJob={selectedJob} />
      <div className="page-content">
        <WelcomeRow selectedJob={selectedJob} />
        {error && <div className="alert" role="alert"><span aria-hidden="true">!</span>{error}<button type="button" onClick={onDismissError} aria-label="Dismiss error">×</button></div>}
        {!selectedJob && <StatsGrid jobs={jobs} stats={stats} />}
        <div className={`dashboard-grid ${selectedJob ? 'detail-layout' : ''}`}>
          {selectedJob ? <JobDetails dashboard={dashboard} job={selectedJob} /> : <OverviewPanels dashboard={dashboard} />}
        </div>
        <PageFooter apiHealthy={apiHealthy} />
      </div>
    </main>
  </div>
}

export default App
