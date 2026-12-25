import type { ReactNode } from 'react'
import { ui } from '../../../design/ui'
import { FiveMinuteTimeField } from '../../dashboard/components/FiveMinuteTimeField'
import { weekdays, type Weekday } from '../../dutyTimes/utils'
import type { DriverFilter, DriverOrder } from '../utils'

type DriverFiltersProps = {
  filter: DriverFilter
  order: DriverOrder
  today: string
  // Without the absences nobody knows who is available.
  hasAbsences: boolean
  onFilterChange: (changes: Partial<DriverFilter>) => void
  onOrderChange: (order: DriverOrder) => void
}

const statuses: Record<DriverFilter['status'], string> = { all: 'Alle', active: 'Aktiv', inactive: 'Inaktiv' }
const availabilities: Record<DriverFilter['availability'], string> = { all: 'Alle', available: 'Verfügbar', absent: 'Abwesend' }
const dutyDays = {
  all: 'Alle',
  ...Object.fromEntries(weekdays.map((day) => [day, day])) as Record<Weekday, string>,
  none: 'Keine eingetragen',
}
const starts: Record<DriverFilter['since'], string> = { all: 'Alle', short: 'Unter 1 Jahr', medium: '1 bis 5 Jahre', long: '5 Jahre und mehr' }
const orders: Record<DriverOrder, string> = {
  name: 'Nachname A-Z',
  nameReverse: 'Nachname Z-A',
  duty: 'Früheste Dienstzeit zuerst',
  absence: 'Nächste Abwesenheit zuerst',
  longest: 'Am längsten Fahrer zuerst',
  shortest: 'Neueste Fahrer zuerst',
}

export function DriverFilters({ filter, order, today, hasAbsences, onFilterChange, onOrderChange }: DriverFiltersProps) {
  return (
    <div className="mt-3 grid gap-3 sm:grid-cols-2 lg:grid-cols-[repeat(auto-fit,minmax(10rem,1fr))]">
      <Choice label="Status" value={filter.status} options={statuses} onChange={(status) => onFilterChange({ status })} />
      <Choice label="Verfügbarkeit" value={filter.availability} options={availabilities} disabled={!hasAbsences} onChange={(availability) => onFilterChange({ availability })} />
      {filter.availability !== 'all' ? (
        <Labelled label="Verfügbarkeit am">
          <input type="date" value={filter.day || today} min={today} onChange={(event) => onFilterChange({ day: event.target.value })} className={`${ui.field} font-normal`} />
        </Labelled>
      ) : null}
      <Choice label="Dienstzeit" value={filter.dutyDay} options={dutyDays} onChange={(dutyDay) => onFilterChange({ dutyDay })} />
      {filter.dutyDay !== 'all' && filter.dutyDay !== 'none' ? (
        <div className="min-w-0">
          {/* Two lists, each with a name of its own for screen readers. */}
          <span aria-hidden="true" className={labelStyle}>Dienstzeit um</span>
          <FiveMinuteTimeField
            label="Dienstzeit um"
            value={filter.dutyClock}
            onChange={(dutyClock) => onFilterChange({ dutyClock })}
            wrapperClassName="grid grid-cols-[minmax(0,1fr)_auto_minmax(0,1fr)] items-center gap-1"
            fieldClassName={ui.field}
          />
        </div>
      ) : null}
      <Choice label="Fahrer seit" value={filter.since} options={starts} onChange={(since) => onFilterChange({ since })} />
      <Choice label="Sortieren nach" value={order} options={orders} onChange={onOrderChange} />
    </div>
  )
}

const labelStyle = 'block min-w-0 text-sm font-semibold text-slate-700'

function Labelled({ label, children }: { label: string; children: ReactNode }) {
  return <label className={labelStyle}>{label}{children}</label>
}

function Choice<Value extends string>({ label, value, options, disabled, onChange }: {
  label: string
  value: Value
  options: Record<Value, string>
  disabled?: boolean
  onChange: (value: Value) => void
}) {
  return (
    <Labelled label={label}>
      <select value={value} disabled={disabled} onChange={(event) => onChange(event.target.value as Value)} className={`${ui.field} font-normal`}>
        {(Object.keys(options) as Value[]).map((option) => <option key={option} value={option}>{options[option]}</option>)}
      </select>
    </Labelled>
  )
}
