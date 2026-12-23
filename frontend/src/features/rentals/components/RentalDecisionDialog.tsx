import { useEffect, useState } from 'react'
import { AlertTriangle } from 'lucide-react'
import { ui } from '../../../design/ui'
import { RideOverlapError } from '../../../services/fahrtApi'
import { getFahrzeuge } from '../../../services/fahrzeugApi'
import { acceptRentalRequest, rejectRentalRequest } from '../../../services/rentalRequestApi'
import type { Fahrzeug } from '../../../types/Fahrzeug'
import type { RentalRequest } from '../../../types/RentalRequest'
import { describeAvailability, toPeriod } from '../../vehicles/blockedPeriods'
import { BlockedVehicleHint } from '../../vehicles/components/BlockedVehicleHint'
import { useBlockedPeriods } from '../../vehicles/hooks/useBlockedPeriods'
import { endOf, formatPeriod, isComplete, rentableVehicles, startOf, toRentalPeriod } from '../utils'
import { Field, PeriodFields } from './PeriodFields'
import { RentalDialog, RentalError } from './RentalDialog'

type RentalDecisionDialogProps = {
  request: RentalRequest
  decision: 'accept' | 'reject'
  onClose: () => void
  onDecided: (request: RentalRequest) => void
  // Somebody else may have decided meanwhile.
  onFailed: () => void
}

