import { Ban, CalendarOff } from 'lucide-react'
import { rideStatusLegend } from '../../../config/rideStatusConfig'

// Drivers see only the own absences, so the sign does not speak of the others.
export function StatusLegend({ isFahrer }: { isFahrer: boolean }) {
  return (
    <div className="mt-5 flex flex-wrap gap-x-6 gap-y-2 border-t border-slate-200 pt-5">
      {rideStatusLegend.map((status) => (
        <div key={status.label} className="inline-flex items-center gap-2 text-sm text-slate-500">
          <span className={`h-3 w-3 rounded-full ${status.color}`} />
          {status.label}
        </div>
      ))}
      <div className="inline-flex items-center gap-2 text-sm text-slate-500">
        <Ban className="h-4 w-4 shrink-0 text-amber-800" aria-hidden="true" />
        Fahrzeug gesperrt
      </div>
      <div className="inline-flex items-center gap-2 text-sm text-slate-500">
        <CalendarOff className="h-3.5 w-3.5 shrink-0" aria-hidden="true" />
        {isFahrer ? 'Du bist abwesend' : 'Fahrer abwesend'}
      </div>
    </div>
  )
}
