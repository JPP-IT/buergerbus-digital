import { ui } from '../../../design/ui'
import type { Absence } from '../../../types/Absence'
import { formatAbsencePeriod, isCurrent } from '../utils'

export function AbsenceSummary({ absence }: { absence: Absence }) {
  return (
    <div className="min-w-0 text-sm">
      <p className="flex flex-wrap items-center gap-x-2 gap-y-1 font-semibold text-slate-800">
        {absence.art}
        {isCurrent(absence, new Date()) ? <span className={`rounded-full border px-2 py-0.5 text-xs font-semibold ${ui.attention}`}>Zurzeit</span> : null}
      </p>
      <p className="mt-1 text-slate-700">{formatAbsencePeriod(absence)}</p>
    </div>
  )
}
