import { useCallback, useEffect, useRef, useState } from 'react'
import { AnswerInSight } from '../../../components/AnswerInSight'
import { DialogFrame } from '../../../components/dialogs/DialogFrame'
import { ui } from '../../../design/ui'
import { useRoleVisibility } from '../../../hooks/useRoleVisibility'
import { getNotificationDetails, getNotifications } from '../../../services/notifications'
import type { NotificationDetails, NotificationRecipient, NotificationSummary, PagedNotifications } from '../../../types/Notifications'
import { formatMoment } from '../../../utils/berlinTime'
import { countOf } from '../../../utils/count'
import { RentalError } from '../../rentals/components/RentalDialog'

const recipientStates: Record<string, string> = { Pending: 'wartet', Sent: 'gesendet', Failed: 'nicht gesendet' }

// The reason of a failure says whether the mail was not sent or whether nobody knows. Whoever reads "not sent" writes again.
const describeRecipient = ({ status, errorMessage }: NotificationRecipient) => (status === 'Failed' && errorMessage) || (recipientStates[status] ?? status)

function stateOf({ recipientCount, sentCount, failedCount }: NotificationSummary) {
  if (sentCount + failedCount < recipientCount) return { label: 'Wird versendet', look: ui.attention }
  return failedCount === 0 ? { label: 'Gesendet', look: ui.success } : { label: 'Mit Fehlern', look: ui.danger }
}

/** The broadcasts that were sent: for the disposition those of its initiative, for the administration all of them (F17). */
export function BroadcastHistory() {
  const [result, setResult] = useState<PagedNotifications | null>(null)
  const [error, setError] = useState('')
  const [opened, setOpened] = useState<NotificationSummary | null>(null)
  // The first load answers no button. After sending, its message would take the page away from the one that the mail is queued.
  const [isAsked, setIsAsked] = useState(false)
  const refresh = useRef<HTMLButtonElement>(null)

  // The page asked for last. An older answer that arrives after it is left out.
  const wanted = useRef({ page: 1 })

  const load = useCallback(async (page: number) => {
    const request = { page }
    wanted.current = request
    // Otherwise the message of the last try would stay as if it were the answer to this one.
    setError('')
    try {
      const loaded = await getNotifications(page, 25, '', 'GeneralInfo')
      if (wanted.current !== request) return
      setResult(loaded)
    } catch (failure) {
      if (wanted.current === request) setError(failure instanceof Error ? failure.message : 'Die gesendeten Rundmails konnten nicht geladen werden.')
    }
  }, [])

  useEffect(() => { void load(1) }, [load])

  const ask = (page: number) => { setIsAsked(true); void load(page) }
  function tryAgain() {
    // The pressed button goes with its message, and the focus with it.
    refresh.current?.focus({ preventScroll: true })
    ask(wanted.current.page)
  }

  const message = error ? <RentalError onRetry={tryAgain}>{error}</RentalError> : null

  return (
    <section aria-labelledby="sent-broadcasts" className="rounded-2xl border border-slate-200 p-4 narrow:p-3 sm:p-5">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 id="sent-broadcasts" className="text-xl font-bold text-slate-800">Gesendete Rundmails</h2>
        <button ref={refresh} type="button" onClick={() => ask(result?.page ?? 1)} className={ui.secondaryButton}>Aktualisieren</button>
      </div>
      <div className="mt-4 space-y-3">
        {message && isAsked ? <AnswerInSight>{message}</AnswerInSight> : message}
        {result === null && !error ? <p className="text-sm text-slate-600">Rundmails werden geladen …</p> : null}
        {result?.totalCount === 0 ? <p className="text-sm text-slate-600">Es wurde noch keine Rundmail gesendet.</p> : null}
        <ul className="space-y-3">
          {result?.items.map((item) => {
            const state = stateOf(item)
            return (
              <li key={item.id} className="rounded-xl border border-slate-200 p-4 text-sm text-slate-700 narrow:p-2">
                <div className="flex flex-wrap items-start justify-between gap-2">
                  <h3 className="min-w-0 break-words font-bold text-slate-800">{item.subject}</h3>
                  <span className={`shrink-0 rounded-full border px-3 py-1 text-xs font-semibold ${state.look}`}>{state.label}</span>
                </div>
                <p className="mt-2 break-words">{formatMoment(item.createdAt)} · {item.recipientGroup}</p>
                <p className="mt-1">
                  {item.sentCount} von {countOf(item.recipientCount, 'E-Mail', 'E-Mails')} gesendet{item.failedCount > 0 ? `, ${item.failedCount} gescheitert oder unklar` : ''}
                </p>
                <button type="button" onClick={() => setOpened(item)} aria-label={`Details zu ${item.subject}`} className={`mt-3 ${ui.secondaryButton}`}>Details</button>
              </li>
            )
          })}
        </ul>
        {result && result.totalCount > result.pageSize ? (
          <div className="flex flex-wrap items-center gap-3 text-sm text-slate-700">
            <button type="button" disabled={result.page === 1} onClick={() => ask(result.page - 1)} className={ui.secondaryButton}>Neuere</button>
            <span>Seite {result.page} von {Math.ceil(result.totalCount / result.pageSize)}</span>
            <button type="button" disabled={result.page * result.pageSize >= result.totalCount} onClick={() => ask(result.page + 1)} className={ui.secondaryButton}>Ältere</button>
          </div>
        ) : null}
      </div>
      {opened ? <BroadcastDetails id={opened.id} onClose={() => setOpened(null)} /> : null}
    </section>
  )
}

