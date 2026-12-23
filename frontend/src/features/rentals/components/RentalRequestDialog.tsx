import { useEffect, useState } from 'react'
import { useAuth } from '../../../context/AuthContext'
import { ui } from '../../../design/ui'
import { getFahrzeugBelegung, getFahrzeuge } from '../../../services/fahrzeugApi'
import { sendRentalRequest } from '../../../services/rentalRequestApi'
import type { Fahrzeug } from '../../../types/Fahrzeug'
import type { FahrzeugBelegung } from '../../../types/FahrzeugBelegung'
import { NO_AUTOFILL } from '../../../utils/autofill'
import { toDateKey } from '../../dashboard/utils/dateUtils'
import {
  createRentalRequestForm, describePeriods, findFormError, findOccupancyOfDays, findTakenPeriods, formatPeriod, maxPersons,
  rentableVehicles, toRentalRequestInput, type RentalRequestForm,
} from '../utils'
import { Field, PeriodFields, Required } from './PeriodFields'
import { RentalDialog, RentalError } from './RentalDialog'

type RentalRequestDialogProps = {
  initialDate?: Date | null
  onClose: () => void
  onSent: () => void
}

const messageOf = (error: unknown, fallback: string) => error instanceof Error ? error.message : fallback

/** A guest asks for a vehicle for a time in which it is free (F16). */
export function RentalRequestDialog({ initialDate = null, onClose, onSent }: RentalRequestDialogProps) {
  const { currentUser } = useAuth()
  const [form, setForm] = useState(() => createRentalRequestForm(initialDate, new Date(), currentUser))
  const [vehicles, setVehicles] = useState<Fahrzeug[] | null>(null)
  const [occupancy, setOccupancy] = useState<FahrzeugBelegung[]>([])
  const [loadError, setLoadError] = useState('')
  const [loadAttempt, setLoadAttempt] = useState(0)
  const [error, setError] = useState('')
  const [isSending, setIsSending] = useState(false)

  useEffect(() => {
    let isActive = true
    // Loaded anew, because the calendar behind the dialog may be hours old.
    void Promise.all([getFahrzeuge(), getFahrzeugBelegung({ from: toDateKey(new Date()) })])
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
  }, [loadAttempt])

  function reload() {
    setLoadError('')
    setLoadAttempt((attempt) => attempt + 1)
  }

  const takenPeriods = findTakenPeriods(form.vehicleId, form, occupancy)
  const occupied = findOccupancyOfDays(form.vehicleId, form, occupancy)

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
      isSubmitDisabled={takenPeriods.length > 0 || !vehicles?.length}
      onClose={onClose}
      onSubmit={() => void submit()}
      notice={loadError ? <RentalError onRetry={reload}>{loadError}</RentalError>
        : takenPeriods.length > 0 ? (
          <RentalError>Das Fahrzeug ist in dieser Zeit schon belegt: {describePeriods(takenPeriods)}. Bitte wähle eine andere Zeit oder ein anderes Fahrzeug.</RentalError>
        )
        : error ? <RentalError>{error}</RentalError> : null}
    >
      <p className="text-sm leading-6 text-slate-600">
        Die Disposition prüft deine Anfrage. Erst mit ihrer Zusage ist das Fahrzeug für dich reserviert. Die Antwort bekommst du per E-Mail an <span className="font-semibold text-slate-800 [overflow-wrap:anywhere]">{currentUser?.email}</span>.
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

        <PeriodFields period={form} now={new Date()} onChange={change} />
        {occupied.length > 0 ? (
          <div role="status" className={`rounded-xl border px-4 py-3 text-sm sm:col-span-2 ${ui.attention}`}>
            <p>Zu diesen Zeiten ist das Fahrzeug schon belegt:</p>
            {/* All of them, to find a free time in between. Several days may have many, the keyboard scrolls them too. */}
            <div role="group" aria-label="Belegte Zeiten" tabIndex={0} className="mt-1 max-h-[30dvh] overflow-y-auto">
              <ul className="list-disc space-y-1 pl-5">
                {occupied.map(({ von, bis }) => <li key={von + bis}>{formatPeriod(von, bis)}</li>)}
              </ul>
            </div>
          </div>
        ) : null}

        <Field label="Zweck" isRequired>
          <input value={form.purpose} maxLength={200} onChange={(event) => change({ purpose: event.target.value })} required placeholder="z. B. Vereinsausflug" className={ui.field} />
        </Field>
        <Field label="Personenzahl" isRequired>
          <input type="number" inputMode="numeric" min={1} max={maxPersons} value={form.persons} onChange={(event) => change({ persons: event.target.value })} required className={ui.field} />
        </Field>
        <Field label="Name oder Verein" isRequired>
          <input autoComplete={NO_AUTOFILL} value={form.renter} maxLength={100} onChange={(event) => change({ renter: event.target.value })} required className={ui.field} />
        </Field>
        <Field label="Verantwortliche Person">
          <input autoComplete={NO_AUTOFILL} value={form.responsible} maxLength={100} onChange={(event) => change({ responsible: event.target.value })} className={ui.field} />
        </Field>
        <Field label="Telefon für Rückfragen" isRequired isWide>
          <input type="tel" value={form.phone} maxLength={50} onChange={(event) => change({ phone: event.target.value })} required autoComplete={NO_AUTOFILL} className={ui.field} />
        </Field>
        <Field label="Bemerkung" isWide>
          <textarea value={form.remarks} rows={3} maxLength={600} onChange={(event) => change({ remarks: event.target.value })} className={ui.field} />
        </Field>
      </div>
    </RentalDialog>
  )
}
