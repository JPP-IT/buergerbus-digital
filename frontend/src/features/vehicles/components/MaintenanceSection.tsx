import { useRef, useState, type FormEvent, type MouseEvent } from 'react'
import { Pencil } from 'lucide-react'
import { AnswerInSight } from '../../../components/AnswerInSight'
import { scrollsAsWhole } from '../../../components/dialogs/useAnswerInSight'
import type { Wartung, WartungFormData } from '../../../types/Wartung'
import { NO_AUTOFILL } from '../../../utils/autofill'
import { formatCurrency, formatDisplayDate } from '../utils'
import { DiscardQuestion } from './DiscardQuestion'

// The margin keeps a field clear of the bar with the buttons, also with a message in it.
const fieldClass = 'mt-1 min-h-11 w-full scroll-mb-48 low-screen-long:scroll-mb-4 rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm'

interface MaintenanceSectionProps {
  detailsError: string
  detailsLoading: boolean
  editingWartungId: number | null
  formData: WartungFormData
  formError: string
  // Whether the form has something that is not saved.
  isBegun: boolean
  isCrudRestricted: boolean
  isSaving: boolean
  successMessage: string
  wartungen: Wartung[]
  onCancelEdit: () => void
  onFieldChange: (fieldName: keyof WartungFormData, value: string) => void
  onSave: (event: FormEvent<HTMLFormElement>) => void
  onStartEdit: (wartung: Wartung) => void
}

