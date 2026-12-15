import type { CalendarRide, PassengerForm, PassengerTimeField } from '../../../types/DashboardRide'
import { toDateKey } from './dateUtils.ts'
import { dateOfTimestamp, isOnFollowingDay, isTimeValue, timeOfTimestamp } from './rideTimes.ts'

// Labels for the kinds of time of a ride, the same in the form, the day view and the driver's view.

export type TimeLabel = {
  label: string
  value: string
}

export const RIDE_TIME_LABELS = {
  departure: 'Abfahrt',
  end: 'Ende',
  pickup: 'Abholung',
  appointment: 'Termin/Ankunft',
  dropOff: 'Ausstieg',
  returnPickup: 'Abholung Rückfahrt',
  returnArrival: 'Ankunft Rückfahrt',
} as const

/** "09:10 Uhr", or "00:20 Uhr (Folgetag)" for a time after midnight of a ride that left the evening before. */
export function formatRideClockTime(time: string | null | undefined, departureTime: string, explicitDay?: boolean | null) {
  if (!isTimeValue(time)) return ''
  return isOnFollowingDay(departureTime, time, explicitDay) ? `${time} Uhr (Folgetag)` : `${time} Uhr`
}

function labelsOf(passenger: PassengerForm, entries: Array<[string, PassengerTimeField]>, departureTime: string): TimeLabel[] {
  return entries
    .map(([label, field]) => ({
      label,
      value: formatRideClockTime(passenger[field], departureTime, passenger.followingDay?.[field]),
    }))
    .filter(entry => entry.value)
}

/** Abholung, Termin/Ankunft and Ausstieg of the way there, as far as they are known. */
export function getPassengerTimeLabels(passenger: PassengerForm, departureTime: string) {
  return labelsOf(passenger, [
    [RIDE_TIME_LABELS.pickup, 'time'],
    [RIDE_TIME_LABELS.appointment, 'appointmentTime'],
    [RIDE_TIME_LABELS.dropOff, 'endTime'],
  ], departureTime)
}

export type ReturnTripSummary = {
  from: string
  to: string
  times: TimeLabel[]
}

/** The way back of a passenger, or null if there is none. */
export function getReturnTripSummary(passenger: PassengerForm, departureTime: string): ReturnTripSummary | null {
  if (!passenger.hasReturnTrip) return null

  return {
    from: passenger.returnPickupAddress?.trim() ?? '',
    to: passenger.returnDestinationAddress?.trim() ?? '',
    times: labelsOf(passenger, [
      [RIDE_TIME_LABELS.returnPickup, 'returnTime'],
      [RIDE_TIME_LABELS.returnArrival, 'returnEndTime'],
    ], departureTime),
  }
}

export function hasReturnTrips(ride: Pick<CalendarRide, 'passengers'>) {
  return ride.passengers.some(passenger => passenger.hasReturnTrip)
}

/**
 * Abfahrt and end of a ride. Without an entered end it shows the end the server planned with the standard
 * duration, marked as planned.
 */
export function getRideTimeLabels(
  ride: Pick<CalendarRide, 'date' | 'time' | 'endTime' | 'endOnFollowingDay' | 'plannedEnd'>,
): TimeLabel[] {
  const departureTime = ride.time.trim()
  const labels: TimeLabel[] = []
  const departure = formatRideClockTime(departureTime, departureTime)
  if (departure) labels.push({ label: RIDE_TIME_LABELS.departure, value: departure })

  if (isTimeValue(ride.endTime)) {
    labels.push({ label: RIDE_TIME_LABELS.end, value: formatRideClockTime(ride.endTime, departureTime, ride.endOnFollowingDay) })
  } else if (ride.plannedEnd) {
    const plannedTime = timeOfTimestamp(ride.plannedEnd)
    const nextDay = dateOfTimestamp(ride.plannedEnd) > toDateKey(ride.date) ? ' (Folgetag)' : ''
    labels.push({ label: RIDE_TIME_LABELS.end, value: `ca. ${plannedTime} Uhr${nextDay}, geplant` })
  }

  return labels
}

export function formatTimeLabels(labels: TimeLabel[]) {
  return labels.map(entry => `${entry.label} ${entry.value}`).join(' · ')
}

/** "Praxis → Wohnung, Abholung Rückfahrt 14:00 Uhr", or an empty text without a way back. */
export function formatReturnTrip(passenger: PassengerForm, departureTime: string) {
  const returnTrip = getReturnTripSummary(passenger, departureTime)
  if (!returnTrip) return ''

  const route = `${returnTrip.from || '-'} → ${returnTrip.to || '-'}`
  return returnTrip.times.length > 0 ? `${route}, ${formatTimeLabels(returnTrip.times)}` : route
}
