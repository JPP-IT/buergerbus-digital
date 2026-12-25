import type { ReactNode } from 'react'
import { ui } from '../../../design/ui'
import type { RentalRequest, RentalRequestStatus } from '../../../types/RentalRequest'
import { toTelHref } from '../../dashboard/utils/phoneLink'
import { formatPeriod } from '../utils'
import { formatMomentDay } from '../../../utils/berlinTime'

const statusLook: Record<RentalRequestStatus, string> = {
  Offen: ui.attention,
  Angenommen: ui.success,
  Abgelehnt: ui.danger,
  Entfallen: ui.danger,
}

type RentalRequestCardProps = {
  request: RentalRequest
  // The disposition sees who asks and decides, a guest only sees the own requests.
  isPlanning: boolean
  // Admins see the requests of all initiatives.
  showInitiative: boolean
  onDecide: (request: RentalRequest, decision: 'accept' | 'reject') => void
}

const linkClass = 'inline-flex min-h-11 items-center font-semibold text-[#0053a0] underline underline-offset-2 [overflow-wrap:anywhere]'

export function RentalRequestCard({ request, isPlanning, showInitiative, onDecide }: RentalRequestCardProps) {
  const phoneHref = toTelHref(request.telefon)
  const isOpen = request.status === 'Offen'

  return (
    <article aria-label={`${request.mieter}, ${formatPeriod(request.von, request.bis)}`} className="rounded-2xl border border-slate-200 bg-white p-4 sm:p-5">
      <div className="flex flex-wrap items-start justify-between gap-2">
        <h3 className="min-w-0 break-words text-lg font-bold text-slate-800">{formatPeriod(request.von, request.bis)}</h3>
        <span className={`shrink-0 rounded-full border px-3 py-1 text-xs font-semibold ${statusLook[request.status]}`}>{request.status}</span>
      </div>

      <dl className="mt-3 grid grid-cols-1 gap-x-6 gap-y-3 text-sm sm:grid-cols-2 lg:grid-cols-3">
        <Entry label="Name oder Verein">{request.mieter}</Entry>
        <Entry label="Fahrzeug">{request.fahrzeug ?? 'nicht mehr vorhanden'}</Entry>
        {showInitiative && request.initiative ? <Entry label="Initiative">{request.initiative}</Entry> : null}
        <Entry label="Zweck">{request.zweck}</Entry>
        <Entry label="Personenzahl">{request.personenzahl}</Entry>
        {request.ansprechperson ? <Entry label="Verantwortliche Person">{request.ansprechperson}</Entry> : null}
        <Entry label="Telefon">{isPlanning && phoneHref ? <a href={phoneHref} className={linkClass}>{request.telefon}</a> : request.telefon}</Entry>
        {isPlanning && request.email ? <Entry label="E-Mail"><a href={`mailto:${request.email}`} className={linkClass}>{request.email}</a></Entry> : null}
        <Entry label="Angefragt am">{formatMomentDay(request.angelegtAm)}</Entry>
        {request.bearbeitetAm ? (
          <Entry label="Entschieden am">{formatMomentDay(request.bearbeitetAm)}{request.bearbeitetVon ? ` von ${request.bearbeitetVon}` : ''}</Entry>
        ) : null}
        {request.bemerkung ? <Entry label="Bemerkung" isWide>{request.bemerkung}</Entry> : null}
        {request.antwort ? <Entry label={isPlanning ? 'Nachricht an den Gast' : 'Nachricht der Disposition'} isWide>{request.antwort}</Entry> : null}
      </dl>

      {request.status === 'Entfallen' ? (
        <p className="mt-3 text-sm text-slate-700">
          {isPlanning
            ? 'Die Vermietung war angenommen, ist im Kalender aber nicht mehr eingeplant. Der Gast bekommt dazu eine E-Mail, wenn sein Konto noch aktiv ist und zur Initiative gehört. Sonst gib ihm bitte selbst Bescheid.'
            : 'Die Vermietung war angenommen, findet aber nicht mehr statt. Bei Fragen wende dich bitte an deine Bürgerbus-Initiative.'}
        </p>
      ) : null}

      {isPlanning && isOpen ? (
        <div className="mt-4 flex flex-col gap-2 sm:flex-row sm:gap-3">
          <button type="button" onClick={() => onDecide(request, 'accept')} className={ui.primaryButton}>Annehmen</button>
          <button type="button" onClick={() => onDecide(request, 'reject')} className={ui.secondaryButton}>Ablehnen</button>
        </div>
      ) : null}
    </article>
  )
}

function Entry({ label, isWide = false, children }: { label: string; isWide?: boolean; children: ReactNode }) {
  return (
    <div className={`min-w-0 ${isWide ? 'sm:col-span-2 lg:col-span-3' : ''}`}>
      <dt className="text-xs font-semibold text-slate-600">{label}</dt>
      <dd className="mt-0.5 whitespace-pre-line break-words text-slate-800">{children}</dd>
    </div>
  )
}
