import type { CalendarRide, PassengerForm } from '../../../types/DashboardRide'
import { toDateInputValue } from './dateUtils.ts'

const msPerDay = 86_400_000

// The form has one field for the whole name. If only one part was corrected, the other one stays as it is stored.
function splitName({ name: typedName, stored }: PassengerForm) {
  const name = typedName.trim().replace(/\s+/g, ' ')
  if (stored?.name === typedName.trim()) return { vorname: stored.vorname, nachname: stored.nachname }
  if (stored?.vorname && name.startsWith(`${stored.vorname} `)) return { vorname: stored.vorname, nachname: name.slice(stored.vorname.length + 1) }
  if (stored?.nachname && name.endsWith(` ${stored.nachname}`)) {
    const vorname = name.slice(0, -stored.nachname.length - 1)
    // Not if it is only the end of another last name, for example "van den Berg".
    if (!/ \p{Ll}\S*$/u.test(vorname)) return { vorname, nachname: stored.nachname }
  }

  const [vorname, ...rest] = name.split(' ')
  return { vorname, nachname: rest.join(' ') || name }
}

const isDay = (value: string) => /^\d{4}-\d{2}-\d{2}/.test(value)

/** Moves a date, with or without a time, by as many days as the ride has been moved. */
export function moveDay(value: string, from: string, to: string) {
  // Either field can be empty, or have too many digits while somebody types.
  if (!isDay(value) || !isDay(to)) return value

  const distance = isDay(from) ? Date.parse(value.slice(0, 10)) - Date.parse(from) : 0
  const days = Math.round((Date.parse(to) + distance) / msPerDay)
  return new Date(days * msPerDay).toISOString().slice(0, 10) + value.slice(10)
}

const nextDay = (date: string) => moveDay('1970-01-02', '1970-01-01', date)

function getMiddle(...times: [string, string]) {
  const [first, second] = times.map((time) => Date.parse(`1970-01-01T${time}Z`))
  return new Date((first + second) / 2).toISOString().slice(11, 16)
}

/**
 * The form shows no day next to a pickup time. If the ride ends on the next day, a pickup up to this time is
 * on that day too. Empty if everybody is picked up on the first day.
 */
export function getNextDayLimit(passengers: PassengerForm[], date: string, end: string | null, loadedRide: CalendarRide | null) {
  if (end?.slice(0, 10) !== nextDay(date)) return ''

  const endTime = end.slice(11, 16)
  const start = loadedRide?.stored?.start.slice(11, 16) ?? '00:00'
  // Between the end and the start, a pickup belongs to the day on which it is closer to the ride.
  if (start > endTime) return getMiddle(endTime, start)
  // The start is not known in a new ride and in a draft without a pickup time. A ride that started after midnight
  // may now start before it. Any other ride takes longer than a day. There a pickup could be on either day, so it
  // stays on the first one.
  const isNightRide = endTime < (start === '00:00' ? '12:00' : '06:00')
  return isNightRide && passengers.some(({ time }) => time > endTime) ? endTime : ''
}

function getPickup({ stored, time }: PassengerForm, date: string, loadedRide: CalendarRide | null, nextDayLimit: string) {
  // Not built from the field, because that has no day: the pickup can be after midnight.
  if (stored && loadedRide && stored.time === time) return stored.startzeit && moveDay(stored.startzeit, toDateInputValue(loadedRide.date), date)

  return time ? `${time <= nextDayLimit ? nextDay(date) : date}T${time}:00` : null
}

