import { ui } from '../../../design/ui'
import type { Initiative } from '../../../types/Initiative'
import { Field, Required } from '../../rentals/components/PeriodFields'
import { RentalDialog, RentalError } from '../../rentals/components/RentalDialog'
import type { InitiativeFormState } from '../types'
import { formatDateDisplay } from '../utils'

type InitiativeFormDialogProps = {
  mode: 'create' | 'edit'
  form: InitiativeFormState
  initiative?: Initiative
  error: string | null
  isSaving: boolean
  onClose: () => void
  onSubmit: () => void
  onFieldChange: (field: keyof InitiativeFormState, value: string) => void
}

export function InitiativeFormDialog({
  mode,
  form,
  initiative,
  error,
  isSaving,
  onClose,
  onSubmit,
  onFieldChange,
}: InitiativeFormDialogProps) {
  const isCreate = mode === 'create'
  // Only shown, the server sets them.
  const givenValues = [
    ['ID', isCreate ? 'Wird automatisch vergeben' : initiative?.id],
    ['Angelegt am', isCreate ? 'Wird automatisch gesetzt' : formatDateDisplay(initiative?.angelegtAm)],
    ['Geändert am', isCreate ? 'Wird automatisch gesetzt' : formatDateDisplay(initiative?.geaendertAm)],
  ] as const

  return (
    <RentalDialog
      title={isCreate ? 'Initiative hinzufügen' : 'Initiative bearbeiten'}
      submitLabel="Speichern"
      sendingLabel="Wird gespeichert …"
      isSending={isSaving}
      onClose={onClose}
      onSubmit={onSubmit}
      notice={error ? <RentalError>{error}</RentalError> : null}
    >
      <p className="text-sm leading-6 text-slate-600">Felder mit <Required /> sind Pflicht.</p>
      <div className="mt-4 grid gap-4 sm:grid-cols-2">
        <Field label="Name" isRequired>
          <input type="text" value={form.name} onChange={(event) => onFieldChange('name', event.target.value)} required placeholder="z. B. Neue Initiative" className={ui.field} />
        </Field>
        <Field label="Beschreibung">
          <input type="text" value={form.beschreibung} onChange={(event) => onFieldChange('beschreibung', event.target.value)} placeholder="Beschreibung der Initiative" className={ui.field} />
        </Field>
      </div>
      <div className="mt-4 grid gap-4 sm:grid-cols-3">
        {givenValues.map(([label, value]) => (
          <Field key={label} label={label}>
            <input type="text" disabled value={value} className="mt-1 min-h-11 w-full cursor-not-allowed rounded-xl border border-slate-200 bg-slate-50 px-3 py-2 text-sm text-slate-500" />
          </Field>
        ))}
      </div>
    </RentalDialog>
  )
}
