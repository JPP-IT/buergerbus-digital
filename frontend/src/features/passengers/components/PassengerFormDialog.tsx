import { useLayoutEffect, useRef, type FormEvent } from 'react'
import { X } from 'lucide-react'
import type { FahrgastFormData } from '../../../types/Fahrgast'
import type { Initiative } from '../../../types/Initiative'
import { ChangedMeanwhileNotice } from '../../../components/dialogs/ChangedMeanwhileNotice'
import { useAnswerInSight } from '../../../components/dialogs/useAnswerInSight'
import { useDialogAccessibility } from '../../../components/dialogs/useDialogAccessibility'
import type { EntryChange } from '../../../components/dialogs/useOpenedEntry'
import { ui } from '../../../design/ui'
import { NO_AUTOFILL } from '../../../utils/autofill'

type PassengerFormDialogProps = {
  change?: EntryChange | null
  error: string
  form: FahrgastFormData
  initiatives: Initiative[]
  initiativesError?: string
  isAdmin: boolean
  isSaving: boolean
  nonAdminInitiativeName: string
  submitLabel: string
  title: string
  closeLabel: string
  submitClassName: string
  onClose: () => void
  onFieldChange: (field: keyof FahrgastFormData, value: string) => void
  onSubmit: () => void
}

export function PassengerFormDialog({
  change = null,
  error,
  form,
  initiatives,
  initiativesError = '',
  isAdmin,
  isSaving,
  nonAdminInitiativeName,
  submitLabel,
  title,
  closeLabel,
  submitClassName,
  onClose,
  onFieldChange,
  onSubmit,
}: PassengerFormDialogProps) {
  const { dialogRef, handleKeyDown } = useDialogAccessibility<HTMLElement>(onClose, true, { closeOnEscape: false })
  useAnswerInSight(dialogRef)
  const submitRef = useRef<HTMLButtonElement>(null)

  // Sent with Enter from a field, which is locked now and would lose the focus.
  useLayoutEffect(() => {
    if (isSaving) submitRef.current?.focus()
  }, [isSaving])

  function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!isSaving) {
      onSubmit()
    }
  }

  return (
    <div className="fixed inset-0 z-40 flex items-center justify-center bg-slate-900/50 p-2 backdrop-blur-sm sm:p-4">
      <section
        ref={dialogRef}
        role="dialog"
        aria-modal="true"
        aria-labelledby="passenger-dialog-title"
        tabIndex={-1}
        onKeyDown={handleKeyDown}
        className="flex h-[calc(100dvh-1rem)] w-full max-w-3xl flex-col overflow-hidden rounded-2xl bg-white shadow-xl sm:h-auto sm:max-h-[calc(100dvh-2rem)] low-screen-long:block low-screen-long:overflow-y-auto"
        onClick={(event) => event.stopPropagation()}
      >
        <div className="flex shrink-0 items-center justify-between border-b border-slate-200 px-4 py-4 sm:px-6">
          <h2 id="passenger-dialog-title" className="min-w-0 text-xl font-bold text-slate-800">{title}</h2>
          <button
            type="button"
            onClick={onClose}
            disabled={isSaving}
            className="inline-flex h-11 w-11 shrink-0 items-center justify-center rounded-xl text-slate-500 transition hover:bg-slate-100 hover:text-slate-700 disabled:opacity-50"
            aria-label={closeLabel}
          >
            <X className="h-5 w-5" aria-hidden="true" />
          </button>
        </div>

        <form className="flex min-h-0 flex-1 flex-col" onSubmit={handleSubmit}>
          <div className="grid min-h-0 grid-cols-1 gap-4 overflow-y-auto px-4 py-5 sm:grid-cols-2 sm:px-6">
            <ChangedMeanwhileNotice change={change} className="sm:col-span-2" />
            {/* The answer belongs to what was sent, so nothing changes until it is there. */}
            <fieldset disabled={isSaving} className="contents">
              {initiativesError && isAdmin ? (
                <p className="rounded-xl border border-amber-200 bg-amber-50 px-4 py-3 text-sm text-amber-900 sm:col-span-2">
                  {initiativesError}
                </p>
              ) : null}

              <div>
                <label className="block">
                  <span className={ui.label}>Vorname <span className="text-rose-700" aria-hidden="true">*</span></span>
                  <input
                    type="text"
                    required
                    autoComplete={NO_AUTOFILL}
                    value={form.vorname ?? ''}
                    onChange={(event) => onFieldChange('vorname', event.target.value)}
                    className={ui.field}
                  />
                </label>
              </div>

              <div>
                <label className="block">
                  <span className={ui.label}>Nachname <span className="text-rose-700" aria-hidden="true">*</span></span>
                  <input
                    type="text"
                    required
                    autoComplete={NO_AUTOFILL}
                    value={form.nachname ?? ''}
                    onChange={(event) => onFieldChange('nachname', event.target.value)}
                    className={ui.field}
                  />
                </label>
              </div>

              <div className="sm:col-span-2">
                <label className="block">
                  <span className="block text-xs font-semibold uppercase tracking-wide text-slate-600">Adresse</span>
                  <input
                    type="text"
                    autoComplete={NO_AUTOFILL}
                    value={form.adresse ?? ''}
                    onChange={(event) => onFieldChange('adresse', event.target.value)}
                    className="mt-1 min-h-11 w-full rounded-xl border border-slate-300 px-3 py-3 text-sm sm:py-2"
                  />
                </label>
              </div>

              <div>
                <label className="block">
                  <span className="block text-xs font-semibold uppercase tracking-wide text-slate-600">E-Mail</span>
                  <input
                    type="email"
                    autoComplete={NO_AUTOFILL}
                    value={form.email ?? ''}
                    onChange={(event) => onFieldChange('email', event.target.value)}
                    className="mt-1 min-h-11 w-full rounded-xl border border-slate-300 px-3 py-3 text-sm sm:py-2"
                  />
                </label>
              </div>

              <div>
                <label className="block">
                  <span className="block text-xs font-semibold uppercase tracking-wide text-slate-600">Telefonnummer</span>
                  <input
                    type="text"
                    autoComplete={NO_AUTOFILL}
                    value={form.telefonnummer ?? ''}
                    onChange={(event) => onFieldChange('telefonnummer', event.target.value)}
                    className="mt-1 min-h-11 w-full rounded-xl border border-slate-300 px-3 py-3 text-sm sm:py-2"
                  />
                </label>
              </div>

              <div>
                <label className="block">
                  <span className="block text-xs font-semibold uppercase tracking-wide text-slate-600">Festnetznummer</span>
                  <input
                    type="text"
                    autoComplete={NO_AUTOFILL}
                    value={form.festnetznummer ?? ''}
                    onChange={(event) => onFieldChange('festnetznummer', event.target.value)}
                    className="mt-1 min-h-11 w-full rounded-xl border border-slate-300 px-3 py-3 text-sm sm:py-2"
                  />
                </label>
              </div>

              <div>
                <label className="block">
                  <span className="block text-xs font-semibold uppercase tracking-wide text-slate-600">Handynummer</span>
                  <input
                    type="text"
                    autoComplete={NO_AUTOFILL}
                    value={form.handynummer ?? ''}
                    onChange={(event) => onFieldChange('handynummer', event.target.value)}
                    className="mt-1 min-h-11 w-full rounded-xl border border-slate-300 px-3 py-3 text-sm sm:py-2"
                  />
                </label>
              </div>

              <div>
                <label className="block">
                  <span className="block text-xs font-semibold uppercase tracking-wide text-slate-600">Letzte Nutzung</span>
                  <input
                    type="date"
                    value={form.letzteNutzung ?? ''}
                    readOnly
                    aria-describedby="passenger-last-use-hint"
                    className="mt-1 min-h-11 w-full rounded-xl border border-slate-300 bg-slate-100 px-3 py-3 text-sm text-slate-600 sm:py-2"
                  />
                </label>
                <p id="passenger-last-use-hint" className="mt-1 text-xs text-slate-500">Wird automatisch durch Fahrten aktualisiert.</p>
              </div>

              <div>
                <label className="block">
                  <span className="block text-xs font-semibold uppercase tracking-wide text-slate-600">Aktiv</span>
                  <select
                    value={form.aktiv ?? 'true'}
                    onChange={(event) => onFieldChange('aktiv', event.target.value as 'true' | 'false')}
                    className="mt-1 h-12.5 w-full rounded-xl border border-slate-300 px-3 py-3 text-sm sm:h-11 sm:py-2"
                  >
                    <option value="true">Ja</option>
                    <option value="false">Nein</option>
                  </select>
                </label>
              </div>

              <div>
                <label className="block">
                  <span className="block text-xs font-semibold uppercase tracking-wide text-slate-600">Initiative{isAdmin ? <span className="text-rose-700" aria-hidden="true"> *</span> : null}</span>
                  {isAdmin ? (
                    <select
                      value={form.initiativeId ?? ''}
                      onChange={(event) => onFieldChange('initiativeId', event.target.value)}
                      className="mt-1 h-12.5 w-full rounded-xl border border-slate-300 px-3 py-3 text-sm sm:h-11 sm:py-2"
                    >
                      <option value="" disabled>
                        {'Bitte w\u00e4hlen'}
                      </option>
                      {initiatives.map((initiative) => (
                        <option key={initiative.id} value={String(initiative.id)}>
                          {initiative.name}
                        </option>
                      ))}
                    </select>
                  ) : (
                    <input
                      type="text"
                      value={nonAdminInitiativeName}
                      disabled
                      className="mt-1 min-h-11 w-full rounded-xl border border-slate-300 bg-slate-50 px-3 py-3 text-sm text-slate-700 sm:py-2"
                    />
                  )}
                </label>
              </div>

              <div className="sm:col-span-2">
                <label className="block">
                  <span className={ui.label}>Hinweise</span>
                  <textarea
                    value={form.hinweise ?? ''}
                    onChange={(event) => onFieldChange('hinweise', event.target.value)}
                    rows={3}
                    maxLength={1000}
                    className={ui.field}
                  />
                </label>
              </div>

              <div className="sm:col-span-2">
                <label className="block">
                  <span className={ui.label}>Bemerkungen</span>
                  <textarea
                    value={form.bemerkung ?? ''}
                    onChange={(event) => onFieldChange('bemerkung', event.target.value)}
                    rows={3}
                    maxLength={1000}
                    aria-describedby="passenger-remarks-counter"
                    className={ui.field}
                  />
                </label>
                <p id="passenger-remarks-counter" className="mt-1 text-right text-xs text-slate-500">{(form.bemerkung ?? '').length}/1000 Zeichen</p>
              </div>
            </fieldset>
          </div>

          {/* The message is next to the button, because the fields are scrolled. */}
          <div className="max-h-[60dvh] low-screen-long:max-h-none shrink-0 overflow-y-auto border-t border-slate-200 bg-white px-4 py-4 pb-[calc(env(safe-area-inset-bottom)+12px)] sm:px-6 sm:pb-4">
            {error ? (
              <p role="alert" className="mb-3 rounded-xl border border-rose-200 bg-rose-50 px-4 py-3 text-sm text-rose-800">
                {error}
              </p>
            ) : null}
            <div className="flex flex-col-reverse gap-3 sm:flex-row sm:justify-end">
              <button
                type="button"
                onClick={onClose}
                disabled={isSaving}
                className={ui.secondaryButton}
              >
                Abbrechen
              </button>
              {/* While saving only marked, so that the focus stays on it. */}
              <button ref={submitRef} type="submit" aria-disabled={isSaving || undefined} className={`${ui.primaryButton} ${submitClassName} aria-disabled:opacity-60`}>
                {isSaving ? 'Speichern...' : submitLabel}
              </button>
            </div>
          </div>
        </form>
      </section>
    </div>
  )
}
