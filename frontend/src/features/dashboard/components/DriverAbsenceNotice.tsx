import { CalendarOff } from 'lucide-react'
import { ui } from '../../../design/ui'
import type { Absence } from '../../../types/Absence'
import { formatAbsencePeriod } from '../../absences/utils'

type DriverAbsenceNoticeProps = {
  absences: Absence[]
  driverName: string
  // The driver reads it about the own absence.
  isOwn?: boolean
  className?: string
}

/** Marks a ride whose driver is absent at that time (F04). It is a hint: the driver can stay assigned. */
export function DriverAbsenceNotice({ absences, driverName, isOwn = false, className = '' }: DriverAbsenceNoticeProps) {
  if (absences.length === 0) return null

  return (
    <div className={`flex items-start gap-2 rounded-xl border px-3 py-2 text-sm ${ui.attention} ${className}`}>
      <CalendarOff className="mt-1 h-4 w-4 shrink-0" aria-hidden="true" />
      <p className="min-w-0 break-words">
        <span className="font-semibold">{isOwn ? 'Du bist abwesend:' : 'Fahrer abwesend:'}</span>{' '}
        {isOwn || !driverName ? '' : `${driverName}, `}
        {absences.map(describeAbsence).join(' und ')}
      </p>
    </div>
  )
}

export function AbsencesNotLoaded({ children, className = '' }: { children: string; className?: string }) {
  return (
    <p role="status" className={`rounded-xl border px-3 py-2 text-sm ${ui.attention} ${className}`}>
      Die Abwesenheiten der Fahrer konnten nicht geladen werden. {children}
    </p>
  )
}

const describeAbsence = (absence: Absence) => `${absence.art}, ${formatAbsencePeriod(absence)}`
