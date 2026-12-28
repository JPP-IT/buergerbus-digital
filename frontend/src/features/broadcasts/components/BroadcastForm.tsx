import { useCallback, useEffect, useId, useMemo, useRef, useState } from 'react'
import { Send } from 'lucide-react'
import { AnswerInSight } from '../../../components/AnswerInSight'
import { INPUT_LIMITS } from '../../../config/inputLimits'
import { ui } from '../../../design/ui'
import { useRoleVisibility } from '../../../hooks/useRoleVisibility'
import { getBroadcastRecipients, sendNotification } from '../../../services/notifications'
import type { BroadcastRecipient, NotificationRecipientRole, SendNotificationRequest } from '../../../types/Notifications'
import { countOf } from '../../../utils/count'
import { createId } from '../../../utils/createId'
import { RentalDialog, RentalError } from '../../rentals/components/RentalDialog'
import { allRoles, findMissingChoice, findReached, listNames, nobody, roleNames, sortByName, toRecipients, type RecipientChoice } from '../recipients'
import { RecipientPicker } from './RecipientPicker'

const radioClass = 'mt-0.5 h-5 w-5 shrink-0 accent-[#0053a0]'

// In milliseconds. The systems count two clicks as one double click for up to half a second, and not everybody is that fast.
const DOUBLE_TAP = 700

const messageOf = (failure: unknown, fallback: string) => failure instanceof Error ? failure.message : fallback

type BroadcastFormProps = {
  // Also after a failure: the mail may have been queued although the answer was lost.
  onTried: () => void
}

