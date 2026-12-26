import { useEffect, useRef, useState } from 'react'
import { ChangedMeanwhileNotice } from '../../../components/dialogs/ChangedMeanwhileNotice'
import { useOpenedEntry } from '../../../components/dialogs/useOpenedEntry'
import { INPUT_LIMITS } from '../../../config/inputLimits'
import { ui } from '../../../design/ui'
import { NotFoundError } from '../../../services/fahrtApi'
import { createZieladresse, getZieladressen, updateZieladresse } from '../../../services/zieladresseApi'
import type { Initiative } from '../../../types/Initiative'
import type { Zieladresse } from '../../../types/Zieladresse'
import { NO_AUTOFILL } from '../../../utils/autofill'
import { Field, Required } from '../../rentals/components/PeriodFields'
import { RentalDialog, RentalError } from '../../rentals/components/RentalDialog'
import { createTargetAddressForm, findTargetAddressFormError, targetAddressFields, toTargetAddressInput, type TargetAddressForm } from '../utils'

type TargetAddressFormDialogProps = {
  // null adds a new one.
  address: Zieladresse | null
  // The initiative that is chosen in advance for a new one.
  initiativeId: number | null
  initiatives: Initiative[]
  isAdmin: boolean
  onClose: () => void
  // isOpen: whether the form was still open when the answer came.
  onSaved: (address: Zieladresse, isOpen: boolean) => void
  // They were loaded again, because somebody else has changed the address.
  onReloaded: (addresses: Zieladresse[]) => void
}

export function TargetAddressFormDialog({ address, initiativeId, initiatives, isAdmin, onClose, onSaved, onReloaded }: TargetAddressFormDialogProps) {
  const [form, setForm] = useState(() => createTargetAddressForm(address, initiativeId))
  const [error, setError] = useState('')
  const [isSaving, setIsSaving] = useState(false)
  const opened = useOpenedEntry(targetAddressFields(initiatives), address && { form, version: address.version })
  const isOpen = useRef(true)

  useEffect(() => {
    isOpen.current = true
    return () => { isOpen.current = false }
  }, [])

  function change(changes: Partial<TargetAddressForm>) {
    setError('')
    setForm((current) => ({ ...current, ...changes }))
  }

  async function loadCurrent(id: number) {
    const addresses = await getZieladressen()
    const current = addresses.find((item) => item.id === id)
    if (!current) throw new NotFoundError('Diese Zieladresse gibt es nicht mehr.')
    onReloaded(addresses)
    return { form: createTargetAddressForm(current), version: current.version }
  }

  async function save() {
    const problem = findTargetAddressFormError(form, isAdmin)
    setError(problem ?? '')
    if (problem) return

    setIsSaving(true)
    try {
      const input = toTargetAddressInput(form, isAdmin)
      const saved = address
        ? await updateZieladresse(address.id, { ...input, version: opened.version() })
          .catch(async (reason: unknown) => setForm(await opened.goOnFromCurrent(reason, form, () => loadCurrent(address.id))))
        : await createZieladresse(input)
      if (saved) return onSaved(saved, isOpen.current)
    } catch (problem) {
      setError(problem instanceof Error ? problem.message : 'Die Zieladresse konnte nicht gespeichert werden.')
    }
    setIsSaving(false)
  }

  return (
    <RentalDialog
      title={address ? 'Zieladresse bearbeiten' : 'Zieladresse hinzufügen'}
      submitLabel={address ? 'Änderungen speichern' : 'Zieladresse anlegen'}
      sendingLabel="Wird gespeichert …"
      isSending={isSaving}
      onClose={onClose}
      onSubmit={() => void save()}
      notice={error ? <RentalError>{error}</RentalError> : null}
    >
      <ChangedMeanwhileNotice change={opened.change} className="mb-4" />
      <p className="text-sm leading-6 text-slate-600">Felder mit <Required /> sind Pflicht.</p>
      <div className="mt-4 grid grid-cols-1 gap-4 sm:grid-cols-2">
        <Field label="Bezeichnung" isRequired isWide>
          <input value={form.name} maxLength={INPUT_LIMITS.text} onChange={(event) => change({ name: event.target.value })} required placeholder="z. B. Ärztehaus am Markt" className={ui.field} />
        </Field>
        <Field label="Adresse" isRequired isWide>
          <input value={form.address} maxLength={INPUT_LIMITS.text} onChange={(event) => change({ address: event.target.value })} required autoComplete={NO_AUTOFILL} placeholder="Straße Hausnummer, PLZ Ort" className={ui.field} />
        </Field>
        <Field label="Hinweise" isWide>
          <textarea value={form.hints} rows={3} maxLength={INPUT_LIMITS.remark} onChange={(event) => change({ hints: event.target.value })} placeholder="z. B. Eingang über den Hof" className={ui.field} />
        </Field>
        {isAdmin ? (
          <Field label="Initiative" isRequired isWide>
            <select value={form.initiativeId} onChange={(event) => change({ initiativeId: event.target.value })} required className={ui.field}>
              <option value="" disabled>Bitte wählen</option>
              {initiatives.map((initiative) => <option key={initiative.id} value={initiative.id}>{initiative.name}</option>)}
            </select>
          </Field>
        ) : null}
      </div>
    </RentalDialog>
  )
}