function MaintenanceSection({
  detailsError,
  detailsLoading,
  editingWartungId,
  formData,
  formError,
  isBegun,
  isCrudRestricted,
  isSaving,
  successMessage,
  wartungen,
  onCancelEdit,
  onFieldChange,
  onSave,
  onStartEdit,
}: MaintenanceSectionProps) {
  const firstField = useRef<HTMLInputElement>(null)
  // Goes on to the other entry, once it is clear that what is in the form may go.
  const [discarding, setDiscarding] = useState<(() => void) | null>(null)

  const goToForm = () => {
    firstField.current?.focus()
    // For a text field, focus() ignores the scroll margin.
    firstField.current?.scrollIntoView({ block: 'nearest' })
  }

  const edit = (wartung: Wartung, event: MouseEvent) => {
    if (isCrudRestricted || isSaving) return
    const goOn = () => {
      onStartEdit(wartung)
      // Only with the keyboard: a click must not move anything, the second one of a double click would hit something else.
      if (event.detail === 0) goToForm()
    }
    if (isBegun) setDiscarding(() => goOn)
    else goOn()
  }

  return (
    <>
      {detailsError ? (
        <div className="rounded-lg border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-700">
          {detailsError}
        </div>
      ) : null}

      <div role="status" className={successMessage ? undefined : 'sr-only'}>
        {successMessage ? (
          <AnswerInSight className="rounded-lg border border-emerald-200 bg-emerald-50 px-4 py-3 text-sm text-emerald-700">
            {successMessage}
          </AnswerInSight>
        ) : null}
      </div>

      <div className="rounded-lg border border-slate-200">
        {detailsLoading ? (
          <div className="px-4 py-6 text-sm text-slate-500">Wartungen werden geladen...</div>
        ) : wartungen.length === 0 ? (
          <div className="px-4 py-6 text-sm text-slate-500">Noch keine Wartungen vorhanden.</div>
        ) : (
          <div className="max-h-[350px] overflow-y-auto">
            <div className="space-y-3 p-3 narrow:p-1.5 md:hidden">
              {wartungen.map((wartung) => (
                <article
                  key={wartung.id}
                  className={`rounded-lg border bg-white p-4 narrow:p-2 ${
                    editingWartungId === wartung.id
                      ? 'border-[#0053a0] ring-2 ring-[#0053a0]/15'
                      : 'border-slate-200'
                  }`}
                >
                  <div className="flex items-start justify-between gap-3 narrow:flex-wrap">
                    <div className="min-w-0">
                      <p className="text-xs font-semibold uppercase text-slate-500">
                        Letzter Termin
                      </p>
                      <p className="mt-1 text-base font-semibold tabular-nums text-slate-900">
                        {formatDisplayDate(wartung.letzterTermin)}
                      </p>
                    </div>
                    <button
                      type="button"
                      onClick={(event) => edit(wartung, event)}
                      aria-label={`Bearbeiten: ${formatDisplayDate(wartung.letzterTermin)}, ${wartung.ort}`}
                      className="min-h-11 shrink-0 rounded-lg border border-slate-300 px-4 py-2 text-sm font-semibold text-slate-700 hover:bg-slate-100"
                    >
                      Bearbeiten
                    </button>
                  </div>

                  <dl className="mt-4 grid grid-cols-2 gap-3 text-sm narrow:grid-cols-1">
                    <div className="col-span-full">
                      <dt className="text-xs font-semibold uppercase text-slate-500">
                        Nächster Termin
                      </dt>
                      <dd className="mt-1 tabular-nums text-slate-800">
                        {formatDisplayDate(wartung.naechsterTermin ?? '')}
                      </dd>
                    </div>
                    <div className="col-span-full">
                      <dt className="text-xs font-semibold uppercase text-slate-500">Grund</dt>
                      <dd className="mt-1 break-words text-slate-800">{wartung.grund ?? '-'}</dd>
                    </div>
                    <div>
                      <dt className="text-xs font-semibold uppercase text-slate-500">Ort</dt>
                      <dd className="mt-1 break-words text-slate-800">{wartung.ort}</dd>
                    </div>
                    <div>
                      <dt className="text-xs font-semibold uppercase text-slate-500">Kosten</dt>
                      <dd className="mt-1 text-slate-800">
                        {wartung.kosten === null ? '-' : formatCurrency(wartung.kosten)}
                      </dd>
                    </div>
                  </dl>
                </article>
              ))}
            </div>

            <table className="hidden w-full border-collapse text-sm md:table">
              <thead className="bg-slate-50">
                <tr className="border-b border-slate-200">
                  <th className="sticky top-0 z-10 bg-slate-50 px-2 py-2 text-left font-semibold text-slate-700">
                    Letzter Termin
                  </th>
                  <th className="sticky top-0 z-10 bg-slate-50 px-2 py-2 text-left font-semibold text-slate-700">
                    Nächster Termin
                  </th>
                  <th className="sticky top-0 z-10 bg-slate-50 px-2 py-2 text-left font-semibold text-slate-700">
                    Grund
                  </th>
                  <th className="sticky top-0 z-10 bg-slate-50 px-2 py-2 text-left font-semibold text-slate-700">
                    Ort
                  </th>
                  <th className="sticky top-0 z-10 bg-slate-50 px-2 py-2 text-left font-semibold text-slate-700">
                    Kosten
                  </th>
                  <th className="sticky top-0 z-10 bg-slate-50 py-2">
                    <span className="sr-only">Aktion</span>
                  </th>
                </tr>
              </thead>
              <tbody>
                {wartungen.map((wartung) => (
                  <tr
                    key={wartung.id}
                    onClick={(event) => edit(wartung, event)}
                    className={`border-b border-slate-100 transition hover:bg-slate-50 ${
                      editingWartungId === wartung.id ? 'bg-[#0053a0]/10' : ''
                    }`}
                    style={{ cursor: 'pointer' }}
                  >
                    <td className="px-2 py-2 text-slate-700">
                      {formatDisplayDate(wartung.letzterTermin)}
                    </td>
                    <td className="px-2 py-2 text-slate-700">
                      {formatDisplayDate(wartung.naechsterTermin ?? '')}
                    </td>
                    <td className="min-w-24 px-2 py-2 text-slate-700 hyphens-auto [overflow-wrap:anywhere]">{wartung.grund ?? '-'}</td>
                    <td className="min-w-24 px-2 py-2 text-slate-700 hyphens-auto [overflow-wrap:anywhere]">{wartung.ort}</td>
                    <td className="px-2 py-2 text-slate-700">
                      {wartung.kosten === null ? '-' : formatCurrency(wartung.kosten)}
                    </td>
                    <td className="py-1 pr-2 text-right">
                      {/* A click goes on to the row. The button is there for the keyboard, and scrolls clear of the head. */}
                      <button
                        type="button"
                        aria-label={`Bearbeiten: ${formatDisplayDate(wartung.letzterTermin)}, ${wartung.ort}`}
                        title="Bearbeiten"
                        className="inline-flex h-11 w-11 scroll-mt-20 items-center justify-center rounded-lg border border-slate-300 bg-white text-slate-700 hover:bg-slate-100"
                      >
                        <Pencil className="h-4 w-4" aria-hidden="true" />
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>

      <form
        onSubmit={onSave}
        // The next field, or the same one after a message. Not on focus, so that nothing moves under the pointer.
        // Where the dialog scrolls as a whole, the message does not stay in sight by itself and goes first.
        onKeyUp={(event) => {
          const field = event.target as HTMLElement
          if (event.key === 'Tab' || (event.key === 'Enter' && !scrollsAsWhole(field.closest('[role="dialog"]')!))) field.scrollIntoView({ block: 'nearest' })
        }}
        className="grid grid-cols-1 gap-4 rounded-lg border border-slate-200 bg-slate-50 p-4 sm:grid-cols-2"
      >
        <div>
          <label htmlFor="wartung-letzter-termin" className="block text-sm font-medium text-slate-700">Letzter Termin</label>
          <input
            ref={firstField}
            id="wartung-letzter-termin"
            type="date"
            value={formData.letzterTermin}
            onChange={(event) => onFieldChange('letzterTermin', event.target.value)}
            className={fieldClass}
          />
        </div>
        <div>
          <label htmlFor="wartung-naechster-termin" className="block text-sm font-medium text-slate-700">Nächster Termin</label>
          <input
            id="wartung-naechster-termin"
            type="date"
            value={formData.naechsterTermin}
            onChange={(event) => onFieldChange('naechsterTermin', event.target.value)}
            className={fieldClass}
          />
        </div>
        <div>
          <label htmlFor="wartung-grund" className="block text-sm font-medium text-slate-700">Grund</label>
          <input
            id="wartung-grund"
            type="text"
            aria-describedby="wartung-grund-hinweis"
            value={formData.grund}
            onChange={(event) => onFieldChange('grund', event.target.value)}
            className={fieldClass}
          />
          <p id="wartung-grund-hinweis" className="mt-1 text-xs text-slate-600">Schreib denselben Grund wie beim letzten Mal, dann gilt der alte Termin als erledigt.</p>
        </div>
        {/* The label encloses the field, see NO_AUTOFILL. */}
        <label className="block text-sm font-medium text-slate-700">
          Ort
          <input
            type="text"
            autoComplete={NO_AUTOFILL}
            value={formData.ort}
            onChange={(event) => onFieldChange('ort', event.target.value)}
            className={`${fieldClass} font-normal text-slate-900`}
          />
        </label>
        <div>
          <label htmlFor="wartung-kosten" className="block text-sm font-medium text-slate-700">Kosten</label>
          {/* As text, because a number field takes "1.250" for 1.25. */}
          <input
            id="wartung-kosten"
            type="text"
            inputMode="decimal"
            value={formData.kosten}
            onChange={(event) => onFieldChange('kosten', event.target.value)}
            className={fieldClass}
          />
        </div>

        <div className="sticky bottom-0 low-screen-long:static -mx-4 grid grid-cols-1 gap-2 bg-slate-50/95 px-4 py-3 pb-[calc(env(safe-area-inset-bottom)+12px)] sm:col-span-2 sm:mx-0 sm:flex sm:flex-wrap sm:justify-end sm:px-0 sm:pb-3">
          {/* Next to the button, because the bar lies over the end of the form. */}
          {formError ? (
            <p className="rounded-lg border border-rose-200 bg-rose-50 px-3 py-2 text-sm text-rose-800 sm:w-full" role="alert">
              {formError}
            </p>
          ) : null}
          {editingWartungId ? (
            <button
              type="button"
              onClick={() => { onCancelEdit(); goToForm() }}
              disabled={isSaving}
              className="min-h-11 rounded-lg border border-slate-300 px-4 py-2 text-sm text-slate-700 hover:bg-slate-100 disabled:opacity-50"
            >
              Neue Wartung
            </button>
          ) : null}
          <button
            type="submit"
            disabled={isCrudRestricted}
            // Only marked while waiting, so that the focus stays on it.
            aria-disabled={isSaving || undefined}
            className={`min-h-11 rounded-lg px-4 py-2 text-sm font-semibold text-white ${
              isCrudRestricted || isSaving
                ? 'cursor-not-allowed bg-blue-400'
                : 'bg-[#0053a0] hover:bg-[#004783]'
            }`}
          >
            {isSaving ? 'Speichern...' : editingWartungId ? 'Änderungen speichern' : 'Wartung anlegen'}
          </button>
        </div>
      </form>

      {discarding ? <DiscardQuestion onCancel={() => setDiscarding(null)} onDiscard={discarding} /> : null}
    </>
  )
}

export default MaintenanceSection
