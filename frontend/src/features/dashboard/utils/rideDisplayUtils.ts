import type { CalendarRide, PassengerForm, RideStatus, RideType } from '../../../types/DashboardRide'
import { rideStatusMetadata } from '../../../config/rideStatusConfig.ts'
import {
  getRentalStartTime,
  getRentalEndTime,
  formatMinutesAsTime,
  parseTimeToMinutes,
} from './timeUtils.ts'
import {
  addDays,
  isSameDay,
} from './dateUtils.ts'
import { timeOfTimestamp } from './rideTimes.ts'

// Formatters
const statusMetadata = rideStatusMetadata

const rentalRangeDateFormatter = new Intl.DateTimeFormat('de-DE', {
  day: '2-digit',
  month: '2-digit',
  year: 'numeric',
})

// Helper functions
export function normalizePassengerText(value?: string | null) {
  return value ?? ''
}

export function getEarliestPassengerTime(passengers: PassengerForm[]) {
  return passengers
    .map((passenger) => normalizePassengerText(passenger.time).trim())
    .filter((time): time is string => time.length > 0)
    .sort((left, right) => {
      const [leftHours, leftMinutes] = left.split(':').map(Number)
      const [rightHours, rightMinutes] = right.split(':').map(Number)
      return leftHours * 60 + leftMinutes - (rightHours * 60 + rightMinutes)
    })[0] ?? ''
}

type TimeRangeRide = Pick<CalendarRide, 'type' | 'time' | 'passengers'>
  & Partial<Pick<CalendarRide, 'endTime' | 'plannedEnd' | 'date' | 'dateBis'>>

function getValidTimes(values: Array<string | null | undefined>) {
  return values
    .map((value) => normalizePassengerText(value).trim())
    .filter((value) => parseTimeToMinutes(value) !== null)
}

// A rental over several days covers on each day only its part: from its start until midnight, whole days
// in between, and from midnight until its end, as in the day view (F15).
function isPartOfLongerRental(ride: TimeRangeRide, day?: Date): day is Date {
  return ride.type === 'rental' && !!day && !!ride.date && !!ride.dateBis && !isSameDay(ride.date, ride.dateBis)
}

// The last day a ride takes up. A rental until midnight ends with the day before, not on the day that starts then.
export function getLastDay(ride: TimeRangeRide & Pick<CalendarRide, 'date'>) {
  if (ride.type !== 'rental' || !ride.dateBis) return ride.date
  return isPartOfLongerRental(ride, ride.dateBis) && getTripTimeRange(ride).end === '00:00' ? addDays(ride.dateBis, -1) : ride.dateBis
}

/**
 * Determines the display range once for month, week, day, and detail views.
 * The departure defines the start; the entered end, otherwise the end the
 * server planned, defines the end. Passenger times are only a fallback.
 * With a day, a rental over several days gets the part of that day.
 */
export function getTripTimeRange(ride: TimeRangeRide, day?: Date) {
  if (ride.type === 'rental') {
    const start = getValidTimes([getRentalStartTime(ride.time)])[0] ?? ''
    const end = getValidTimes([getRentalEndTime(ride.time) || normalizePassengerText(ride.endTime).trim()])[0] ?? ''
    if (isPartOfLongerRental(ride, day)) {
      return {
        start: isSameDay(day, ride.date!) ? start : '00:00',
        end: isSameDay(day, ride.dateBis!) ? end : '24:00',
      }
    }
    return { start, end }
  }

  const pickupTimes = getValidTimes(ride.passengers.map((passenger) => passenger.time))
  // The planned ride range is authoritative. Participant times remain a
  // backwards-compatible fallback for legacy records without a ride start.
  const start = getValidTimes([ride.time])[0]
    ?? pickupTimes.sort((left, right) => parseTimeToMinutes(left)! - parseTimeToMinutes(right)!)[0]
    ?? ''
  const arrivalTimes = getValidTimes(ride.passengers.map((passenger) => passenger.endTime))
  const end = getValidTimes([ride.endTime, timeOfTimestamp(ride.plannedEnd)])[0]
    ?? arrivalTimes.sort((left, right) => parseTimeToMinutes(right)! - parseTimeToMinutes(left)!)[0]
    ?? pickupTimes.sort((left, right) => parseTimeToMinutes(right)! - parseTimeToMinutes(left)!)[0]
    ?? ''

  return { start, end }
}

export function formatTripTimeRange(ride: TimeRangeRide, day?: Date) {
  const { start, end } = getTripTimeRange(ride, day)
  if (!start) return 'Keine Zeit angegeben'
  if (!end || start === end) return `${start} Uhr`
  return `${start} – ${end} Uhr`
}

// Display time functions
export function getRideDisplayTime(ride: Pick<CalendarRide, 'type' | 'time' | 'passengers'>) {
  if (ride.type === 'rental') {
    return normalizePassengerText(ride.time).trim()
  }

  return normalizePassengerText(ride.time).trim() || getEarliestPassengerTime(ride.passengers)
}

