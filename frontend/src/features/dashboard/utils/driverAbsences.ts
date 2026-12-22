import type { Absence } from '../../../types/Absence'
import type { CalendarRide } from '../../../types/DashboardRide'
import type { RideFormState } from '../types/rideFormTypes'
import { toDateInputValue } from './dateUtils.ts'
import { getDepartureTime, getPlannedEndOfForm } from './rideFormUtils.ts'
import { addDaysToDate, isDateValue } from './rideTimes.ts'

// When a ride needs its driver, in local time like an absence. The end does not belong to it.
type Period = { from: string; to: string }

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

function findAbsences(absences: Absence[], driverId: number | null, { from, to }: Period) {
  return absences.filter((absence) => absence.fahrerId === driverId && absence.von < to && absence.bis > from)
}
