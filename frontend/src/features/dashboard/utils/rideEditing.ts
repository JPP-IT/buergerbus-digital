import type { CalendarRide, PassengerForm } from '../../../types/DashboardRide'
import type { RideFormState } from '../types/rideFormTypes'
import { getPassengerTimestamps } from './rideFormUtils.ts'

const msPerDay = 86_400_000

// The form has one field for the whole name. If only one part was corrected, the other one stays as it is stored.
export function splitName({ name: typedName, stored }: PassengerForm) {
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

/** Moves a date by as many days as another one has been moved, for example the end of a rental with its start. */
export function moveDay(value: string, from: string, to: string) {
  // Either field can be empty, or have too many digits while somebody types.
  if (!isDay(value) || !isDay(to)) return value

  const distance = isDay(from) ? Date.parse(value.slice(0, 10)) - Date.parse(from) : 0
  const days = Math.round((Date.parse(to) + distance) / msPerDay)
  return new Date(days * msPerDay).toISOString().slice(0, 10) + value.slice(10)
}

/** The destination of a ride that is not a theme ride has no field. */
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

/** Puts a passenger in the place with this index. The others keep their order. Out of the list nothing moves. */
export function movePassenger(passengers: PassengerForm[], passengerId: number, toIndex: number) {
  const from = passengers.findIndex(({ id }) => id === passengerId)
  if (from === -1 || from === toIndex || toIndex < 0 || toIndex >= passengers.length) return passengers

  const others = passengers.filter(({ id }) => id !== passengerId)
  return [...others.slice(0, toIndex), passengers[from], ...others.slice(toIndex)]
}

/**
 * After another pickup time or somebody new, moves made before in this form no longer count (F07). For the order that is
 * saved with the ride the server decides the same.
 */
export function sortByPickupAgain(form: RideFormState): RideFormState {
  if (form.passengerOrder !== 'changed') return form

  return { ...form, passengerOrder: form.loadedRide?.stored?.hasFixedPassengerOrder ? 'fixed' : 'pickup' }
}

/**
 * Passengers keep their id, so the server leaves everything else about them as it is. The place counts from 1 and is
 * only sent for all passengers of a ride at once, after somebody was moved.
 */
export function toPassengerWriteDto(passenger: PassengerForm, rideDate: string, departureTime: string, place: number | null = null) {
  const times = getPassengerTimestamps(passenger, rideDate, departureTime)
  return {
    id: passenger.stored?.id ?? null,
    fahrgastId: passenger.sourceGuestId ?? null,
    ...splitName(passenger),
    adresse: passenger.saveAsGuest ? (passenger.pickupAddress.trim() || null) : null,
    telefonnummer: passenger.phone.trim() || null,
    festnetznummer: passenger.festnetznummer?.trim() || null,
    handynummer: passenger.handynummer?.trim() || null,
    hinweise: passenger.hinweise?.trim() || null,
    alsStammgastSpeichern: Boolean(passenger.saveAsGuest),
    hatBegleitperson: Boolean(passenger.hatBegleitperson),
    hilfsmittel: passenger.hilfsmittel?.trim() || null,
    abholadresse: passenger.pickupAddress,
    zieladresse: passenger.destinationAddress,
    startzeit: times.pickup,
    terminzeit: times.appointment,
    endzeit: times.dropOff,
    // Without it the server removes a stored way back.
    rueckfahrt: passenger.hasReturnTrip
      ? {
          abholadresse: (passenger.returnPickupAddress ?? '').trim(),
          zieladresse: (passenger.returnDestinationAddress ?? '').trim(),
          startzeit: times.returnPickup,
          endzeit: times.returnArrival,
        }
      : null,
    // Empty means unchanged, or by pickup again if a pickup time has changed or somebody is new.
    reihenfolge: place,
    status: null,
  }
}
