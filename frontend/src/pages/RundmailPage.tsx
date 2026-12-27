import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { BroadcastForm } from '../features/broadcasts/components/BroadcastForm'
import { BroadcastHistory } from '../features/broadcasts/components/BroadcastHistory'
import { PassengerHeader } from '../features/passengers/components/PassengerHeader'
import { useRoleVisibility } from '../hooks/useRoleVisibility'

/** One mail to many people, and what became of the earlier ones (F17). */
function RundmailPage() {
  const navigate = useNavigate()
  const { isAdmin } = useRoleVisibility()
  const [isSideMenuOpen, setIsSideMenuOpen] = useState(false)
  // Counts what was sent here, so that the list begins anew each time.
  const [tries, setTries] = useState(0)

  return (
    <main className="min-h-screen bg-slate-100 text-slate-900">
      <PassengerHeader
        isSideMenuOpen={isSideMenuOpen}
        onCloseSideMenu={() => setIsSideMenuOpen(false)}
        onOpenProfile={() => navigate('/profil')}
        onOpenSideMenu={() => setIsSideMenuOpen(true)}
      />

      <div className="p-3 narrow:p-2 sm:p-4 lg:p-6">
        <section className="overflow-hidden rounded-2xl border border-slate-200 bg-white shadow-sm sm:rounded-3xl">
          <div className="border-b border-slate-200 p-4 narrow:p-3 sm:p-6">
            <h1 className="break-words text-2xl font-bold tracking-tight text-slate-800 sm:text-4xl">Rundmail</h1>
            <p className="mt-2 text-sm text-slate-600">
              {isAdmin
                ? 'Schreibe allen, bestimmten Rollen oder einzelnen Personen eine E-Mail.'
                : 'Schreibe deiner Initiative eine E-Mail: allen, bestimmten Rollen oder einzelnen Personen.'}
            </p>
          </div>
          <div className="grid grid-cols-1 items-start gap-6 p-4 narrow:p-2 sm:p-6 xl:grid-cols-2">
            <BroadcastForm onTried={() => setTries((count) => count + 1)} />
            <BroadcastHistory key={tries} />
          </div>
        </section>
      </div>
    </main>
  )
}

export default RundmailPage