function BroadcastDetails({ id, onClose }: { id: string; onClose: () => void }) {
  const { isAdmin } = useRoleVisibility()
  const [details, setDetails] = useState<NotificationDetails | null>(null)
  const [error, setError] = useState('')

  const load = useCallback(async () => {
    setError('')
    try {
      setDetails(await getNotificationDetails(id))
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : 'Die Rundmail konnte nicht geladen werden.')
    }
  }, [id])

  useEffect(() => { void load() }, [load])

  // The server names nobody of another initiative to the disposition, and does not tell the difference.
  const unknownSender = isAdmin ? 'nicht mehr vorhanden' : 'nicht mehr vorhanden oder in einer anderen Initiative'

  return (
    <DialogFrame title="Rundmail" onClose={onClose}>
      <div className="min-h-0 flex-1 overflow-y-auto px-4 py-4 text-sm text-slate-800 sm:px-6">
        {error ? <RentalError onRetry={() => void load()}>{error}</RentalError> : null}
        {details === null && !error ? <p>Rundmail wird geladen …</p> : null}
        {details ? (
          <>
            <dl className="space-y-3">
              {[
                ['Betreff', details.subject],
                ['Nachricht', details.message],
                ['Gesendet von', details.createdByName ?? unknownSender],
                ['Gesendet am', formatMoment(details.createdAt)],
                ['Auswahl', details.recipientGroup],
              ].map(([label, value]) => (
                <div key={label}>
                  <dt className="text-xs font-semibold text-slate-600">{label}</dt>
                  <dd className="mt-0.5 whitespace-pre-line break-words">{value}</dd>
                </div>
              ))}
            </dl>
            <h3 className="mt-5 font-bold">Empfänger ({details.recipients.length})</h3>
            <ul aria-label="Empfänger" className="mt-2 rounded-xl border border-slate-200">
              {[...details.recipients].sort((left, right) => left.displayName.localeCompare(right.displayName, 'de')).map((recipient) => (
                <li key={recipient.id} className="border-b border-slate-100 px-3 py-2 last:border-b-0">
                  <span className="break-words font-medium">{recipient.displayName}</span>
                  <span className="break-all text-slate-600"> · {recipient.email}</span>
                  <span className="block text-slate-600">{describeRecipient(recipient)}</span>
                </li>
              ))}
            </ul>
          </>
        ) : null}
      </div>
      <div className="flex shrink-0 flex-col border-t border-slate-200 px-4 py-3 pb-[calc(env(safe-area-inset-bottom)+12px)] sm:flex-row sm:justify-end sm:px-6">
        <button type="button" onClick={onClose} className={ui.secondaryButton}>Schließen</button>
      </div>
    </DialogFrame>
  )
}
