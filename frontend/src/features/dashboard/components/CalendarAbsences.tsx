import { CalendarOff } from 'lucide-react'
import { formatAbsencePeriod } from '../../absences/utils'
import { countAbsentDrivers, describeAbsentDrivers, type NamedAbsence } from '../utils/driverAbsences'

// Absent drivers in the calendar (F04). Grey, so that the rides stay in front. The month and the week hide it from
// screen readers, because the name of the day tells it there.

type DayProps = { absences: NamedAbsence[]; day: Date }

/** The month has room for a sign only, with the number if several drivers are absent. */
export function AbsenceSign({ absences, day }: DayProps) {
  if (absences.length === 0) return null
  const count = countAbsentDrivers(absences)

  return (
    <span
      className="inline-flex items-center gap-0.5 text-xs font-semibold leading-none text-slate-600"
      title={`Abwesend: ${describeAbsentDrivers(absences, day)}`}
      aria-hidden="true"
    >
      <CalendarOff className="h-3.5 w-3.5 shrink-0" />
      {count > 1 ? count : null}
    </span>
  )
}

/** The week names the drivers. */
export function AbsentDriverNames({ absences, day }: DayProps) {
  if (absences.length === 0) return null

  return (
    <span className="flex w-full min-w-0 items-start gap-1.5 text-sm text-slate-600" aria-hidden="true">
      <CalendarOff className="mt-1 h-3.5 w-3.5 shrink-0" />
      <span className="min-w-0 break-words">{describeAbsentDrivers(absences, day)}</span>
    </span>
  )
}

/** The day also tells kind and period. */
export function AbsencesOfDay({ absences, className = '' }: { absences: NamedAbsence[]; className?: string }) {
  if (absences.length === 0) return null

  return (
    <div className={`flex items-start gap-2 rounded-xl border border-slate-200 bg-slate-50 px-3 py-2 text-sm text-slate-600 ${className}`}>
      <CalendarOff className="mt-1 h-4 w-4 shrink-0" aria-hidden="true" />
      <div className="min-w-0 break-words">
        <p className="font-semibold">Abwesend</p>
        <ul>
          {absences.map((absence) => (
            <li key={absence.id}>{absence.name}: {absence.art}, {formatAbsencePeriod(absence)}</li>
          ))}
        </ul>
      </div>
    </div>
  )
}
