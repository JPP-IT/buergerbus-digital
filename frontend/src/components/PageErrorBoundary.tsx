import { Component, useState, type ReactNode } from 'react'
import { Menu } from 'lucide-react'
import { useAuth } from '../context/AuthContext'
import { ui } from '../design/ui'
import ProtectedSideMenu from './ProtectedSideMenu'

// The header of a page belongs to its files, so this has one of its own: the other pages stay within reach.
function MissingPage() {
  const { currentUser } = useAuth()
  const [isSideMenuOpen, setIsSideMenuOpen] = useState(false)

  return (
    <main className="min-h-screen bg-slate-100 text-slate-900">
      {currentUser ? (
        <header className="border-b border-slate-200 bg-white/95 px-4 py-3 shadow-sm backdrop-blur sm:px-6">
          <button
            type="button"
            onClick={() => setIsSideMenuOpen(true)}
            className="inline-flex h-11 w-11 items-center justify-center rounded-xl border border-slate-200 text-slate-600 transition hover:bg-slate-50 focus:outline-none focus-visible:ring-2 focus-visible:ring-[#0053a0]/40"
            aria-label="Navigation öffnen"
          >
            <Menu className="h-5 w-5" aria-hidden="true" />
          </button>
        </header>
      ) : null}

      <div className="p-3 sm:p-4 lg:p-6">
        <section role="alert" className="flex flex-col items-start gap-3 rounded-2xl border border-slate-200 bg-white p-4 shadow-sm sm:rounded-3xl sm:p-6">
          <h1 className="text-xl font-bold text-slate-800 sm:text-2xl">Die Seite konnte nicht geladen werden</h1>
          <p className="text-sm text-slate-700">Lade sie neu. Klappt es dann immer noch nicht, versuche es etwas später noch einmal.</p>
          <button type="button" onClick={() => window.location.reload()} className={ui.primaryButton}>Neu laden</button>
        </section>
      </div>

      {currentUser ? <ProtectedSideMenu isOpen={isSideMenuOpen} onClose={() => setIsSideMenuOpen(false)} /> : null}
    </main>
  )
}

type PageErrorBoundaryProps = { page: string; children: ReactNode }
type PageErrorBoundaryState = { hasFailed: boolean }

/** Without it a page that cannot be shown would leave nothing but an empty window. */
class PageErrorBoundary extends Component<PageErrorBoundaryProps, PageErrorBoundaryState> {
  state: PageErrorBoundaryState = { hasFailed: false }

  static getDerivedStateFromError(): PageErrorBoundaryState {
    return { hasFailed: true }
  }

  componentDidUpdate(previousProps: PageErrorBoundaryProps, previousState: PageErrorBoundaryState) {
    // The message belongs to one page only. Whoever goes on gets the next one.
    if (previousState.hasFailed && previousProps.page !== this.props.page) this.setState({ hasFailed: false })
  }

  render() {
    return this.state.hasFailed ? <MissingPage /> : this.props.children
  }
}

export default PageErrorBoundary
