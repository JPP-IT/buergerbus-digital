import type { Fahrgast } from '../../../types/Fahrgast'
import { formatDateDisplay } from '../utils'

type PassengerDetailsCardProps = {
  selectedGuest: Fahrgast
}

export function PassengerDetailsCard({ selectedGuest }: PassengerDetailsCardProps) {
  return (
    <div className="px-4 pb-5 text-xs text-slate-500 sm:px-6 sm:pb-6">
      <dl className="grid grid-cols-1 gap-2 sm:grid-cols-3">
        <div>
          <dt className="font-semibold text-slate-600">Festnetznummer</dt>
          <dd>{selectedGuest.festnetznummer || '-'}</dd>
        </div>
        <div>
          <dt className="font-semibold text-slate-600">Handynummer</dt>
          <dd>{selectedGuest.handynummer || '-'}</dd>
        </div>
        <div>
          <dt className="font-semibold text-slate-600">Hinweise</dt>
          <dd className="break-words">{selectedGuest.hinweise || '-'}</dd>
        </div>
      </dl>
      <p className="mt-3">Letzte Nutzung: {formatDateDisplay(selectedGuest.letzteNutzung)}</p>
    </div>
  )
}
