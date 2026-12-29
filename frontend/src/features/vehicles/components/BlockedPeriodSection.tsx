import { useEffect, useRef, useState, type FormEvent } from 'react'
import { AlertTriangle } from 'lucide-react'
import { AnswerInSight } from '../../../components/AnswerInSight'
import { ConfirmationDialog } from '../../../components/dialogs/ConfirmationDialog'
import { INPUT_LIMITS } from '../../../config/inputLimits'
import { ui } from '../../../design/ui'
import { createBlockedPeriod, deleteBlockedPeriod, getBlockedPeriods, updateBlockedPeriod } from '../../../services/blockedPeriodApi'
import { NotFoundError, RideOverlapError } from '../../../services/fahrtApi'
import type { BlockedPeriod } from '../../../types/BlockedPeriod'
import { FiveMinuteTimeField } from '../../dashboard/components/FiveMinuteTimeField'
import { withDateFrom } from '../../rentals/utils'
import {
  createBlockedPeriodForm, findBlockedPeriodError, formatBlockedPeriod, isBlockOver, sortBlockedPeriods, toBlockedPeriodForm,
  toBlockedPeriodInput, type BlockedPeriodForm,
} from '../blockedPeriods'
import { hasSameValues } from '../utils'
import { DiscardQuestion } from './DiscardQuestion'

const messageOf = (reason: unknown, fallback: string) => (reason instanceof Error ? reason.message : fallback)

type BlockedPeriodSectionProps = {
  vehicleId: number
  // Whether the form has something that is not saved.
  onBegun: (isBegun: boolean) => void
  onBusy: (isBusy: boolean) => void
}

