import type { ReactNode } from 'react'
import { ui } from '../../../design/ui'
import { FiveMinuteTimeField } from '../../dashboard/components/FiveMinuteTimeField'
import { toDateKey } from '../../dashboard/utils/dateUtils'
import { latestDate, withDateFrom, type RentalPeriod } from '../utils'

/** From when until when the vehicle is needed. To be used in a grid of two columns. */
export function PeriodFields({ period, now, onChange }: { period: RentalPeriod; now: Date; onChange: (changes: Partial<RentalPeriod>) => void }) {
  return (
    <>
      <Field label="Datum von" isRequired>
        <input type="date" value={period.dateFrom} min={toDateKey(now)} max={latestDate(now)} onChange={(event) => onChange(withDateFrom(period, event.target.value))} required className={ui.field} />
      </Field>
      <TimeField label="Uhrzeit von" value={period.timeFrom} onChange={(timeFrom) => onChange({ timeFrom })} />
      <Field label="Datum bis" isRequired>
        <input type="date" value={period.dateTo} min={period.dateFrom || toDateKey(now)} max={latestDate(now)} onChange={(event) => onChange({ dateTo: event.target.value })} required className={ui.field} />
      </Field>
      <TimeField label="Uhrzeit bis" value={period.timeTo} onChange={(timeTo) => onChange({ timeTo })} />
    </>
  )
}

export function Required() {
  return <span className="text-rose-700" aria-hidden="true">*</span>
}

export function Field({ label, isRequired = false, isWide = false, children }: { label: string; isRequired?: boolean; isWide?: boolean; children: ReactNode }) {
  return (
    <label className={`${ui.label} ${isWide ? 'sm:col-span-2' : ''}`}>
      {label} {isRequired ? <Required /> : null}
      {children}
    </label>
  )
}

// Two lists, each with a name of its own for screen readers.
export function TimeField({ label, isRequired = true, value, onChange }: { label: string; isRequired?: boolean; value: string; onChange: (value: string) => void }) {
  return (
    <div>
      <span className={ui.label} aria-hidden="true">{label} {isRequired ? <Required /> : null}</span>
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