export function getRideCalendarDisplayTime(ride: TimeRangeRide, day?: Date) {
  if (ride.type === 'rental') {
    return isPartOfLongerRental(ride, day) ? getTripTimeRange(ride, day).start : getRentalStartTime(ride.time)
  }

  return getRideDisplayTime(ride)
}

// A rental that began on an earlier day fills the day from midnight. It is not a ride the day opens with.
export function continuesFromDayBefore(ride: TimeRangeRide, day: Date) {
  return isPartOfLongerRental(ride, day) && !isSameDay(day, ride.date!)
}

// The rides of one day by their start on that day, so that a rental going on from the day before comes first.
export function compareRidesOnDay(
  left: TimeRangeRide & Pick<CalendarRide, 'id'>,
  right: TimeRangeRide & Pick<CalendarRide, 'id'>,
  day: Date,
) {
  const startOf = (ride: TimeRangeRide) =>
    parseTimeToMinutes(getRideCalendarDisplayTime(ride, day)) ?? Number.MAX_SAFE_INTEGER
  return startOf(left) - startOf(right) || left.id - right.id
}

export function getDayTimelineRideDisplayTime(
  ride: Pick<CalendarRide, 'type' | 'time' | 'endTime' | 'passengers' | 'date' | 'dateBis'> & Partial<Pick<CalendarRide, 'plannedEnd'>>,
  startMinutes: number,
  endMinutes: number,
) {
  if (ride.type === 'rental') {
    const rentalEndTime = getRentalEndTime(ride.time)

    if (ride.dateBis && !isSameDay(ride.date, ride.dateBis) && rentalEndTime) {
      return `${rentalRangeDateFormatter.format(ride.date)} ${getRentalStartTime(ride.time)} - ${rentalRangeDateFormatter.format(ride.dateBis)} ${rentalEndTime}`
    }

    return `${formatMinutesAsTime(startMinutes)} – ${formatMinutesAsTime(endMinutes)} Uhr`
  }

  return formatTripTimeRange(ride)
}

// Colour and label
export function getRideColor(ride: Pick<CalendarRide, 'status' | 'vehicleColor'>) {
  return ride.vehicleColor ?? statusMetadata[ride.status].color
}

function getRideLabel(ride: Pick<CalendarRide, 'status' | 'vehicleColor'>) {
  return ride.vehicleColor ? 'Belegt' : statusMetadata[ride.status].label
}

// Title functions
export function getDayTimelineRideTitle(
  ride: CalendarRide,
  startMinutes: number,
  endMinutes: number,
) {
  const displayTime = getDayTimelineRideDisplayTime(ride, startMinutes, endMinutes)

  if (ride.type === 'rental') {
    return `${ride.title} • Vermietet ${displayTime} (${getRideLabel(ride)})`
  }

  return `${ride.title} • ${displayTime} (${getRideLabel(ride)})`
}

export function getRideTimeSummary(ride: TimeRangeRide) {
  return formatTripTimeRange(ride)
}

export function getRideCalendarTitle(ride: CalendarRide) {
  return `${ride.title} • ${formatTripTimeRange(ride)} (${getRideLabel(ride)})`
}

// There is one, but which one is not known here.
export const REGISTERED = 'eingetragen'
export const NO_DRIVER = 'noch keiner'

/**
 * Who drives, or only whether there is somebody: drivers do not get the name for the rides of others. Empty for a
 * rental, which needs no driver, for a completed ride without one, which needs none any more, and in the calendar of
 * the guests, who do not learn whether there is one.
 */
export function getRideDriver(ride: Pick<CalendarRide, 'type' | 'status' | 'driverName' | 'hasDriver' | 'hasInactiveDriver' | 'vehicleColor'>) {
  if (ride.vehicleColor) return ''
  if (ride.hasInactiveDriver) return 'nicht mehr aktiv'
  if (ride.driverName) return ride.driverName
  if (ride.hasDriver) return REGISTERED
  return ride.type === 'rental' || ride.status === 'completed' ? '' : NO_DRIVER
}

// Status and type functions
export function buildDriverDisplayName(
  username?: string,
  email?: string,
  firstName?: string,
  lastName?: string,
) {
  const nameParts = [firstName, lastName].filter(Boolean)
  if (nameParts.length > 0) {
    return nameParts.join(' ')
  }

  if (username) {
    return username
  }

  return email || ''
}

export function getRideStatusByType(rideType: RideType, fahrerId: number | null): RideStatus {
  if (rideType === 'rental') {
    return 'rental'
  }

  return fahrerId ? 'assigned' : 'open'
}

export function rideTypeButtonClassName(currentType: RideType, rideType: RideType) {
  if (currentType === rideType) {
    if (rideType === 'theme') {
      return 'bg-[#0053a0] text-white shadow-md'
    }

    if (rideType === 'rental') {
      return 'bg-[#0053a0] text-white shadow-md'
    }

    return 'bg-[#0053a0] text-white shadow-md'
  }

  return 'border border-slate-300 bg-white text-slate-500 hover:bg-slate-50'
}