/** When a vehicle is not available, for example because it is in the workshop (F19). */
function BlockedPeriodSection({ vehicleId, onBegun, onBusy }: BlockedPeriodSectionProps) {
  const [blocks, setBlocks] = useState<BlockedPeriod[] | null>(null)
  const [loadError, setLoadError] = useState('')
  const [loadAttempt, setLoadAttempt] = useState(0)
  const [form, setForm] = useState(createBlockedPeriodForm)
  const [editing, setEditing] = useState<BlockedPeriod | null>(null)
  const [deleting, setDeleting] = useState<BlockedPeriod | null>(null)
  // To be edited once it is clear that the entries in the form may go.
  const [next, setNext] = useState<BlockedPeriod | null>(null)
  const [overlap, setOverlap] = useState<RideOverlapError | null>(null)
  const [error, setError] = useState('')
  // About the list: what was done, or could not be deleted.
  const [notice, setNotice] = useState<{ text: string; isError: boolean } | null>(null)
  const [isBusy, setIsBusy] = useState(false)
  // Stops a second click before the button is rendered as waiting.
  const isRunning = useRef(false)
  // Counts what was saved or deleted here. A list the page asked for before that does not have it yet.
  const changeCount = useRef(0)
  const listRef = useRef<HTMLElement>(null)
  const isAnswered = useRef(false)
  const formRef = useRef<HTMLFormElement>(null)
  const answerRef = useRef<HTMLDivElement>(null)
  const submitRef = useRef<HTMLButtonElement>(null)
  const now = new Date()

  useEffect(() => {
    let isActive = true
    const knownChanges = changeCount.current
    getBlockedPeriods()
      .then((loaded) => {
        if (!isActive) return
        if (knownChanges === changeCount.current) setBlocks(loaded.filter((block) => block.fahrzeugId === vehicleId))
        else setLoadAttempt((attempt) => attempt + 1)
      })
      .catch((reason: unknown) => {
        if (isActive) setLoadError(messageOf(reason, 'Die Sperrzeiten konnten nicht geladen werden.'))
      })
    return () => { isActive = false }
  }, [vehicleId, loadAttempt])

  // The times of a whole day are neither shown nor saved.
  const shown = form.isWholeDay ? { ...form, timeFrom: '', timeTo: '' } : form
  const isBegun = !hasSameValues(shown, editing ? toBlockedPeriodForm(editing) : createBlockedPeriodForm())
  useEffect(() => {
    onBegun(isBegun)
    return () => onBegun(false)
  }, [isBegun, onBegun])

  // Reported as well, so that the dialog around it stays open until the answer is there.
  useEffect(() => {
    onBusy(isBusy)
    return () => onBusy(false)
  }, [isBusy, onBusy])

  // The answer to saving stands above the button, which it moves down.
  useEffect(() => {
    if (overlap || error) answerRef.current?.scrollIntoView({ block: 'nearest' })
  }, [overlap, error])

  function clearMessages() {
    setOverlap(null)
    setError('')
    setNotice(null)
  }

  function changeBlocks(change: (current: BlockedPeriod[]) => BlockedPeriod[]) {
    changeCount.current += 1
    setBlocks((current) => change(current ?? []))
  }

  // Somebody else has deleted it meanwhile.
  function reloadIfGone(reason: unknown) {
    if (reason instanceof NotFoundError) setLoadAttempt((attempt) => attempt + 1)
  }

  // The rides named for the former period do not count any more.
  function change(changes: Partial<BlockedPeriodForm>) {
    clearMessages()
    setForm((current) => ({ ...current, ...changes }))
  }

  function showForm(block: BlockedPeriod | null) {
    clearMessages()
    setEditing(block)
    setForm(block ? toBlockedPeriodForm(block) : createBlockedPeriodForm())
    formRef.current?.querySelector('input')?.focus()
  }

  async function run(action: () => Promise<void>) {
    if (isRunning.current) return
    isRunning.current = true
    setIsBusy(true)
    try {
      await action()
    } finally {
      isRunning.current = false
      setIsBusy(false)
    }
  }

  function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const missing = findBlockedPeriodError(form)
    if (missing) {
      clearMessages()
      setError(missing)
      return
    }

    // Sent with Enter from a field, which is locked now and would lose the focus.
    submitRef.current?.focus()
    const options = { confirmOverlaps: overlap !== null }
    void run(async () => {
      try {
        const input = toBlockedPeriodInput(form)
        const saved = editing ? await updateBlockedPeriod(editing.id, input, options) : await createBlockedPeriod(vehicleId, input, options)
        changeBlocks((current) => [...current.filter((block) => block.id !== saved.id), saved])
        showForm(null)
        setNotice({ text: editing ? 'Die Sperrzeit wurde geändert.' : 'Die Sperrzeit wurde eingetragen.', isError: false })
        listRef.current?.focus()
      } catch (reason) {
        clearMessages()
        if (reason instanceof RideOverlapError) setOverlap(reason)
        else setError(messageOf(reason, 'Die Sperrzeit konnte nicht gespeichert werden.'))
        reloadIfGone(reason)
      }
    })
  }

  // The pressed button is gone with its entry. Not before the question is closed, which holds the focus until then.
  useEffect(() => {
    if (!isAnswered.current || deleting) return
    isAnswered.current = false
    listRef.current?.focus()
  }, [deleting])

  function confirmDelete() {
    void run(async () => {
      if (!deleting) return
      clearMessages()
      try {
        await deleteBlockedPeriod(deleting.id)
        changeBlocks((current) => current.filter((block) => block.id !== deleting.id))
        if (editing?.id === deleting.id) showForm(null)
        setNotice({ text: 'Die Sperrzeit wurde gelöscht.', isError: false })
      } catch (reason) {
        setNotice({ text: messageOf(reason, 'Die Sperrzeit konnte nicht gelöscht werden.'), isError: true })
        reloadIfGone(reason)
      }
      isAnswered.current = true
      setDeleting(null)
    })
  }

  return (
    <div className="space-y-4">
      <section ref={listRef} tabIndex={-1} aria-label="Eingetragene Sperrzeiten" className="scroll-mt-4 rounded-lg border border-slate-200 outline-none">
        <div role="status">
          {notice && !notice.isError ? <AnswerInSight className={`m-3 rounded-xl border px-4 py-3 text-sm ${ui.success}`}>{notice.text}</AnswerInSight> : null}
        </div>
        {notice?.isError ? <AnswerInSight role="alert" className={`m-3 rounded-xl border px-4 py-3 text-sm ${ui.danger}`}>{notice.text}</AnswerInSight> : null}
        {loadError ? (
          <div role="alert" className="flex flex-wrap items-center justify-between gap-3 px-4 py-3 text-sm text-rose-800">
            {loadError}
            <button type="button" onClick={() => { setLoadError(''); setLoadAttempt((attempt) => attempt + 1) }} className={ui.secondaryButton}>Erneut laden</button>
          </div>
        ) : blocks === null ? (
          <p className="px-4 py-4 text-sm text-slate-600">Sperrzeiten werden geladen …</p>
        ) : blocks.length === 0 ? (
          <p className="px-4 py-4 text-sm text-slate-600">Keine Sperrzeiten eingetragen.</p>
        ) : (
          <ul className="divide-y divide-slate-200">
            {sortBlockedPeriods(blocks, now).map((block) => {
              const period = formatBlockedPeriod(block)
              return (
                <li key={block.id} className="flex flex-col gap-2 px-4 py-3 sm:flex-row sm:items-center sm:justify-between">
                  <div className="min-w-0 break-words text-sm">
                    <p className="font-semibold text-slate-800">{period}</p>
                    <p className="text-slate-600">{block.grund}{isBlockOver(block, now) ? ' (vorbei)' : ''}</p>
                  </div>
                  <div className="flex shrink-0 flex-wrap gap-2">
                    <button type="button" disabled={isBusy} onClick={() => (isBegun ? setNext(block) : showForm(block))} aria-label={`Bearbeiten: ${period}`} className={ui.secondaryButton}>Bearbeiten</button>
                    <button type="button" disabled={isBusy} onClick={() => setDeleting(block)} aria-label={`Löschen: ${period}`} className={ui.secondaryButton}>Löschen</button>
                  </div>
                </li>
              )
            })}
          </ul>
        )}
      </section>

      <form ref={formRef} onSubmit={save} noValidate aria-label={editing ? 'Sperrzeit bearbeiten' : 'Neue Sperrzeit'} className="grid grid-cols-1 gap-4 rounded-lg border border-slate-200 bg-slate-50 p-4 sm:grid-cols-2">
        <h3 className="text-base font-semibold text-slate-800 sm:col-span-2">{editing ? 'Sperrzeit bearbeiten' : 'Neue Sperrzeit'}</h3>
        {/* The answer belongs to what was sent, so nothing changes until it is there. */}
        <fieldset disabled={isBusy} className="contents">
          <label className={ui.label}>
            Gesperrt von
            <input type="date" value={form.dateFrom} onChange={(event) => change(withDateFrom(form, event.target.value))} required className={ui.field} />
          </label>
          <label className={ui.label}>
            {form.isWholeDay ? 'Letzter Tag' : 'Gesperrt bis'}
            <input type="date" value={form.dateTo} min={form.dateFrom || undefined} onChange={(event) => change({ dateTo: event.target.value })} required className={ui.field} />
          </label>
          <label className="inline-flex min-h-11 items-center gap-3 text-sm font-semibold text-slate-700 sm:col-span-2">
            <input type="checkbox" checked={form.isWholeDay} onChange={(event) => change({ isWholeDay: event.target.checked })} className="h-5 w-5 shrink-0" />
            Ganztägig
          </label>
          {form.isWholeDay ? null : (['timeFrom', 'timeTo'] as const).map((field) => {
            const label = field === 'timeFrom' ? 'Uhrzeit von' : 'Uhrzeit bis'
            return (
              <div key={field}>
                <span className={ui.label} aria-hidden="true">{label}</span>
                <FiveMinuteTimeField
                  label={label}
                  value={form[field]}
                  onChange={(value) => change({ [field]: value })}
                  wrapperClassName="grid grid-cols-[minmax(0,1fr)_auto_minmax(0,1fr)] items-center gap-2"
                  fieldClassName={ui.field}
                />
              </div>
            )
          })}
          <label className={`${ui.label} sm:col-span-2`}>
            Grund
            <input type="text" value={form.reason} maxLength={INPUT_LIMITS.text} placeholder="z. B. Werkstatt" aria-describedby="blocked-period-reason-hint" onChange={(event) => change({ reason: event.target.value })} required className={ui.field} />
          </label>
          <p id="blocked-period-reason-hint" className="-mt-2 text-xs text-slate-600 sm:col-span-2">
            Bitte ohne Namen. Den Grund sehen nur Disposition und Verwaltung, Fahrer und Gäste sehen nur die Zeit.
          </p>
        </fieldset>

        <div ref={answerRef} className="scroll-my-1 space-y-4 sm:col-span-2">
          {error ? <p role="alert" className={`rounded-xl border px-4 py-3 text-sm ${ui.danger}`}>{error}</p> : null}
          {overlap ? (
            <div role="alert" className={`rounded-xl border px-4 py-3 text-sm ${ui.attention}`}>
              <p className="flex items-start gap-2 font-semibold">
                <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" aria-hidden="true" />
                {overlap.message}
              </p>
              {/* Only the list scrolls, so that the button stays close to the question. */}
              <div role="group" aria-label="Eingeplante Fahrten" tabIndex={0} className="mt-2 max-h-[25dvh] overflow-y-auto">
                <ul className="list-disc space-y-1 pl-5">
                  {overlap.overlaps.map((entry) => <li key={entry.fahrtId} className="break-words">{entry.hinweis}</li>)}
                </ul>
              </div>
              <p className="mt-2">Sie bleiben unverändert im Kalender. Bitte plane sie bei Bedarf mit einem anderen Fahrzeug.</p>
            </div>
          ) : null}

          <div className="grid grid-cols-1 gap-2 sm:flex sm:justify-end">
            {editing ? <button type="button" disabled={isBusy} onClick={() => showForm(null)} className={ui.secondaryButton}>Abbrechen</button> : null}
            {/* Only marked while waiting, so that the focus stays on it. */}
            <button ref={submitRef} type="submit" aria-disabled={isBusy || undefined} className={`${ui.primaryButton} aria-disabled:opacity-60`}>
              {overlap ? 'Trotzdem speichern' : editing ? 'Änderungen speichern' : 'Sperrzeit eintragen'}
            </button>
          </div>
        </div>
      </form>

      {/* A key pressed in the question belongs to it, not to the dialog of the vehicle around it. */}
      <div onKeyDown={(event) => event.stopPropagation()}>
        <ConfirmationDialog
          isOpen={deleting !== null}
          title="Sperrzeit löschen"
          description={deleting ? `${formatBlockedPeriod(deleting)}: Das Fahrzeug ist danach wieder verfügbar.` : ''}
          confirmLabel="Sperrzeit löschen"
          isConfirming={isBusy}
          onCancel={() => setDeleting(null)}
          onConfirm={confirmDelete}
        />
      </div>
      {next ? <DiscardQuestion onCancel={() => setNext(null)} onDiscard={() => showForm(next)} /> : null}
    </div>
  )
}

export default BlockedPeriodSection
