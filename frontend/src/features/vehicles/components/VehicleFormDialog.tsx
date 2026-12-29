import { useEffect, useLayoutEffect, useRef, useState, type FormEvent } from 'react'
import { X } from 'lucide-react'
import type {
  FahrzeugFieldConfig,
  FahrzeugFormData,
  FahrzeugFormMode,
} from '../../../types/Fahrzeug'
import type { Schaden, SchadenFormData } from '../../../types/Schaden'
import type { InitiativeSummary } from '../../../types/UserProfile'
import type { Wartung, WartungFormData } from '../../../types/Wartung'
import type { FahrzeugTab } from '../types'
import BlockedPeriodSection from './BlockedPeriodSection'
import DamageSection from './DamageSection'
import MaintenanceSection from './MaintenanceSection'
import { ChangedMeanwhileNotice } from '../../../components/dialogs/ChangedMeanwhileNotice'
import { useAnswerInSight } from '../../../components/dialogs/useAnswerInSight'
import { useDialogAccessibility } from '../../../components/dialogs/useDialogAccessibility'
import type { EntryChange } from '../../../components/dialogs/useOpenedEntry'
import { ui } from '../../../design/ui'

interface VehicleFormDialogProps {
  activeTab: FahrzeugTab
  // With something in their form that is not saved.
  begunTabs: FahrzeugTab[]
  change: EntryChange | null
  detailsError: string
  detailsLoading: boolean
  editingSchadenId: number | null
  editingWartungId: number | null
  formData: FahrzeugFormData
  formError: string
  initativen: InitiativeSummary[]
  isCrudRestricted: boolean
  isSaving: boolean
  mode: FahrzeugFormMode
  schadenFormData: SchadenFormData
  schadenFormError: string
  schaeden: Schaden[]
  schadenStatusOptions: string[]
  schadenSuccessMessage: string
  submitLabel: string
  title: string
  // Begun in the other tabs when the vehicle was saved.
  unsavedEntries: string[]
  // Null while the vehicle is new.
  vehicleId: number | null
  vehicleFormFields: FahrzeugFieldConfig[]
  wartungFormData: WartungFormData
  wartungFormError: string
  wartungen: Wartung[]
  wartungSuccessMessage: string
  onBlockedPeriodBegun: (isBegun: boolean) => void
  onCancelEditSchaden: () => void
  onCancelEditWartung: () => void
  onClose: () => void
  onFieldChange: (fieldName: keyof FahrzeugFormData, value: string) => void
  onSaveSchaden: (event: FormEvent<HTMLFormElement>) => void
  onSaveVehicle: (event: FormEvent<HTMLFormElement>) => void
  onSaveWartung: (event: FormEvent<HTMLFormElement>) => void
  onSchadenFieldChange: (fieldName: keyof SchadenFormData, value: string) => void
  onSetActiveTab: (tab: FahrzeugTab) => void
  onStartEditSchaden: (schaden: Schaden) => void
  onStartEditWartung: (wartung: Wartung) => void
  onWartungFieldChange: (fieldName: keyof WartungFormData, value: string) => void
}

