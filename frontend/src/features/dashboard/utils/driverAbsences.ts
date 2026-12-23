import type { Absence } from '../../../types/Absence'
import type { CalendarRide } from '../../../types/DashboardRide'
import type { FahrerListItem } from '../../../types/FahrerListItem'
import type { RideFormState } from '../types/rideFormTypes'
import { toDateInputValue, toDateKey } from './dateUtils.ts'
import { getDepartureTime, getPlannedEndOfForm } from './rideFormUtils.ts'
import { addDaysToDate, isDateValue } from './rideTimes.ts'

// When a ride needs its driver, in local time like an absence. The end does not belong to it.
type Period = { from: string; to: string }

/** An absence with the name of the driver, as the calendar shows it. */
export type NamedAbsence = Absence & { name: string }

// Without a departure nobody knows when the driver is needed, so the whole day counts.
const wholeDay = (date: string): Period => ({ from: `${date}T00:00:00`, to: `${addDaysToDate(date, 1)}T00:00:00` })

/** The absences of a driver (F04) in the time of the ride in the form, from its departure to its planned end. */
export function findAbsencesForForm(
  absences: Absence[],
  driverId: number | null,
  form: RideFormState,
  defaultDurationMinutes: number,
): Absence[] {
  if (!isDateValue(form.date)) return []
  const end = getPlannedEndOfForm(form, defaultDurationMinutes)
  return findAbsences(absences, driverId, end ? { from: `${form.date}T${getDepartureTime(form)}:00`, to: end } : wholeDay(form.date))
}

/** The absences of the driver a ride has already. A ride that is done needs nobody else. */
export function findAbsencesForRide(absences: Absence[], ride: CalendarRide): Absence[] {
  if (ride.type === 'rental' || ride.status === 'completed') return []
  const date = toDateInputValue(ride.date)
  const departure = getDepartureTime({ departureTime: ride.time, passengers: ride.passengers })
  return findAbsences(absences, ride.fahrerId, departure && ride.plannedEnd
    ? { from: `${date}T${departure}:00`, to: ride.plannedEnd }
    : wholeDay(date))
}

function findAbsences(absences: Absence[], driverId: number | null, period: Period) {
  return absences.filter((absence) => absence.fahrerId === driverId && isWithin(absence, period))
}

const isWithin = (absence: Absence, { from, to }: Period) => absence.von < to && absence.bis > from

/** For the calendar, in the order of the names. Who is not in the list, does not drive any more and is left out. */
export function nameAbsences(absences: Absence[], drivers: Pick<FahrerListItem, 'fahrerId' | 'name'>[]): NamedAbsence[] {
  const names = new Map(drivers.map(({ fahrerId, name }) => [fahrerId, name]))
  return absences
    .flatMap((absence) => {
      const name = names.get(absence.fahrerId)
      return name ? [{ ...absence, name }] : []
    })
    .sort((left, right) => left.name.localeCompare(right.name, 'de-DE') || left.von.localeCompare(right.von))
}

export function findAbsencesOnDay<Item extends Absence>(absences: Item[], day: Date): Item[] {
  const period = wholeDay(toDateKey(day))
  return absences.filter((absence) => isWithin(absence, period))
}

/** One driver can be absent twice on a day. */
export function countAbsentDrivers(absences: Absence[]) {
  return new Set(absences.map(({ fahrerId }) => fahrerId)).size
}

/** "Erika Beispiel, Max Muster (ab 14:00 Uhr)": the time only for a driver who is there for a part of the day. */
export function describeAbsentDrivers(absences: NamedAbsence[], day: Date) {
  return absences.map((absence) => {
    const hours = formatHoursOnDay(absence, day)
    return hours ? `${absence.name} (${hours})` : absence.name
  }).join(', ')
}

function formatHoursOnDay({ von, bis }: Absence, day: Date) {
  const { from, to } = wholeDay(toDateKey(day))
  const start = von > from ? von.slice(11, 16) : ''
  const end = bis < to ? bis.slice(11, 16) : ''
  if (start && end) return `${start} bis ${end} Uhr`
  if (start) return `ab ${start} Uhr`
  return end ? `bis ${end} Uhr` : ''
}
