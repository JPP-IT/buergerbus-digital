import { useCallback, useEffect, useRef, useState } from 'react'
import { AnswerInSight } from '../../../components/AnswerInSight'
import { ChangedMeanwhileNotice } from '../../../components/dialogs/ChangedMeanwhileNotice'
import { ConfirmationDialog } from '../../../components/dialogs/ConfirmationDialog'
import { useOpenedEntry } from '../../../components/dialogs/useOpenedEntry'
import { ui } from '../../../design/ui'
import { createAbsence, deleteAbsence, getAbsences, updateAbsence } from '../../../services/absenceApi'
import { NotFoundError } from '../../../services/fahrtApi'
import type { Absence } from '../../../types/Absence'
import { absenceFields, emptyAbsenceForm, findAbsenceFormError, formatAbsencePeriod, toAbsenceForm, toAbsenceInput, type AbsenceForm } from '../utils'
import { AbsenceFormFields } from './AbsenceFormFields'
import { AbsenceSummary } from './AbsenceSummary'

type AbsenceSectionProps = {
  driverId: number
  // Who else sees the entries.
  hint: string
  onChanged?: () => void
  onBusy?: (isBusy: boolean) => void
}

type Draft = { id: number | null; form: AbsenceForm }

const messageOf = (error: unknown) => error instanceof Error ? error.message : 'Das hat nicht geklappt. Bitte versuche es noch einmal.'

