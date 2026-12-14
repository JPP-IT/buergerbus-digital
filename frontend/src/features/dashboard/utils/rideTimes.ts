// Times of a ride are wall-clock times in Europe/Berlin, written as "YYYY-MM-DDTHH:mm:00" without an
// offset, as the server stores them. These helpers do not depend on the time zone of the browser.

export type RideTimestamp = string

/** The known times of one leg of a passenger, the way there or back, as ride timestamps. */
export type RideLegTimes = {
  pickup: RideTimestamp | null
  appointment: RideTimestamp | null
  dropOff: RideTimestamp | null
}

const TIME_PATTERN = /^([01]\d|2[0-3]):[0-5]\d$/
const DATE_PATTERN = /^\d{4}-\d{2}-\d{2}$/
const MINUTE = 60_000
const HOUR = 60 * MINUTE

const berlinClock = new Intl.DateTimeFormat('en-GB', {
  timeZone: 'Europe/Berlin',
  year: 'numeric',
  month: '2-digit',
  day: '2-digit',
  hour: '2-digit',
  minute: '2-digit',
  hourCycle: 'h23',
})

export function isTimeValue(value: string | null | undefined): value is string {
  return Boolean(value && TIME_PATTERN.test(value))
}

export function isDateValue(value: string | null | undefined): value is string {
  return Boolean(value && DATE_PATTERN.test(value))
}

export function addDaysToDate(date: string, days: number) {
  const [year, month, day] = date.split('-').map(Number)
  return new Date(Date.UTC(year, month - 1, day + days)).toISOString().slice(0, 10)
}

/**
 * A ride may run past midnight. A clock time before the departure therefore belongs to the following day,
 * as 00:20 for a ride that leaves at 23:40.
 */
export function isOnFollowingDay(departureTime: string, time: string | null | undefined) {
  return isTimeValue(departureTime) && isTimeValue(time) && time < departureTime
}

export function toRideTimestamp(rideDate: string, departureTime: string, time: string | null | undefined): RideTimestamp | null {
  if (!isDateValue(rideDate) || !isTimeValue(time)) return null
  const date = isOnFollowingDay(departureTime, time) ? addDaysToDate(rideDate, 1) : rideDate
  return `${date}T${time}:00`
}

export function timeOfTimestamp(timestamp: string | null | undefined) {
  return timestamp?.match(/T(\d{2}:\d{2})/)?.[1] ?? ''
}

export function dateOfTimestamp(timestamp: string | null | undefined) {
  return timestamp?.match(/^(\d{4}-\d{2}-\d{2})/)?.[1] ?? ''
}

function wallClockAt(instant: number) {
  const parts = Object.fromEntries(berlinClock.formatToParts(new Date(instant)).map(part => [part.type, part.value]))
  return `${parts.year}-${parts.month}-${parts.day}T${parts.hour}:${parts.minute}`
}

// The instants at which the clocks in Berlin show this time: none in the hour skipped in spring, two in the
// hour repeated in autumn.
function instantsOf(wallClock: string) {
  const [date, time] = wallClock.split('T')
  const [year, month, day] = date.split('-').map(Number)
  const [hours, minutes] = time.split(':').map(Number)
  const asUtc = Date.UTC(year, month - 1, day, hours, minutes)
  return [asUtc - 2 * HOUR, asUtc - HOUR].filter(instant => wallClockAt(instant) === wallClock)
}

/** 02:00 to 02:59 on the last Sunday in March do not exist, the clocks jump from 02:00 to 03:00. */
export function isSkippedByClockChange(date: string, time: string) {
  return isDateValue(date) && isTimeValue(time) && instantsOf(`${date}T${time}`).length === 0
}

/**
 * Adds a real duration to a ride timestamp, as the server does: on 28 March 2027 01:30 plus 60 minutes is
 * 03:30. A time in the repeated autumn hour counts as winter time, a skipped time as the time after the jump.
 */
export function addMinutesInBerlin(timestamp: RideTimestamp, minutes: number): RideTimestamp {
  const wallClock = timestamp.slice(0, 16)
  const [date, time] = wallClock.split('T')
  const [year, month, day] = date.split('-').map(Number)
  const [hours, mins] = time.split(':').map(Number)
  const instant = instantsOf(wallClock).at(-1) ?? Date.UTC(year, month - 1, day, hours, mins) - HOUR
  return `${wallClockAt(instant + minutes * MINUTE)}:00`
}

/** The moment a passenger is out at the latest, as far as it is known. */
export function getLegEnd(leg: RideLegTimes, defaultDurationMinutes: number) {
  return leg.dropOff ?? leg.appointment ?? (leg.pickup ? addMinutesInBerlin(leg.pickup, defaultDurationMinutes) : null)
}

/**
 * The planned end of a ride, as the server computes it. A stated end counts as it is. Without one the ride
 * lasts at least the usual duration from its departure and until the last passenger is out; a passenger
 * without drop-off or appointment is assumed to ride the usual duration from the pickup.
 */
export function getPlannedRideEnd(
  departure: RideTimestamp,
  end: RideTimestamp | null,
  legs: RideLegTimes[],
  defaultDurationMinutes: number,
): RideTimestamp {
  if (end) return end

  return legs.reduce((planned, leg) => {
    const legEnd = getLegEnd(leg, defaultDurationMinutes)
    return legEnd && legEnd > planned ? legEnd : planned
  }, addMinutesInBerlin(departure, defaultDurationMinutes))
}

/**
 * The times one passenger takes a seat. A seat is taken from the pickup until the drop-off or the
 * appointment, without them until the way back begins or the ride ends.
 */
export function getSeatIntervals(legs: RideLegTimes[], rideStart: RideTimestamp, rideEnd: RideTimestamp) {
  const known = legs
    .map(leg => ({ start: leg.pickup ?? rideStart, end: leg.dropOff ?? leg.appointment }))
    .sort((left, right) => left.start.localeCompare(right.start))

  return known.map((leg, index) => ({ start: leg.start, end: leg.end ?? known[index + 1]?.start ?? rideEnd }))
}
