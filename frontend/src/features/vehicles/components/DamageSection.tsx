import { useRef, useState, type FormEvent, type MouseEvent } from 'react'
import { Pencil } from 'lucide-react'
import { AnswerInSight } from '../../../components/AnswerInSight'
import { scrollsAsWhole } from '../../../components/dialogs/useAnswerInSight'
import type { Schaden, SchadenFormData } from '../../../types/Schaden'
import { formatDisplayDate } from '../utils'
import { DiscardQuestion } from './DiscardQuestion'

// The margin keeps a field clear of the bar with the buttons, also with a message in it.
const fieldClass = 'mt-1 min-h-11 w-full scroll-mb-48 low-screen-long:scroll-mb-4 rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm'

interface DamageSectionProps {
  detailsError: string
  detailsLoading: boolean
  editingSchadenId: number | null
  formData: SchadenFormData
  formError: string
  // Whether the form has something that is not saved.
  isBegun: boolean
  isCrudRestricted: boolean
  isSaving: boolean
  schaeden: Schaden[]
  schadenStatusOptions: string[]
  successMessage: string
  onCancelEdit: () => void
  onFieldChange: (fieldName: keyof SchadenFormData, value: string) => void
  onSave: (event: FormEvent<HTMLFormElement>) => void
  onStartEdit: (schaden: Schaden) => void
}