/** The current and the coming absences of a driver (F04), to be entered by the driver or by the disposition. */
export function AbsenceSection({ driverId, hint, onChanged, onBusy }: AbsenceSectionProps) {
  const [absences, setAbsences] = useState<Absence[] | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)
  const [draft, setDraft] = useState<Draft | null>(null)
  const [toDelete, setToDelete] = useState<Absence | null>(null)
  const [isSending, setIsSending] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [success, setSuccess] = useState('')
  const { open: openEntry, version, goOnFromCurrent, change: changedMeanwhile } = useOpenedEntry(absenceFields)
  const addButton = useRef<HTMLButtonElement>(null)
  const submitButton = useRef<HTMLButtonElement>(null)
  const isDone = useRef(false)

  const loadList = useCallback(async () => {
    const loaded = await getAbsences({ driverId })
    setAbsences(loaded)
    setLoadError(null)
    return loaded
  }, [driverId])

  const load = useCallback(() => loadList().catch((caught: unknown) => { setLoadError(messageOf(caught)) }), [loadList])

  useEffect(() => { void load() }, [load])

  // Reported as well, so that the dialog around it stays open until the answer is there.
  useEffect(() => {
    onBusy?.(isSending)
    return () => onBusy?.(false)
  }, [isSending, onBusy])

  // The button that was just pressed is gone together with the form or the entry.
  useEffect(() => {
    if (!isDone.current || draft || toDelete) return
    isDone.current = false
    addButton.current?.focus()
  }, [draft, toDelete])

  function open(absence: Absence | null) {
    const form = absence ? toAbsenceForm(absence) : emptyAbsenceForm
    openEntry(absence && { form, version: absence.version })
    setDraft({ id: absence?.id ?? null, form })
    setError(null)
    setSuccess('')
  }

  function close() {
    isDone.current = true
    setDraft(null)
    setError(null)
  }

  // The action answers with false when it is not done, and the form says why.
  async function send(action: () => Promise<unknown>, message: string) {
    setIsSending(true)
    setError(null)
    setSuccess('')
    let failure: string | null = null
    let isSaved = false
    try {
      isSaved = await action() !== false
    } catch (caught) {
      failure = messageOf(caught)
    }
    // Also after a refusal: somebody else may have entered, changed or deleted something meanwhile.
    const isReloaded = (isSaved || failure) && Boolean(await load())
    setIsSending(false)
    setError(failure)
    if (isSaved || isReloaded) onChanged?.()
    if (!isSaved) return false
    setSuccess(message)
    return true
  }

  // Saves the change, or takes over what somebody else has saved meanwhile.
  async function change(id: number, form: AbsenceForm) {
    async function loadCurrent() {
      const current = (await loadList()).find((absence) => absence.id === id)
      onChanged?.()
      // The list has only the current and the coming ones.
      if (!current) throw new NotFoundError('Diese Abwesenheit wurde inzwischen gelöscht oder ist schon vorbei.')
      return { form: toAbsenceForm(current), version: current.version }
    }

    try {
      await updateAbsence(id, { ...toAbsenceInput(form), version: version() })
      return true
    } catch (reason) {
      setDraft({ id, form: await goOnFromCurrent(reason, form, loadCurrent) })
      return false
    }
  }

  async function save({ id, form }: Draft) {
    const missing = findAbsenceFormError(form, new Date(), id !== null)
    if (missing) {
      setError(missing)
      return
    }
    // Sent with Enter from a field, which is locked now and would lose the focus.
    submitButton.current?.focus()
    const isSaved = id === null
      ? await send(() => createAbsence(driverId, toAbsenceInput(form)), 'Die Abwesenheit wurde eingetragen.')
      : await send(() => change(id, form), 'Die Abwesenheit wurde geändert.')
    if (isSaved) close()
  }

  async function remove(absence: Absence) {
    await send(() => deleteAbsence(absence.id), 'Die Abwesenheit wurde gelöscht.')
    isDone.current = true
    setToDelete(null)
  }

  const errorMessage = error ? <AnswerInSight role="alert" className={`rounded-xl border px-4 py-3 text-sm ${ui.danger}`}>{error}</AnswerInSight> : null

  return (
    <div className="space-y-4">
      <p className="text-sm text-slate-600">{hint} Schon geplante Fahrten ändern sich durch eine Abwesenheit nicht. Öffnest du den Tag im Kalender, steht der Hinweis bei der Fahrt.</p>

      {draft ? (
        <form
          noValidate
          aria-label={draft.id === null ? 'Abwesenheit eintragen' : 'Abwesenheit ändern'}
          onSubmit={(event) => { event.preventDefault(); if (!isSending) void save(draft) }}
          className="space-y-4 rounded-2xl border border-slate-200 bg-slate-50 p-4"
        >
          <ChangedMeanwhileNotice change={changedMeanwhile} className="scroll-my-3" />
          {/* The answer belongs to what was sent, so nothing changes until it is there. */}
          <fieldset disabled={isSending} className="min-w-0">
            <AbsenceFormFields form={draft.form} onChange={(changes) => setDraft({ ...draft, form: { ...draft.form, ...changes } })} />
          </fieldset>
          {errorMessage}
          <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end sm:gap-3">
            <button type="button" disabled={isSending} onClick={close} className={ui.secondaryButton}>Abbrechen</button>
            {/* While sending only marked, so that the focus stays on it. */}
            <button ref={submitButton} type="submit" aria-disabled={isSending || undefined} className={`${ui.primaryButton} aria-disabled:opacity-60`}>
              {isSending ? 'Wird gespeichert …' : 'Abwesenheit speichern'}
            </button>
          </div>
        </form>
      ) : (
        <>
          <button ref={addButton} type="button" onClick={() => open(null)} className={`${ui.primaryButton} w-full sm:w-auto`}>
            Abwesenheit eintragen
          </button>
          {errorMessage}
        </>
      )}

      <div role="status" className={success ? undefined : 'sr-only'}>
        {success ? <AnswerInSight className={`rounded-xl border px-4 py-3 text-sm ${ui.success}`}>{success}</AnswerInSight> : null}
      </div>

      {loadError && !error ? <p role="alert" className={`rounded-xl border px-4 py-3 text-sm ${ui.danger}`}>{loadError}</p> : null}
      {!absences && !loadError ? <p className="text-sm text-slate-600">Abwesenheiten werden geladen …</p> : null}
      {absences?.length === 0 ? <p className="text-sm text-slate-600">Es ist keine Abwesenheit eingetragen.</p> : null}
      {absences?.length ? (
        <ul aria-label="Eingetragene Abwesenheiten" className="space-y-3">
          {absences.map((absence) => (
            <li key={absence.id} className="flex flex-col gap-3 rounded-2xl border border-slate-200 bg-white p-4 sm:flex-row sm:items-center sm:justify-between">
              <AbsenceSummary absence={absence} />
              {draft ? null : (
                <div className="flex flex-wrap gap-2 sm:shrink-0">
                  <button type="button" onClick={() => open(absence)} aria-label={`Bearbeiten: ${absence.art}, ${formatAbsencePeriod(absence)}`} className={`${ui.secondaryButton} flex-1`}>Bearbeiten</button>
                  <button type="button" onClick={() => { setToDelete(absence); setSuccess('') }} aria-label={`Löschen: ${absence.art}, ${formatAbsencePeriod(absence)}`} className={`${ui.secondaryButton} flex-1`}>Löschen</button>
                </div>
              )}
            </li>
          ))}
        </ul>
      ) : null}

      <ConfirmationDialog
        isOpen={toDelete !== null}
        title="Abwesenheit löschen?"
        description={toDelete ? `${toDelete.art}, ${formatAbsencePeriod(toDelete)}` : ''}
        confirmLabel="Löschen"
        isConfirming={isSending}
        onCancel={() => setToDelete(null)}
        onConfirm={() => { if (toDelete) void remove(toDelete) }}
      />
    </div>
  )
}
