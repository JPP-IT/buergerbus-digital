import { useCallback, useEffect, useRef, useState } from 'react'
import { AnswerInSight } from '../../../components/AnswerInSight'
import { ConfirmationDialog } from '../../../components/dialogs/ConfirmationDialog'
import { ui } from '../../../design/ui'
import { createDutyTimes, deleteDutyTime, getDutyTimes } from '../../../services/dutyTimeApi'
import type { DutyTime, DutyTimeInput } from '../../../types/DutyTime'
import { emptyDutyTimeForm, findDutyTimeFormError, formatDutyTime } from '../utils'
import { DutyTimeFormFields } from './DutyTimeFormFields'

type DutyTimeSectionProps = {
  driverId: number
  // Who else sees the entries.
  hint: string
  onChanged?: (times: DutyTime[]) => void
  onBusy?: (isBusy: boolean) => void
}

const messageOf = (error: unknown) => error instanceof Error ? error.message : 'Das hat nicht geklappt. Bitte versuche es noch einmal.'

/** The weekly duty times of a driver (F04), to be entered by the driver or by the disposition. */
export function DutyTimeSection({ driverId, hint, onChanged, onBusy }: DutyTimeSectionProps) {
  const [times, setTimes] = useState<DutyTime[] | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)
  const [form, setForm] = useState<DutyTimeInput | null>(null)
  const [toDelete, setToDelete] = useState<DutyTime | null>(null)
  const [isSending, setIsSending] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [success, setSuccess] = useState('')
  const addButton = useRef<HTMLButtonElement>(null)
  const submitButton = useRef<HTMLButtonElement>(null)
  const isDone = useRef(false)

  const load = useCallback(async () => {
    try {
      const loaded = await getDutyTimes(driverId)
      setTimes(loaded)
      setLoadError(null)
      return loaded
    } catch (caught) {
      setLoadError(messageOf(caught))
      return null
    }
  }, [driverId])

  useEffect(() => { void load() }, [load])

  // Reported as well, so that the dialog around it stays open until the answer is there.
  useEffect(() => {
    onBusy?.(isSending)
    return () => onBusy?.(false)
  }, [isSending, onBusy])

  // The button that was just pressed is gone together with the form or the entry.
  useEffect(() => {
    if (!isDone.current || form || toDelete) return
    isDone.current = false
    addButton.current?.focus()
  }, [form, toDelete])

  function close() {
    isDone.current = true
    setForm(null)
    setError(null)
  }

  async function send(action: () => Promise<unknown>, message: string) {
    setIsSending(true)
    setError(null)
    setSuccess('')
    let failure: string | null = null
    try {
      await action()
    } catch (caught) {
      failure = messageOf(caught)
    }
    // Also after a refusal: somebody else may have entered or deleted something meanwhile.
    const loaded = await load()
    setIsSending(false)
    setError(failure)
    if (loaded) onChanged?.(loaded)
    if (failure) return false
    setSuccess(message)
    return true
  }

  async function save(input: DutyTimeInput) {
    const missing = findDutyTimeFormError(input)
    if (missing) {
      setError(missing)
      return
    }
    // Sent with Enter from a field, which is locked now and would lose the focus.
    submitButton.current?.focus()
    if (await send(() => createDutyTimes(driverId, input), 'Die Dienstzeit wurde eingetragen.')) close()
  }

  async function remove(time: DutyTime) {
    await send(() => deleteDutyTime(time.id), 'Die Dienstzeit wurde gelöscht.')
    isDone.current = true
    setToDelete(null)
  }

  const errorMessage = error ? <AnswerInSight role="alert" className={`rounded-xl border px-4 py-3 text-sm ${ui.danger}`}>{error}</AnswerInSight> : null

  return (
    <div className="space-y-4">
      <p className="text-sm text-slate-600">{hint} Dienstzeiten sperren nichts: Fahrten außerhalb davon sind weiterhin möglich.</p>

      {form ? (
        <form
          noValidate
          aria-label="Dienstzeit eintragen"
          onSubmit={(event) => { event.preventDefault(); if (!isSending) void save(form) }}
          className="space-y-4 rounded-2xl border border-slate-200 bg-slate-50 p-4"
        >
          {/* The answer belongs to what was sent, so nothing changes until it is there. */}
          <fieldset disabled={isSending} className="min-w-0">
            <DutyTimeFormFields form={form} onChange={(changes) => setForm({ ...form, ...changes })} />
          </fieldset>
          {errorMessage}
          <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end sm:gap-3">
            <button type="button" disabled={isSending} onClick={close} className={ui.secondaryButton}>Abbrechen</button>
            {/* While sending only marked, so that the focus stays on it. */}
            <button ref={submitButton} type="submit" aria-disabled={isSending || undefined} className={`${ui.primaryButton} aria-disabled:opacity-60`}>
              {isSending ? 'Wird gespeichert …' : 'Dienstzeit speichern'}
            </button>
          </div>
        </form>
      ) : (
        <>
          <button ref={addButton} type="button" onClick={() => { setForm(emptyDutyTimeForm); setError(null); setSuccess('') }} className={`${ui.primaryButton} w-full sm:w-auto`}>
            Dienstzeit eintragen
          </button>
          {errorMessage}
        </>
      )}

      <div role="status" className={success ? undefined : 'sr-only'}>
        {success ? <AnswerInSight className={`rounded-xl border px-4 py-3 text-sm ${ui.success}`}>{success}</AnswerInSight> : null}
      </div>

      {loadError && !error ? <p role="alert" className={`rounded-xl border px-4 py-3 text-sm ${ui.danger}`}>{loadError}</p> : null}
      {!times && !loadError ? <p className="text-sm text-slate-600">Dienstzeiten werden geladen …</p> : null}
      {times?.length === 0 ? <p className="text-sm text-slate-600">Es ist keine Dienstzeit eingetragen.</p> : null}
      {times?.length ? (
        <ul aria-label="Eingetragene Dienstzeiten" className="space-y-2">
          {times.map((time) => (
            <li key={time.id} className="flex items-center justify-between gap-3 rounded-2xl border border-slate-200 bg-white py-2 pl-4 pr-2 text-sm text-slate-800">
              <span className="min-w-0">{formatDutyTime(time)}</span>
              {form ? null : (
                <button type="button" onClick={() => { setToDelete(time); setSuccess('') }} aria-label={`Löschen: ${formatDutyTime(time)}`} className={`${ui.secondaryButton} shrink-0`}>Löschen</button>
              )}
            </li>
          ))}
        </ul>
      ) : null}

      <ConfirmationDialog
        isOpen={toDelete !== null}
        title="Dienstzeit löschen?"
        description={toDelete ? formatDutyTime(toDelete) : ''}
        confirmLabel="Löschen"
        isConfirming={isSending}
        onCancel={() => setToDelete(null)}
        onConfirm={() => { if (toDelete) void remove(toDelete) }}
      />
    </div>
  )
}