function VehicleFormDialog({
  activeTab,
  begunTabs,
  change,
  detailsError,
  detailsLoading,
  editingSchadenId,
  editingWartungId,
  formData,
  formError,
  initativen,
  isCrudRestricted,
  isSaving,
  mode,
  schadenFormData,
  schadenFormError,
  schaeden,
  schadenStatusOptions,
  schadenSuccessMessage,
  submitLabel,
  title,
  unsavedEntries,
  vehicleId,
  vehicleFormFields,
  wartungFormData,
  wartungFormError,
  wartungen,
  wartungSuccessMessage,
  onBlockedPeriodBegun,
  onCancelEditSchaden,
  onCancelEditWartung,
  onClose,
  onFieldChange,
  onSaveSchaden,
  onSaveVehicle,
  onSaveWartung,
  onSchadenFieldChange,
  onSetActiveTab,
  onStartEditSchaden,
  onStartEditWartung,
  onWartungFieldChange,
}: VehicleFormDialogProps) {
  const { dialogRef, handleKeyDown } = useDialogAccessibility<HTMLDivElement>(onClose, true, { closeOnEscape: false })
  useAnswerInSight(dialogRef)

  // The button to save goes with its tab. The focus stays in the dialog.
  useEffect(() => {
    if (document.activeElement === document.body) dialogRef.current?.focus()
  })

  const submitRef = useRef<HTMLButtonElement>(null)
  const [isBlockedPeriodBusy, setIsBlockedPeriodBusy] = useState(false)
  const isBusy = isSaving || isBlockedPeriodBusy
  const isCreateMode = mode === 'create'

  // Sent with Enter from a field, which is locked now and would lose the focus.
  useLayoutEffect(() => {
    if (isSaving) submitRef.current?.focus()
  }, [isSaving])

  const renderTabButton = (tab: FahrzeugTab, label: string) => (
    <button
      type="button"
      data-tab={tab}
      onClick={() => {
        if (!isCreateMode || tab === 'stammdaten') {
          onSetActiveTab(tab)
        }
      }}
      className={`min-h-11 rounded-lg px-4 py-2 text-sm font-semibold transition ${
        activeTab === tab
          ? 'bg-[#0053a0] text-white'
          : 'bg-slate-100 text-slate-600 hover:bg-slate-200'
      } ${isCreateMode && tab !== 'stammdaten' ? 'cursor-not-allowed opacity-60' : ''}`}
      disabled={isBusy || (isCreateMode && tab !== 'stammdaten')}
    >
      {label}
    </button>
  )

  return (
    <div className="fixed inset-0 z-50 flex items-start justify-center bg-slate-900/50 p-2 backdrop-blur-sm sm:items-center sm:p-4">
      <div
        ref={dialogRef}
        role="dialog"
        aria-modal="true"
        aria-labelledby="vehicle-dialog-title"
        tabIndex={-1}
        onKeyDown={handleKeyDown}
        className="flex h-[calc(100dvh-1rem)] w-full max-w-2xl flex-col overflow-hidden rounded-lg bg-white shadow-lg sm:h-auto sm:max-h-[calc(100dvh-2rem)] low-screen-long:block low-screen-long:overflow-y-auto"
        onClick={(event) => event.stopPropagation()}
      >
        <div className="flex shrink-0 items-center justify-between gap-3 border-b px-4 py-4 sm:px-6">
          <h2 id="vehicle-dialog-title" className="min-w-0 text-xl font-bold text-slate-800">{title}</h2>
          <button
            type="button"
            onClick={onClose}
            disabled={isBusy}
            className="inline-flex min-h-11 min-w-11 items-center justify-center rounded-lg text-slate-500 hover:bg-slate-100 hover:text-slate-700 disabled:opacity-50"
            aria-label="Dialog schließen"
          >
            <X className="h-5 w-5" />
          </button>
        </div>

        {/* Above the part that scrolls. The vehicle itself is saved. */}
        {unsavedEntries.length > 0 ? (
          <p role="alert" className={`shrink-0 border-b px-4 py-3 text-sm sm:px-6 ${ui.attention}`}>
            Das Fahrzeug ist gespeichert. Noch nicht gespeichert: {unsavedEntries.join(', ')}.
          </p>
        ) : null}

        <div className="min-h-0 flex-1 overflow-y-auto px-4 py-4 sm:px-6">
          <ChangedMeanwhileNotice change={change} className="mb-4" />
          <div className="flex flex-wrap gap-2 border-b pb-3">
            {renderTabButton('stammdaten', 'Stammdaten')}
            {renderTabButton('wartungen', 'Wartungen')}
            {renderTabButton('schaeden', 'Schäden')}
            {renderTabButton('sperrzeiten', 'Sperrzeiten')}
          </div>

          <div className="mt-4">
            {activeTab === 'stammdaten' ? (
              <form
                id="vehicle-main-form"
                onSubmit={onSaveVehicle}
                className="grid grid-cols-1 gap-4 sm:grid-cols-2 md:grid-cols-3"
              >
                {/* The answer belongs to what was sent, so nothing changes until it is there. */}
                <fieldset disabled={isSaving} className="contents">
                  {vehicleFormFields.map((field) => {
                    const fieldValue = formData[field.name]
                    const isTextarea = field.type === 'textarea'
                    const isSelect = field.type === 'select'
                    const isKapazitaet = field.name === 'kapazitaet'
                    const isRequired = ['kennzeichen', 'bezeichnung', 'initiativeId', 'kapazitaet', 'kilometerstand', 'betriebsaufnahme'].includes(field.name)
                    const selectOptions =
                      field.name === 'initiativeId'
                        ? initativen.map((initiative) => ({
                            label: initiative.name,
                            value: String(initiative.id),
                          }))
                        : field.options ?? []
                    const fieldSpan = isTextarea ? 'col-span-1 sm:col-span-2 md:col-span-3' : ''

                    return (
                      <div key={field.name} className={fieldSpan}>
                        <label className="block">
                          <span className={ui.label}>
                            {field.label}{isRequired ? <span className="ml-1 text-rose-700" aria-hidden="true">*</span> : null}
                          </span>
                          {isTextarea ? (
                            <textarea
                              value={fieldValue}
                              onChange={(event) => onFieldChange(field.name, event.target.value)}
                              rows={4}
                              maxLength={1000}
                              aria-describedby="vehicle-remarks-counter"
                              className={ui.field}
                            />
                          ) : isSelect ? (
                            <select
                              value={fieldValue}
                              onChange={(event) => onFieldChange(field.name, event.target.value)}
                              required={isRequired}
                              className={ui.field}
                            >
                              {field.name === 'initiativeId' ? (
                                <option value="">Keine Initiative ausgewählt</option>
                              ) : null}
                              {field.name === 'initiativeId' && selectOptions.length === 0 ? (
                                <option value="" disabled>
                                  Keine Initiativen gefunden
                                </option>
                              ) : null}
                              {selectOptions.map((option) => (
                                <option key={option.value} value={option.value}>
                                  {option.label}
                                </option>
                              ))}
                            </select>
                          ) : (
                            <input
                              type={field.type}
                              inputMode={field.inputMode}
                              value={fieldValue}
                              min={isKapazitaet ? 1 : undefined}
                              max={isKapazitaet ? 8 : undefined}
                              required={isRequired}
                              onChange={(event) => {
                                if (isKapazitaet) {
                                  const rawValue = event.target.value
                                  if (!rawValue) {
                                    onFieldChange(field.name, '')
                                    return
                                  }

                                  const numericValue = Number(rawValue)
                                  if (Number.isNaN(numericValue)) {
                                    return
                                  }

                                  const clampedValue = Math.min(Math.max(numericValue, 1), 8)
                                  onFieldChange(field.name, String(clampedValue))
                                  return
                                }

                                onFieldChange(field.name, event.target.value)
                              }}
                              className={ui.field}
                            />
                          )}
                        </label>
                        {isTextarea ? (
                          <p id="vehicle-remarks-counter" className="mt-1 text-right text-xs text-slate-500">{fieldValue.length}/1000 Zeichen</p>
                        ) : null}
                      </div>
                    )
                  })}
                </fieldset>
              </form>
            ) : null}

            {activeTab === 'wartungen' ? (
              <div className="space-y-4">
                {isCreateMode ? (
                  <div className="rounded-lg border border-slate-200 bg-slate-50 px-4 py-3 text-sm text-slate-600">
                    Wartungen können erst nach dem Speichern des Fahrzeugs erfasst werden.
                  </div>
                ) : (
                  <MaintenanceSection
                    detailsError={detailsError}
                    detailsLoading={detailsLoading}
                    editingWartungId={editingWartungId}
                    formData={wartungFormData}
                    formError={wartungFormError}
                    isBegun={begunTabs.includes('wartungen')}
                    isCrudRestricted={isCrudRestricted}
                    isSaving={isSaving}
                    successMessage={wartungSuccessMessage}
                    wartungen={wartungen}
                    onCancelEdit={onCancelEditWartung}
                    onFieldChange={onWartungFieldChange}
                    onSave={onSaveWartung}
                    onStartEdit={onStartEditWartung}
                  />
                )}
              </div>
            ) : null}

            {activeTab === 'schaeden' ? (
              <div className="space-y-4">
                {isCreateMode ? (
                  <div className="rounded-lg border border-slate-200 bg-slate-50 px-4 py-3 text-sm text-slate-600">
                    Schäden können erst nach dem Speichern des Fahrzeugs erfasst werden.
                  </div>
                ) : (
                  <DamageSection
                    detailsError={detailsError}
                    detailsLoading={detailsLoading}
                    editingSchadenId={editingSchadenId}
                    formData={schadenFormData}
                    formError={schadenFormError}
                    isBegun={begunTabs.includes('schaeden')}
                    isCrudRestricted={isCrudRestricted}
                    isSaving={isSaving}
                    schaeden={schaeden}
                    schadenStatusOptions={schadenStatusOptions}
                    successMessage={schadenSuccessMessage}
                    onCancelEdit={onCancelEditSchaden}
                    onFieldChange={onSchadenFieldChange}
                    onSave={onSaveSchaden}
                    onStartEdit={onStartEditSchaden}
                  />
                )}
              </div>
            ) : null}

            {/* The tab of a new vehicle cannot be opened. Only hidden, so that a look at another tab leaves the entries. */}
            {vehicleId !== null ? (
              <div hidden={activeTab !== 'sperrzeiten'}>
                <BlockedPeriodSection key={vehicleId} vehicleId={vehicleId} onBegun={onBlockedPeriodBegun} onBusy={setIsBlockedPeriodBusy} />
              </div>
            ) : null}
          </div>
        </div>

        {activeTab === 'stammdaten' ? (
          <div className="grid max-h-[60dvh] low-screen-long:max-h-none shrink-0 grid-cols-1 gap-2 overflow-y-auto border-t border-slate-200 bg-white px-4 py-4 pb-[calc(env(safe-area-inset-bottom)+12px)] sm:flex sm:flex-wrap sm:justify-end sm:px-6 sm:pb-4">
            {/* Next to the button, because the fields are scrolled. */}
            {formError ? (
              <p className="rounded-xl border border-rose-200 bg-rose-50 px-3 py-2 text-sm text-rose-800 sm:w-full" role="alert">
                {formError}
              </p>
            ) : null}
            <button
              type="button"
              onClick={onClose}
              disabled={isSaving}
              className={ui.secondaryButton}
            >
              Abbrechen
            </button>
            <button
              ref={submitRef}
              type="submit"
              form="vehicle-main-form"
              disabled={isCrudRestricted}
              // While saving only marked, so that the focus stays on it.
              aria-disabled={isSaving || undefined}
              className={`${ui.primaryButton} aria-disabled:opacity-60`}
            >
              {isSaving ? 'Speichern...' : submitLabel}
            </button>
          </div>
        ) : null}
      </div>
    </div>
  )
}

export default VehicleFormDialog
