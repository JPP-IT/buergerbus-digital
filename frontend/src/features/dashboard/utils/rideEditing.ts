import type { CalendarRide, PassengerForm, RideType } from '../../../types/DashboardRide'
import { toDateInputValue } from './dateUtils.ts'

const msPerDay = 86_400_000

// The form has one field for the whole name.
function splitName(passenger: PassengerForm) {
  const name = passenger.name.trim()
  if (passenger.stored?.name === name) {
    return { vorname: passenger.stored.vorname, nachname: passenger.stored.nachname }
  }

  const [vorname, ...rest] = name.split(/\s+/)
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

function getTimes(passenger: PassengerForm, date: string, loadedRide: CalendarRide | null) {
  const { stored } = passenger
  if (!stored || !loadedRide || stored.time !== passenger.time) {
    return { startzeit: passenger.time ? `${date}T${passenger.time}:00` : null, endzeit: null }
  }

  // Not built from the field, because that has no day: the pickup can be after midnight.
  const move = (value: string | null) => value && moveDay(value, toDateInputValue(loadedRide.date), date)
  return { startzeit: move(stored.startzeit), endzeit: move(stored.endzeit) }
}

/** The form has no field for the start. It follows the first pickup, but only if that has changed. */
export function getRideStart(passengers: PassengerForm[], date: string, loadedRide: CalendarRide | null) {
  const getFirstPickup = (list: PassengerForm[]) => list
    .map((passenger) => getTimes(passenger, date, loadedRide).startzeit)
    .filter((time) => time !== null)
    .sort()[0]

  const pickup = getFirstPickup(passengers)
  if (!loadedRide?.stored) return pickup ?? `${date}T00:00:00`

  const start = moveDay(loadedRide.stored.start, toDateInputValue(loadedRide.date), date)
  const remaining = new Set(passengers.map((passenger) => passenger.stored?.id))
  const previousPickup = getFirstPickup(loadedRide.passengers.filter((passenger) => remaining.has(passenger.id)))
  return !pickup || (pickup === previousPickup && pickup >= start) ? start : pickup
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

/** Empty rows are not saved in a draft. In a theme ride the destination belongs to the ride and is in every row. */
export function hasPassengerContent(passenger: PassengerForm, type: RideType) {
  const { name, phone, pickupAddress, time } = passenger
  const destination = type === 'theme' ? '' : passenger.destinationAddress
  return Boolean(passenger.sourceGuestId) || [name, phone, pickupAddress, time, destination].some((text) => text.trim())
}

/** Somebody whose name is changed is no longer the regular passenger, until the name is the old one again. */
export function renamePassenger(passenger: PassengerForm, name: string): PassengerForm {
  const isStoredName = passenger.stored?.name === name.trim()
  return { ...passenger, name, sourceGuestId: isStoredName ? passenger.stored!.fahrgastId : null }
}

/** Passengers keep their id, so the server leaves everything else about them as it is. */
export function toPassengerWriteDto(passenger: PassengerForm, date: string, loadedRide: CalendarRide | null) {
  return {
    id: passenger.stored?.id ?? null,
    fahrgastId: passenger.sourceGuestId ?? null,
    ...splitName(passenger),
    adresse: passenger.saveAsGuest ? (passenger.pickupAddress.trim() || null) : null,
    telefonnummer: passenger.phone.trim() || null,
    alsStammgastSpeichern: Boolean(passenger.saveAsGuest),
    abholadresse: passenger.pickupAddress,
    zieladresse: passenger.destinationAddress,
    ...getTimes(passenger, date, loadedRide),
    // Empty means unchanged, and for a new passenger the last place.
    reihenfolge: null,
    status: null,
  }
}