/** When somebody gets in and out. After a pickup on the next day, getting out is on that day too. */
export function getPassengerTimes(passenger: PassengerForm, date: string, endDate: string, loadedRide: CalendarRide | null, nextDayLimit = '') {
  const { stored, endTime, endsOnRideEndDate = false } = passenger
  const startzeit = getPickup(passenger, date, loadedRide, nextDayLimit)
  if (stored && loadedRide && stored.endTime === endTime && stored.endsOnRideEndDate === endsOnRideEndDate) {
    const loadedDate = toDateInputValue(loadedRide.date)
    const loadedEndDate = toDateInputValue(loadedRide.dateBis ?? loadedRide.date)
    // With another end date, the last day of the ride is not the one that is stored.
    if (endDate === moveDay(loadedEndDate, loadedDate, date)) return { startzeit, endzeit: stored.endzeit && moveDay(stored.endzeit, loadedDate, date) }
  }

  const endsLater = endsOnRideEndDate || (startzeit !== null && `${date}T${endTime}:00` < startzeit)
  return { startzeit, endzeit: endTime ? `${endsLater ? endDate : date}T${endTime}:00` : null }
}

/** The form has no field for the start. It follows the first pickup, but only if that has changed. */
export function getRideStart(passengers: PassengerForm[], date: string, loadedRide: CalendarRide | null, nextDayLimit = '') {
  const getFirstPickup = (list: PassengerForm[]) => list
    .map((passenger) => getPickup(passenger, date, loadedRide, nextDayLimit))
    .filter((time) => time !== null)
    .sort()[0]

  const pickup = getFirstPickup(passengers)
  if (!loadedRide?.stored) return pickup ?? `${date}T00:00:00`

  const start = moveDay(loadedRide.stored.start, toDateInputValue(loadedRide.date), date)
  const remaining = new Set(passengers.map((passenger) => passenger.stored?.id))
  const previousPickup = getFirstPickup(loadedRide.passengers.filter((passenger) => remaining.has(passenger.id)))
  // A ride starts on its date, also if everybody is picked up after midnight.
  return !pickup?.startsWith(date) || (pickup === previousPickup && pickup >= start) ? start : pickup
}

/** The destination of a ride that is not a theme ride has no field either. */
export function getRideDestination(passengers: PassengerForm[], loadedRide: CalendarRide | null) {
  const normalize = (value: string) => value.trim().toLowerCase()
  const destination = loadedRide?.stored?.destination ?? ''
  const isSomebodyGoingThere = passengers.some((passenger) => normalize(passenger.destinationAddress) === normalize(destination))
  // Nobody may be going there any more, because deleting a regular passenger empties the addresses in the ride.
  const before = loadedRide?.passengers ?? []
  const isUnchanged = before.length > 0 && before.every(({ id, destinationAddress }) =>
    passengers.some((passenger) => passenger.stored?.id === id && passenger.destinationAddress === destinationAddress))
  return destination !== '' && (isSomebodyGoingThere || isUnchanged)
    ? destination
    : passengers.find((passenger) => passenger.destinationAddress.trim())?.destinationAddress ?? destination
}

/** Somebody whose name is changed is no longer the regular passenger, until the name is the old one again. */
export function renamePassenger(passenger: PassengerForm, name: string): PassengerForm {
  const isStoredName = passenger.stored?.name === name.trim()
  return { ...passenger, name, sourceGuestId: isStoredName ? passenger.stored!.fahrgastId : null }
}

/** Passengers keep their id, so the server leaves everything else about them as it is. */
export function toPassengerWriteDto(passenger: PassengerForm, date: string, endDate: string, loadedRide: CalendarRide | null, nextDayLimit = '') {
  return {
    id: passenger.stored?.id ?? null,
    fahrgastId: passenger.sourceGuestId ?? null,
    ...splitName(passenger),
    adresse: passenger.saveAsGuest ? (passenger.pickupAddress.trim() || null) : null,
    telefonnummer: passenger.phone.trim() || null,
    alsStammgastSpeichern: Boolean(passenger.saveAsGuest),
    hatBegleitperson: Boolean(passenger.hatBegleitperson),
    hilfsmittel: passenger.hilfsmittel?.trim() || null,
    abholadresse: passenger.pickupAddress,
    zieladresse: passenger.destinationAddress,
    ...getPassengerTimes(passenger, date, endDate, loadedRide, nextDayLimit),
    // Empty means unchanged, and for a new passenger the last place.
    reihenfolge: null,
    status: null,
  }
}