function DamageSection({
  detailsError,
  detailsLoading,
  editingSchadenId,
  formData,
  formError,
  isBegun,
  isCrudRestricted,
  isSaving,
  schaeden,
  schadenStatusOptions,
  successMessage,
  onCancelEdit,
  onFieldChange,
  onSave,
  onStartEdit,
}: DamageSectionProps) {
  const firstField = useRef<HTMLTextAreaElement>(null)
  // Goes on to the other entry, once it is clear that what is in the form may go.
  const [discarding, setDiscarding] = useState<(() => void) | null>(null)

  const goToForm = () => {
    firstField.current?.focus()
    // For a text field, focus() ignores the scroll margin.
    firstField.current?.scrollIntoView({ block: 'nearest' })
  }

  const edit = (schaden: Schaden, event: MouseEvent) => {
    if (isCrudRestricted || isSaving) return
    const goOn = () => {
      onStartEdit(schaden)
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
          <div className="px-4 py-6 text-sm text-slate-500">Schäden werden geladen...</div>
        ) : schaeden.length === 0 ? (
          <div className="px-4 py-6 text-sm text-slate-500">Noch keine Schäden vorhanden.</div>
        ) : (
          <div className="max-h-[350px] overflow-y-auto">
            <div className="space-y-3 p-3 narrow:p-1.5 md:hidden">
              {schaeden.map((schaden) => (
                <article
                  key={schaden.id}
                  className={`rounded-lg border bg-white p-4 narrow:p-2 ${
                    editingSchadenId === schaden.id
                      ? 'border-[#0053a0] ring-2 ring-[#0053a0]/15'
                      : 'border-slate-200'
                  }`}
                >
                  <div className="flex items-start justify-between gap-3 narrow:flex-wrap">
                    <div className="min-w-0">
                      <p className="text-xs font-semibold uppercase text-slate-500">Status</p>
                      <p className="mt-1 break-words text-base font-semibold text-slate-900">
                        {schaden.status}
                      </p>
                    </div>
                    <button
                      type="button"
                      onClick={(event) => edit(schaden, event)}
                      aria-label={`Bearbeiten: ${schaden.beschreibung}`}
                      className="min-h-11 shrink-0 rounded-lg border border-slate-300 px-4 py-2 text-sm font-semibold text-slate-700 hover:bg-slate-100"
                    >
                      Bearbeiten
                    </button>
                  </div>

                  <dl className="mt-4 grid grid-cols-2 gap-3 text-sm narrow:grid-cols-1">
                    <div className="col-span-full">
                      <dt className="text-xs font-semibold uppercase text-slate-500">
                        Beschreibung
                      </dt>
                      <dd className="mt-1 break-words text-slate-800">{schaden.beschreibung}</dd>
                    </div>
                    <div>
                      <dt className="text-xs font-semibold uppercase text-slate-500">
                        Entstanden am
                      </dt>
                      <dd className="mt-1 tabular-nums text-slate-800">
                        {formatDisplayDate(schaden.entstandenAm)}
                      </dd>
                    </div>
                    <div>
                      <dt className="text-xs font-semibold uppercase text-slate-500">
                        Behoben am
                      </dt>
                      <dd className="mt-1 tabular-nums text-slate-800">
                        {formatDisplayDate(schaden.behobenAm ?? '')}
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
                    Beschreibung
                  </th>
                  <th className="sticky top-0 z-10 bg-slate-50 px-2 py-2 text-left font-semibold text-slate-700">
                    Entstanden am
                  </th>
                  <th className="sticky top-0 z-10 bg-slate-50 px-2 py-2 text-left font-semibold text-slate-700">
                    Behoben am
                  </th>
                  <th className="sticky top-0 z-10 bg-slate-50 px-2 py-2 text-left font-semibold text-slate-700">
                    Status
                  </th>
                  <th className="sticky top-0 z-10 bg-slate-50 py-2">
                    <span className="sr-only">Aktion</span>
                  </th>
                </tr>
              </thead>
              <tbody>
                {schaeden.map((schaden) => (
                  <tr
                    key={schaden.id}
                    onClick={(event) => edit(schaden, event)}
                    className={`cursor-pointer border-b border-slate-100 transition hover:bg-slate-50 ${
                      editingSchadenId === schaden.id ? 'bg-[#0053a0]/10' : ''
                    }`}
                  >
                    <td className="px-2 py-2 text-slate-700 max-w-[220px] truncate">
                      {schaden.beschreibung}
                    </td>
                    <td className="px-2 py-2 text-slate-700">
                      {formatDisplayDate(schaden.entstandenAm)}
                    </td>
                    <td className="px-2 py-2 text-slate-700">
                      {formatDisplayDate(schaden.behobenAm ?? '')}
                    </td>
                    <td className="min-w-24 px-2 py-2 text-slate-700 hyphens-auto [overflow-wrap:anywhere]">{schaden.status}</td>
                    <td className="py-1 pr-2 text-right">
                      {/* A click goes on to the row. The button is there for the keyboard, and scrolls clear of the head. */}
                      <button
                        type="button"
                        aria-label={`Bearbeiten: ${schaden.beschreibung}`}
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
        <div className="sm:col-span-2">
          <label htmlFor="schaden-beschreibung" className="block text-sm font-medium text-slate-700">Beschreibung</label>
          <textarea
            ref={firstField}
            id="schaden-beschreibung"
            value={formData.beschreibung}
            onChange={(event) => onFieldChange('beschreibung', event.target.value)}
            rows={3}
            className={fieldClass}
          />
        </div>
        <div>
          <label htmlFor="schaden-entstanden" className="block text-sm font-medium text-slate-700">Entstanden am</label>
          <input
            id="schaden-entstanden"
            type="date"
            value={formData.entstandenAm}
            onChange={(event) => onFieldChange('entstandenAm', event.target.value)}
            className={fieldClass}
          />
        </div>
        <div>
          <label htmlFor="schaden-behoben" className="block text-sm font-medium text-slate-700">Behoben am</label>
          <input
            id="schaden-behoben"
            type="date"
            value={formData.behobenAm}
            onChange={(event) => onFieldChange('behobenAm', event.target.value)}
            className={fieldClass}
          />
        </div>
        <div>
          <label htmlFor="schaden-status" className="block text-sm font-medium text-slate-700">Status</label>
          <select
            id="schaden-status"
            value={formData.status}
            onChange={(event) => onFieldChange('status', event.target.value)}
            className={fieldClass}
          >
            {schadenStatusOptions.map((option) => (
              <option key={option} value={option}>
                {option}
              </option>
            ))}
          </select>
        </div>

        <div className="sticky bottom-0 low-screen-long:static -mx-4 grid grid-cols-1 gap-2 bg-slate-50/95 px-4 py-3 pb-[calc(env(safe-area-inset-bottom)+12px)] sm:col-span-2 sm:mx-0 sm:flex sm:flex-wrap sm:justify-end sm:px-0 sm:pb-3">
          {/* Next to the button, because the bar lies over the end of the form. */}
          {formError ? (
            <p className="rounded-lg border border-rose-200 bg-rose-50 px-3 py-2 text-sm text-rose-800 sm:w-full" role="alert">
              {formError}
            </p>
          ) : null}
          {editingSchadenId ? (
            <button
              type="button"
              onClick={() => { onCancelEdit(); goToForm() }}
              disabled={isSaving}
              className="min-h-11 rounded-lg border border-slate-300 px-4 py-2 text-sm text-slate-700 hover:bg-slate-100 disabled:opacity-50"
            >
              Neuer Schaden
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
            {isSaving ? 'Speichern...' : editingSchadenId ? 'Änderungen speichern' : 'Schaden anlegen'}
          </button>
        </div>
      </form>

      {discarding ? <DiscardQuestion onCancel={() => setDiscarding(null)} onDiscard={discarding} /> : null}
    </>
  )
}

export default DamageSection
