// The one place that turns moments from the server into times on the clock in Berlin and back. The server sends every
// moment in UTC with a Z. Times of rides and other planned times are already on that clock, see rideTimes.ts.
// Nothing here depends on the time zone of the device.

const HOUR = 60 * 60_000

const berlinClock = new Intl.DateTimeFormat('en-GB', {
  timeZone: 'Europe/Berlin',
  year: 'numeric',
  month: '2-digit',
  day: '2-digit',
  hour: '2-digit',
  minute: '2-digit',
  hourCycle: 'h23',
})

/** What the clocks in Berlin show at this instant, as "YYYY-MM-DDTHH:mm". */
export function wallClockAt(instant: number) {
  const parts = Object.fromEntries(berlinClock.formatToParts(new Date(instant)).map(part => [part.type, part.value]))
  return `${parts.year.padStart(4, '0')}-${parts.month}-${parts.day}T${parts.hour}:${parts.minute}`
}

function clockAsUtc(wallClock: string) {
  const [date, time] = wallClock.split('T')
  const [year, month, day] = date.split('-').map(Number)
  const [hours, minutes] = time.split(':').map(Number)
  return Date.UTC(year, month - 1, day, hours, minutes)
}

/**
 * The instants at which the clocks in Berlin show this time: none in the hour skipped in spring, two in the hour
 * repeated in autumn.
 */
export function instantsOf(wallClock: string) {
  const asUtc = clockAsUtc(wallClock)
  return [asUtc - 2 * HOUR, asUtc - HOUR].filter(instant => wallClockAt(instant) === wallClock)
}

/** The instant of a time on the clock. A repeated time counts as winter time, a skipped one as the time after the jump. */
export function instantOf(wallClock: string) {
  return instantsOf(wallClock).at(-1) ?? clockAsUtc(wallClock) - HOUR
}

/** A moment for people, by default "1.7.2027, 10:00:00". */
export function formatMoment(moment: string | Date, options: Intl.DateTimeFormatOptions = {}) {
  return new Date(moment).toLocaleString('de-DE', { ...options, timeZone: 'Europe/Berlin' })
}

/** Only the day of a moment, "01.07.2027". */
export function formatMomentDay(utc: string) {
  return formatMoment(utc, { day: '2-digit', month: '2-digit', year: 'numeric' })
}

/** The first moment of a day "YYYY-MM-DD" in Berlin, for the server. */
export function startOfDay(date: string) {
  return new Date(instantOf(`${date}T00:00`)).toISOString()
}

/** The last moment of a day "YYYY-MM-DD" in Berlin, which can have 23 or 25 hours. */
export function endOfDay(date: string) {
  const nextDay = new Date(clockAsUtc(`${date}T00:00`) + 24 * HOUR).toISOString().slice(0, 10)
  return new Date(instantOf(`${nextDay}T00:00`) - 1).toISOString()
}

/** A moment from the server for an input of the type datetime-local. */
export function toClockInput(utc: string) {
  const instant = Date.parse(utc)
  return Number.isNaN(instant) ? '' : wallClockAt(instant)
}

/**
 * What was entered in an input of the type datetime-local, as a moment for the server. Empty while it is incomplete. As long
 * as the input shows the saved moment, that one stays exactly as it is, also in the hour repeated in autumn.
 */
export function fromClockInput(wallClock: string, saved?: string | null) {
  if (saved && toClockInput(saved) === wallClock) return saved
  return /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}/.test(wallClock) ? new Date(instantOf(wallClock.slice(0, 16))).toISOString() : ''
}
