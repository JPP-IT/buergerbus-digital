import { useCallback, useEffect, useRef, useState } from 'react'
import { Plus } from 'lucide-react'
import { useNavigate } from 'react-router-dom'
import { ui } from '../design/ui'
import { PassengerHeader } from '../features/passengers/components/PassengerHeader'
import { RentalDecisionDialog } from '../features/rentals/components/RentalDecisionDialog'
import { RentalRequestCard } from '../features/rentals/components/RentalRequestCard'
import { RentalRequestDialog } from '../features/rentals/components/RentalRequestDialog'
import { useRoleVisibility } from '../hooks/useRoleVisibility'
import { getMyRentalRequests, getRentalRequests } from '../services/rentalRequestApi'
import type { RentalRequest } from '../types/RentalRequest'

/** Guests: the own requests and their state. Disposition: all requests of the initiative, to decide them (F16). */
function MietanfragenPage() {
  const navigate = useNavigate()
  const { canManageDataCrud: isPlanning, isAdmin, isGast } = useRoleVisibility()
  const [isSideMenuOpen, setIsSideMenuOpen] = useState(false)
  const [requests, setRequests] = useState<RentalRequest[] | null>(null)
  const [loadError, setLoadError] = useState('')
  const [notice, setNotice] = useState('')
  const [isAsking, setIsAsking] = useState(false)
  const [pending, setPending] = useState<{ request: RentalRequest; decision: 'accept' | 'reject' } | null>(null)

  const load = useCallback(async () => {
    try {
      setRequests(await (isPlanning ? getRentalRequests() : getMyRentalRequests()))
      setLoadError('')
    } catch (error) {
      setLoadError(error instanceof Error ? error.message : 'Die Mietanfragen konnten nicht geladen werden.')
    }
  }, [isPlanning])

  useEffect(() => { void load() }, [load])

  // The button that opened the dialog goes with the decision, and on a phone the page may be scrolled down to it.
  const noticeRef = useRef<HTMLParagraphElement>(null)
  const isDialogOpen = isAsking || pending !== null
  useEffect(() => {
    if (notice && !isDialogOpen) noticeRef.current?.focus()
  }, [notice, isDialogOpen])

  const open = requests?.filter((request) => request.status === 'Offen') ?? []
  const decided = requests?.filter((request) => request.status !== 'Offen') ?? []

  const renderCards = (items: RentalRequest[]) => (
    <ul className="space-y-3">
      {items.map((request) => (
        <li key={request.id}>
          <RentalRequestCard
            request={request}
            isPlanning={isPlanning}
            showInitiative={isAdmin}
            onDecide={(chosen, decision) => { setNotice(''); setPending({ request: chosen, decision }) }}
          />
        </li>
      ))}
    </ul>
  )

  return (
    <main className="min-h-screen bg-slate-100 text-slate-900">
      <PassengerHeader
        isSideMenuOpen={isSideMenuOpen}
        onCloseSideMenu={() => setIsSideMenuOpen(false)}
        onOpenProfile={() => navigate(isGast ? '/dashboard' : '/profil')}
        onOpenSideMenu={() => setIsSideMenuOpen(true)}
      />

      <div className="p-3 sm:p-4 lg:p-6">
        <section className="overflow-hidden rounded-2xl border border-slate-200 bg-white shadow-sm sm:rounded-3xl">
          <div className="flex flex-col gap-4 border-b border-slate-200 p-4 sm:flex-row sm:items-center sm:justify-between sm:p-6">
            <div className="min-w-0">
              <h1 className="break-words text-2xl font-bold tracking-tight text-slate-800 sm:text-4xl">{isPlanning ? 'Mietanfragen' : 'Meine Mietanfragen'}</h1>
              <p className="mt-2 text-sm text-slate-600">
                {isPlanning
                  ? 'Gäste möchten ein Fahrzeug mieten. Beim Annehmen kannst du Fahrzeug und Zeitraum ändern, danach steht die Vermietung im Kalender.'
                  : 'Hier siehst du, was aus deinen Anfragen geworden ist.'}
              </p>
            </div>
            {isGast ? (
              <button type="button" onClick={() => { setNotice(''); setIsAsking(true) }} className={`inline-flex shrink-0 items-center justify-center gap-2 ${ui.primaryButton}`}>
                <Plus className="h-4 w-4 shrink-0" aria-hidden="true" />
                Mietanfrage stellen
              </button>
            ) : null}
          </div>

          <div className="space-y-6 p-4 sm:p-6">
            {notice ? <p ref={noticeRef} role="status" tabIndex={-1} className={`rounded-xl border px-4 py-3 text-sm ${ui.success}`}>{notice}</p> : null}
            {loadError ? (
              <div role="alert" className={`flex flex-col items-start gap-3 rounded-xl border px-4 py-3 text-sm ${ui.danger}`}>
                <p>{loadError}</p>
                <button type="button" onClick={() => void load()} className={ui.secondaryButton}>Erneut versuchen</button>
              </div>
            ) : null}
            {requests === null && !loadError ? <p className="text-sm text-slate-600">Mietanfragen werden geladen …</p> : null}

            {requests !== null ? (
              <>
                <section aria-labelledby="open-requests">
                  <h2 id="open-requests" className="mb-3 text-lg font-bold text-slate-800">Offen ({open.length})</h2>
                  {open.length > 0 ? renderCards(open) : <p className="text-sm text-slate-600">Es gibt keine offenen Mietanfragen.</p>}
                </section>
                {decided.length > 0 ? (
                  <section aria-labelledby="decided-requests">
                    <h2 id="decided-requests" className="mb-3 text-lg font-bold text-slate-800">Entschieden ({decided.length})</h2>
                    {renderCards(decided)}
                  </section>
                ) : null}
              </>
            ) : null}
          </div>
        </section>
      </div>

      {isAsking ? (
        <RentalRequestDialog
          onClose={() => setIsAsking(false)}
          onSent={() => {
            setIsAsking(false)
            setNotice('Deine Mietanfrage ist eingegangen. Du bekommst eine E-Mail, sobald darüber entschieden ist.')
            void load()
          }}
        />
      ) : null}
      {pending ? (
        <RentalDecisionDialog
          request={pending.request}
          decision={pending.decision}
          onClose={() => setPending(null)}
          onFailed={() => void load()}
          onDecided={(request) => {
            // The dialog of another request may be open by now.
            setPending((current) => current?.request.id === request.id ? null : current)
            setNotice(request.status === 'Angenommen'
              ? `Die Anfrage von ${request.mieter} ist angenommen. Die Vermietung steht im Kalender.`
              : `Die Anfrage von ${request.mieter} ist abgelehnt.`)
            void load()
          }}
        />
      ) : null}
    </main>
  )
}

export default MietanfragenPage