/** The disposition accepts a request, which plans the rental, or rejects it. The guest gets a mail (F16). */
export function RentalDecisionDialog({ request, decision, onClose, onDecided, onFailed }: RentalDecisionDialogProps) {
  const isAccepting = decision === 'accept'
  const [vehicles, setVehicles] = useState<Fahrzeug[] | null>(null)
  const [loadError, setLoadError] = useState('')
  const [loadAttempt, setLoadAttempt] = useState(0)
  // Without them the server still asks before it accepts.
  const { blockedPeriods } = useBlockedPeriods(isAccepting)
  const [vehicleId, setVehicleId] = useState(request.fahrzeugId === null ? '' : String(request.fahrzeugId))
  const [period, setPeriod] = useState(() => toRentalPeriod(request.von, request.bis))
  const [answer, setAnswer] = useState('')
  const [overlap, setOverlap] = useState<RideOverlapError | null>(null)
  const [error, setError] = useState('')
  const [isSending, setIsSending] = useState(false)

  useEffect(() => {
    if (!isAccepting) return
    let isActive = true
    void getFahrzeuge()
      .then((loaded) => {
        if (isActive) setVehicles(rentableVehicles(loaded).filter((vehicle) => vehicle.initiativeId === request.initiativeId))
      })
      .catch((reason: unknown) => {
        if (isActive) setLoadError(reason instanceof Error ? reason.message : 'Die Fahrzeuge konnten nicht geladen werden.')
      })
    return () => { isActive = false }
  }, [isAccepting, request.initiativeId, loadAttempt])

  function reload() {
    setLoadError('')
    setLoadAttempt((attempt) => attempt + 1)
  }

  // The one asked for may have been taken out of service since.
  const vehicle = vehicles?.find((entry) => String(entry.id) === vehicleId)

  const rentalTime = toPeriod(period.dateFrom, period.timeFrom, period.dateTo, period.timeTo)
  const markOf = (id: number) => {
    const availability = describeAvailability(blockedPeriods, id, rentalTime)
    return availability ? `, ${availability}` : ''
  }

  // What was said about the former vehicle or time does not count any more.
  function changePlan(change: () => void) {
    change()
    setOverlap(null)
    setError('')
  }

  async function submit() {
    if (isAccepting && !vehicle) {
      setError('Bitte wähle ein Fahrzeug aus.')
      return
    }
    if (isAccepting && !isComplete(period)) {
      setError('Bitte gib an, von wann bis wann das Fahrzeug vermietet wird.')
      return
    }
    if (isAccepting && endOf(period) <= startOf(period)) {
      setError('Das Ende muss nach dem Beginn liegen.')
      return
    }

    setError('')
    setIsSending(true)
    try {
      onDecided(isAccepting
        ? await acceptRentalRequest(request.id, { fahrzeugId: Number(vehicleId), von: startOf(period), bis: endOf(period), antwort: answer }, { confirmOverlaps: overlap !== null })
        : await rejectRentalRequest(request.id, { antwort: answer }))
    } catch (reason) {
      if (reason instanceof RideOverlapError) {
        setOverlap(reason)
      } else {
        setOverlap(null)
        setError(reason instanceof Error ? reason.message : 'Die Entscheidung konnte nicht gespeichert werden.')
        onFailed()
      }
      setIsSending(false)
    }
  }

  return (
    <RentalDialog
      title={isAccepting ? 'Mietanfrage annehmen' : 'Mietanfrage ablehnen'}
      submitLabel={!isAccepting ? 'Anfrage ablehnen' : overlap ? 'Trotzdem annehmen' : 'Anfrage annehmen'}
      isDanger={!isAccepting}
      isSending={isSending}
      isSubmitDisabled={isAccepting && vehicles === null}
      onClose={onClose}
      onSubmit={() => void submit()}
      notice={loadError ? <RentalError onRetry={reload}>{loadError}</RentalError> : error ? <RentalError>{error}</RentalError> : overlap ? (
        <div role="alert" className={`mb-3 rounded-xl border px-4 py-3 text-sm ${ui.attention}`}>
          <p className="flex items-start gap-2 font-semibold">
            <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" aria-hidden="true" />
            Mögliche Überschneidung: {overlap.message}
          </p>
          <div role="group" aria-label="Überschneidungen" tabIndex={0} className="mt-2 max-h-[20dvh] overflow-y-auto">
            <ul className="list-disc space-y-1 pl-5">
              {overlap.overlaps.map((entry) => <li key={`${entry.fahrtId}-${entry.art}-${entry.startzeit}`}>{entry.hinweis}</li>)}
            </ul>
          </div>
        </div>
      ) : null}
    >
      <p className="break-words text-base font-semibold text-slate-800">{request.mieter}</p>
      <p className="mt-1 text-sm text-slate-700">Angefragt: {formatPeriod(request.von, request.bis)}</p>
      <p className="mt-3 text-sm leading-6 text-slate-600">
        {isAccepting
          ? 'Fahrzeug und Zeitraum kannst du vorher ändern. Danach steht die Vermietung im Kalender, das Fahrzeug ist genau für diese Zeit belegt und der Gast bekommt eine E-Mail.'
          : 'Der Gast bekommt eine E-Mail. Eine kurze Begründung hilft ihm weiter.'}
      </p>

      {isAccepting ? (
        <div className="mt-4 grid grid-cols-1 gap-4 sm:grid-cols-2">
          <Field label="Fahrzeug" isRequired isWide>
            <select value={vehicle ? vehicleId : ''} onChange={(event) => changePlan(() => setVehicleId(event.target.value))} required className={ui.field}>
              <option value="">{vehicles === null && !loadError ? 'Fahrzeuge werden geladen …' : 'Fahrzeug auswählen'}</option>
              {vehicles?.map((entry) => <option key={entry.id} value={entry.id}>{entry.bezeichnung} ({entry.kennzeichen}), {entry.kapazitaet} Plätze{markOf(entry.id)}</option>)}
            </select>
          </Field>
          <PeriodFields period={period} now={new Date()} onChange={(changes) => changePlan(() => setPeriod((current) => ({ ...current, ...changes })))} />
        </div>
      ) : null}
      {isAccepting ? <BlockedVehicleHint blocks={blockedPeriods} vehicleId={vehicle?.id ?? null} period={rentalTime} /> : null}
      {isAccepting && vehicle && request.personenzahl > vehicle.kapazitaet ? (
        <p role="status" className={`mt-3 rounded-xl border px-4 py-3 text-sm ${ui.attention}`}>
          Angefragt sind {request.personenzahl} Personen, das Fahrzeug hat {vehicle.kapazitaet} Fahrgastplätze.
        </p>
      ) : null}

      <label className={`mt-4 ${ui.label}`}>
        Nachricht an den Gast (freiwillig)
        <textarea value={answer} rows={3} maxLength={1000} onChange={(event) => setAnswer(event.target.value)} className={ui.field} />
      </label>
    </RentalDialog>
  )
}
