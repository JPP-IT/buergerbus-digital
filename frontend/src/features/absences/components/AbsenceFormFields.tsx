import { useEffect, useRef } from 'react'
import { ui } from '../../../design/ui'
import { Field, TimeField } from '../../rentals/components/PeriodFields'
import { latestDate, withDateFrom } from '../../rentals/utils'
import type { AbsenceKind } from '../../../types/Absence'
import { absenceKinds, type AbsenceForm } from '../utils'

export function AbsenceFormFields({ form, onChange }: { form: AbsenceForm; onChange: (changes: Partial<AbsenceForm>) => void }) {
  const firstField = useRef<HTMLSelectElement>(null)
  const latest = latestDate(new Date())

  // The form takes the place of the button that opened it.
  useEffect(() => { firstField.current?.focus() }, [])

  return (
    <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
      <Field label="Art" isRequired isWide>
        <select ref={firstField} value={form.kind} onChange={(event) => onChange({ kind: event.target.value as AbsenceKind | '' })} required className={ui.field}>
          <option value="">Bitte wählen</option>
          {absenceKinds.map((kind) => <option key={kind} value={kind}>{kind}</option>)}
        </select>
      </Field>
      <p className="text-sm text-slate-600 sm:col-span-2">Die Uhrzeit ist freiwillig. Ohne sie gilt der ganze Tag.</p>
      {/* It may have started already, for example when somebody falls ill. */}
      <Field label="Datum von" isRequired>
        <input type="date" value={form.dateFrom} max={latest} onChange={(event) => onChange(withDateFrom(form, event.target.value))} required className={ui.field} />
      </Field>
      <TimeField label="Uhrzeit von (optional)" isRequired={false} value={form.timeFrom} onChange={(timeFrom) => onChange({ timeFrom })} />
      <Field label="Datum bis" isRequired>
        <input type="date" value={form.dateTo} min={form.dateFrom || undefined} max={latest} onChange={(event) => onChange({ dateTo: event.target.value })} required className={ui.field} />
      </Field>
      <TimeField label="Uhrzeit bis (optional)" isRequired={false} value={form.timeTo} onChange={(timeTo) => onChange({ timeTo })} />
    </div>
  )
}