/** Writes one mail to many people (F17). The disposition reaches its own initiative, the administration everybody. */
export function BroadcastForm({ onTried }: BroadcastFormProps) {
  const { isAdmin } = useRoleVisibility()
  const fieldId = useId()
  const [people, setPeople] = useState<BroadcastRecipient[] | null>(null)
  const [loadError, setLoadError] = useState('')
  // An initiative stays here even if nobody in it is active any more. Otherwise the choice would look like all of them.
  const [initiatives, setInitiatives] = useState<[number, string][]>([])
  const [choice, setChoice] = useState<RecipientChoice>(nobody)
  const [subject, setSubject] = useState('')
  const [message, setMessage] = useState('')
  const [isConfirming, setIsConfirming] = useState(false)
  const [counting, setCounting] = useState<'running' | 'done' | 'failed'>('running')
  const [isSending, setIsSending] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')

  // The mail of the last try. The same mail keeps its id, so that another try after a lost answer does not send it twice.
  const lastTry = useRef<{ id: string; mail: SendNotificationRequest } | null>(null)
  // Counts how often the people were asked for. An older answer would bring back somebody who is gone.
  const asked = useRef(0)
  const heading = useRef<HTMLHeadingElement>(null)
  // Counts how often the summary was opened or closed, so that an answer for an earlier one is left out.
  const summary = useRef(0)

  const load = useCallback(async () => {
    const request = ++asked.current
    const loaded = sortByName(await getBroadcastRecipients())
    if (asked.current !== request) return loaded
    const isThere = (userId: number) => loaded.some((person) => person.id === userId)
    setPeople(loaded)
    setInitiatives((current) => [...new Map([...current, ...loaded.map((person): [number, string] => [person.initiativeId, person.initiativeName ?? `Initiative ${person.initiativeId}`])])]
      .sort(([, left], [, right]) => left.localeCompare(right, 'de')))
    // Somebody chosen may be gone by now, and could not be taken out of the choice any more. It is still the same mail.
    setChoice((current) => ({ ...current, userIds: current.userIds.filter(isThere) }))
    if (lastTry.current?.mail.userIds) lastTry.current.mail = { ...lastTry.current.mail, userIds: lastTry.current.mail.userIds.filter(isThere) }
    return loaded
  }, [])

  const loadFirst = useCallback(async () => {
    setLoadError('')
    try {
      await load()
    } catch (failure) {
      setLoadError(messageOf(failure, 'Die Empfänger konnten nicht geladen werden.'))
    }
  }, [load])

  useEffect(() => { void loadFirst() }, [loadFirst])

  function tryAgain() {
    // The pressed button goes with its message, and the focus with it.
    heading.current?.focus({ preventScroll: true })
    void loadFirst()
  }

  const reached = useMemo(() => findReached(people ?? [], choice), [people, choice])
  const change = (changes: Partial<RecipientChoice>) => { setNotice(''); setError(''); setChoice((current) => ({ ...current, ...changes })) }
  const toggleRole = (role: NotificationRecipientRole) => change({ roles: choice.roles.includes(role) ? choice.roles.filter((item) => item !== role) : [...choice.roles, role] })

  function prepare() {
    setNotice('')
    const missing = findMissingChoice(choice) ?? (!subject.trim() || !message.trim() ? 'Betreff und Nachricht sind erforderlich.' : null)
    setError(missing ?? '')
    if (missing) return

    setIsConfirming(true)
    void count()
  }

  // The summary names the number of people. It has to be right now, not when the page was opened.
  async function count() {
    const opened = ++summary.current
    setCounting('running')
    try {
      // Whoever taps twice may hit "Jetzt senden" with the second tap, because it can appear at the same place.
      const [loaded] = await Promise.all([load(), new Promise((done) => window.setTimeout(done, DOUBLE_TAP))])
      if (summary.current !== opened) return
      const isSomebodyGone = choice.kind === 'people' && choice.userIds.some((userId) => !loaded.some((person) => person.id === userId))
      const problem = isSomebodyGone ? 'Mindestens eine ausgewählte Person ist nicht mehr aktiv und steht nicht mehr in der Auswahl. Bitte prüfe sie.'
        : findReached(loaded, choice).length === 0 ? 'Zu dieser Auswahl gibt es keine aktive Person.' : ''
      setError(problem)
      setCounting('done')
    } catch (failure) {
      if (summary.current !== opened) return
      setError(messageOf(failure, 'Die Empfänger konnten nicht geladen werden.'))
      setCounting('failed')
    }
  }

  function close() {
    summary.current++
    setIsConfirming(false)
    setError('')
  }

  async function send() {
    setError('')
    setIsSending(true)
    const mail: SendNotificationRequest = { subject: subject.trim(), message: message.trim(), type: 'GeneralInfo', ...toRecipients(choice) }
    if (JSON.stringify(lastTry.current?.mail) !== JSON.stringify(mail)) lastTry.current = { id: createId(), mail }
    const { id } = lastTry.current!
    try {
      const { recipientCount } = await sendNotification({ id, ...mail })
      setNotice(`Rundmail an ${recipientCount} Empfänger zur Zustellung eingereiht.`)
      close()
      setSubject('')
      setMessage('')
      setChoice(nobody)
      lastTry.current = null
    } catch (failure) {
      setError(messageOf(failure, 'Die Rundmail konnte nicht eingereiht werden.'))
      // The server may refuse the choice because of somebody who is gone. If this fails as well, the old list stays.
      load().catch(() => {})
    } finally {
      setIsSending(false)
      onTried()
    }
  }

  const kinds = [
    { kind: 'everybody', label: isAdmin ? 'Alle aktiven Nutzer' : 'Alle aktiven Nutzer deiner Initiative', hint: 'Auch die Gäste.' },
    { kind: 'roles', label: 'Bestimmte Rollen', hint: 'Zum Beispiel nur die Fahrer.' },
    { kind: 'people', label: 'Einzelne Personen', hint: 'Du suchst sie nach dem Namen aus.' },
  ] as const
  const initiativeName = choice.initiativeId === null ? 'Alle Initiativen' : initiatives.find(([initiativeId]) => initiativeId === choice.initiativeId)?.[1] ?? ''
  // Nobody may go unnoticed here. The list above does not show everybody who is chosen.
  const recipients = choice.kind === 'people' ? listNames(reached, reached.length)
    : choice.kind === 'roles' ? choice.roles.map((role) => roleNames[role]).join(', ')
      : 'Alle aktiven Nutzer'

  return (
    <section aria-labelledby={`${fieldId}-title`} className="rounded-2xl border border-slate-200 p-4 narrow:p-3 sm:p-5">
      <h2 ref={heading} id={`${fieldId}-title`} tabIndex={-1} className="text-xl font-bold text-slate-800">Neue Rundmail</h2>
      {people === null ? (
        loadError
          ? <AnswerInSight className="mt-4"><RentalError onRetry={tryAgain}>{loadError}</RentalError></AnswerInSight>
          : <p className="mt-4 text-sm text-slate-600">Empfänger werden geladen …</p>
      ) : (
        <div className="mt-4 space-y-5">
          <fieldset className="min-w-0">
            <legend className={ui.label}>Empfänger</legend>
            {kinds.map(({ kind, label, hint }) => (
              <label key={kind} className="flex min-h-11 items-start gap-3 py-2 text-sm text-slate-800">
                <input type="radio" name={`${fieldId}-kind`} checked={choice.kind === kind} onChange={() => change({ kind })} aria-describedby={`${fieldId}-${kind}`} className={radioClass} />
                <span className="min-w-0">
                  <span className="block font-medium">{label}</span>
                  <span id={`${fieldId}-${kind}`} className="block text-xs text-slate-600">{hint}</span>
                </span>
              </label>
            ))}
          </fieldset>

          {isAdmin && choice.kind !== null ? (
            <label className={ui.label}>
              Initiative
              <select value={choice.initiativeId ?? ''} onChange={(event) => change({ initiativeId: event.target.value ? Number(event.target.value) : null })} className={ui.field}>
                <option value="">Alle Initiativen</option>
                {initiatives.map(([initiativeId, name]) => <option key={initiativeId} value={initiativeId}>{name}</option>)}
              </select>
            </label>
          ) : null}

          {choice.kind === 'roles' ? (
            <fieldset className="min-w-0">
              <legend className={ui.label}>Rollen</legend>
              {allRoles.map((role) => (
                <label key={role} className="flex min-h-11 items-center gap-3 text-sm text-slate-800">
                  <input type="checkbox" checked={choice.roles.includes(role)} onChange={() => toggleRole(role)} className="h-5 w-5 shrink-0 accent-[#0053a0]" />
                  {roleNames[role]}
                </label>
              ))}
            </fieldset>
          ) : null}

          {choice.kind === 'people' ? (
            <RecipientPicker
              people={people.filter((person) => choice.initiativeId === null || person.initiativeId === choice.initiativeId)}
              chosen={choice.userIds}
              showInitiative={isAdmin}
              onChange={(userIds) => change({ userIds })}
            />
          ) : null}

          {choice.kind !== null ? (
            <p className="break-words text-sm text-slate-700">
              <span className="font-semibold">{countOf(reached.length, 'Person', 'Personen')} ausgewählt</span>
              {choice.kind === 'people' && reached.length > 0 ? `: ${listNames(reached, 10)}` : null}
            </p>
          ) : null}

          <label className={ui.label}>
            Betreff
            <input value={subject} maxLength={INPUT_LIMITS.title} onChange={(event) => { setNotice(''); setError(''); setSubject(event.target.value) }} className={ui.field} />
          </label>
          <label className={ui.label}>
            Nachricht
            <textarea value={message} maxLength={INPUT_LIMITS.message} onChange={(event) => { setNotice(''); setError(''); setMessage(event.target.value) }} className={`min-h-32 ${ui.field}`} />
          </label>

          {error && !isConfirming ? <AnswerInSight><RentalError>{error}</RentalError></AnswerInSight> : null}
          <div role="status">{notice ? <AnswerInSight className={`rounded-xl border px-4 py-3 text-sm ${ui.success}`}>{notice}</AnswerInSight> : null}</div>
          <button type="button" onClick={prepare} className={`inline-flex items-center gap-2 ${ui.primaryButton}`}>
            <Send className="h-4 w-4 shrink-0" aria-hidden="true" />Versand vorbereiten
          </button>
        </div>
      )}

      {isConfirming ? (
        <RentalDialog
          title="Zusammenfassung"
          submitLabel="Jetzt senden"
          isSending={isSending}
          isSubmitDisabled={counting !== 'done' || reached.length === 0}
          onClose={() => { if (!isSending) close() }}
          onSubmit={() => void send()}
          notice={error ? <RentalError>{error}</RentalError> : null}
        >
          <dl className="space-y-3 text-sm text-slate-800 narrow:hyphens-auto">
            {/* First, because the names can fill more than the screen. */}
            <Entry label="Anzahl">{counting === 'done' ? countOf(reached.length, 'Person', 'Personen') : counting === 'running' ? 'wird ermittelt …' : 'nicht bekannt'}</Entry>
            <Entry label="Empfänger" isNames={choice.kind === 'people'}>{recipients}</Entry>
            {isAdmin && choice.kind !== 'people' ? <Entry label="Initiative">{initiativeName}</Entry> : null}
            <Entry label="Betreff">{subject}</Entry>
            <Entry label="Nachricht">{message}</Entry>
          </dl>
          <p className="mt-5 text-sm text-slate-700">Die E-Mails gehen nacheinander raus. Bei vielen Empfängern dauert das einige Minuten.</p>
        </RentalDialog>
      ) : null}
    </section>
  )
}

// Names stay whole on a narrow screen.
function Entry({ label, isNames = false, children }: { label: string; isNames?: boolean; children: string }) {
  return (
    <div>
      <dt className="text-xs font-semibold text-slate-600">{label}</dt>
      <dd className={`mt-0.5 whitespace-pre-line break-words ${isNames ? 'hyphens-none' : ''}`}>{children}</dd>
    </div>
  )
}
