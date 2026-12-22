import { useEffect, useState, type ReactNode } from 'react'
import { useAuth } from '../../../context/AuthContext'
import { ui } from '../../../design/ui'
import { getFahrzeugBelegung, getFahrzeuge } from '../../../services/fahrzeugApi'
import { sendRentalRequest } from '../../../services/rentalRequestApi'
import type { Fahrzeug } from '../../../types/Fahrzeug'
import type { FahrzeugBelegung } from '../../../types/FahrzeugBelegung'
import { FiveMinuteTimeField } from '../../dashboard/components/FiveMinuteTimeField'
import { toDateKey } from '../../dashboard/utils/dateUtils'
import {
  createRentalRequestForm, describeTakenDays, findFormError, findTakenDays, latestDate, maxPersons, rentableVehicles,
  toRentalRequestInput, withDateFrom, type RentalRequestForm,
} from '../utils'
import { RentalDialog, RentalError } from './RentalDialog'

type RentalRequestDialogProps = {
  initialDate?: Date | null
  onClose: () => void
  onSent: () => void
}

const messageOf = (error: unknown, fallback: string) => error instanceof Error ? error.message : fallback

/** A guest asks for a vehicle on days on which it is free (F16). */
export function RentalRequestDialog({ initialDate = null, onClose, onSent }: RentalRequestDialogProps) {
  const { currentUser } = useAuth()
  const [form, setForm] = useState(() => createRentalRequestForm(initialDate, new Date(), currentUser))
  const [vehicles, setVehicles] = useState<Fahrzeug[] | null>(null)
  const [occupancy, setOccupancy] = useState<FahrzeugBelegung[]>([])
  const [loadError, setLoadError] = useState('')
  const [error, setError] = useState('')
  const [isSending, setIsSending] = useState(false)

  useEffect(() => {
    let isActive = true
    // Loaded anew, because the calendar behind the dialog may be hours old.
    void Promise.all([getFahrzeuge(), getFahrzeugBelegung()])
      .then(([loaded, taken]) => {
        if (!isActive) return
        const rentable = rentableVehicles(loaded)
        setVehicles(rentable)
        setOccupancy(taken)
        if (rentable.length === 1) setForm((current) => current.vehicleId ? current : { ...current, vehicleId: String(rentable[0].id) })
      })
      .catch((reason: unknown) => {
        if (isActive) setLoadError(messageOf(reason, 'Die Fahrzeuge konnten nicht geladen werden.'))
      })
    return () => { isActive = false }
  }, [])

  const now = new Date()
  const takenDays = findTakenDays(form, occupancy, now)

  function change(changes: Partial<RentalRequestForm>) {
    setError('')
    setForm((current) => ({ ...current, ...changes }))
  }

  async function submit() {
    const problem = findFormError(form, new Date())
    setError(problem ?? '')
    if (problem) return

    setIsSending(true)
    try {
      await sendRentalRequest(toRentalRequestInput(form))
      onSent()
    } catch (reason) {
      setError(messageOf(reason, 'Die Mietanfrage konnte nicht gesendet werden.'))
      setIsSending(false)
    }
  }

  return (
    <RentalDialog
      title="Mietanfrage stellen"
      submitLabel="Anfrage senden"
      isSending={isSending}
      isSubmitDisabled={takenDays.length > 0 || !vehicles?.length}
      onClose={onClose}
      onSubmit={() => void submit()}
      notice={loadError ? <RentalError>{loadError}</RentalError>
        : takenDays.length > 0 ? <RentalError>{describeTakenDays(takenDays)}</RentalError>
        : error ? <RentalError>{error}</RentalError> : null}
    >
      <p className="text-sm leading-6 text-slate-600">
        Die Disposition prüft deine Anfrage. Die Antwort bekommst du per E-Mail an <span className="font-semibold text-slate-800 [overflow-wrap:anywhere]">{currentUser?.email}</span>.
        Felder mit <Required /> sind Pflicht.
      </p>
      <div className="mt-4 grid grid-cols-1 gap-4 sm:grid-cols-2">
        <Field label="Fahrzeug" isRequired isWide>
          <select value={form.vehicleId} onChange={(event) => change({ vehicleId: event.target.value })} required className={ui.field}>
            <option value="">{vehicles === null && !loadError ? 'Fahrzeuge werden geladen …' : 'Fahrzeug auswählen'}</option>
            {vehicles?.map((vehicle) => <option key={vehicle.id} value={vehicle.id}>{vehicle.bezeichnung} ({vehicle.kennzeichen})</option>)}
          </select>
        </Field>
        {vehicles?.length === 0 ? <p className="text-sm text-slate-700 sm:col-span-2">Zurzeit gibt es kein Fahrzeug, das du mieten kannst.</p> : null}

        <Field label="Datum von" isRequired>
          <input type="date" value={form.dateFrom} min={toDateKey(now)} max={latestDate(now)} onChange={(event) => { setError(''); setForm(withDateFrom(form, event.target.value)) }} required className={ui.field} />
        </Field>
        <TimeField label="Uhrzeit von" value={form.timeFrom} onChange={(timeFrom) => change({ timeFrom })} />
        <Field label="Datum bis" isRequired>
          <input type="date" value={form.dateTo} min={form.dateFrom || toDateKey(now)} max={latestDate(now)} onChange={(event) => change({ dateTo: event.target.value })} required className={ui.field} />
        </Field>
        <TimeField label="Uhrzeit bis" value={form.timeTo} onChange={(timeTo) => change({ timeTo })} />

        <Field label="Zweck" isRequired>
          <input value={form.purpose} maxLength={200} onChange={(event) => change({ purpose: event.target.value })} required placeholder="z. B. Vereinsausflug" className={ui.field} />
        </Field>
        <Field label="Personenzahl" isRequired>
          <input type="number" inputMode="numeric" min={1} max={maxPersons} value={form.persons} onChange={(event) => change({ persons: event.target.value })} required className={ui.field} />
        </Field>
        <Field label="Name oder Verein" isRequired>
          <input value={form.renter} maxLength={100} onChange={(event) => change({ renter: event.target.value })} required className={ui.field} />
        </Field>
        <Field label="Verantwortliche Person">
          <input value={form.responsible} maxLength={100} onChange={(event) => change({ responsible: event.target.value })} className={ui.field} />
        </Field>
        <Field label="Telefon für Rückfragen" isRequired isWide>
          <input type="tel" value={form.phone} maxLength={50} onChange={(event) => change({ phone: event.target.value })} required autoComplete="tel" className={ui.field} />
        </Field>
        <Field label="Bemerkung" isWide>
          <textarea value={form.remarks} rows={3} maxLength={1000} onChange={(event) => change({ remarks: event.target.value })} className={ui.field} />
        </Field>
      </div>
    </RentalDialog>
  )
}

function Required() {
  return <span className="text-rose-700" aria-hidden="true">*</span>
}

function Field({ label, isRequired = false, isWide = false, children }: { label: string; isRequired?: boolean; isWide?: boolean; children: ReactNode }) {
  return (
    <label className={`${ui.label} ${isWide ? 'sm:col-span-2' : ''}`}>
      {label} {isRequired ? <Required /> : null}
      {children}
    </label>
  )
}

// Two lists, each with a name of its own for screen readers.
function TimeField({ label, value, onChange }: { label: string; value: string; onChange: (value: string) => void }) {
  return (
    <div>
      <span className={ui.label} aria-hidden="true">{label} <Required /></span>
      <FiveMinuteTimeField
        label={label}
        value={value}
        onChange={onChange}
        wrapperClassName="grid grid-cols-[minmax(0,1fr)_auto_minmax(0,1fr)] items-center gap-2"
        fieldClassName={ui.field}
      />
    </div>
  )
}
