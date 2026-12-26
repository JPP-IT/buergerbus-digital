import type { CalendarRide, PassengerForm, PassengerTimeField, RideType } from '../../../types/DashboardRide'
import type { FollowingDayTarget, RentalFormState, RideFormState, RideFormType } from '../types/rideFormTypes'
import { toDateInputValue } from './dateUtils.ts'
import {
  addDaysToDate,
  getPlannedRideEnd,
  isDateValue,
  isOnFollowingDay,
  isTimeValue,
  toRideTimestamp,
  type RideLegTimes,
  type RideTimestamp,
} from './rideTimes.ts'
import { createEmptySeriesForm } from './rideSeries.ts'
import { getRentalEndTime, getRentalStartTime } from './timeUtils.ts'

export function createEmptyPassenger(id: number): PassengerForm {
  return {
    id,
    sourceGuestId: null,
    saveAsGuest: false,
    name: '',
    phone: '',
    festnetznummer: '',
    handynummer: '',
    hinweise: '',
    pickupAddress: '',
    destinationAddress: '',
    time: '',
    istAbgehakt: false,
    abgehaktAm: null,
  }
}

/** Empty rows are not saved in a draft. In a theme ride the destination belongs to the ride and is in every row. */
export function hasPassengerDraftContent(passenger: PassengerForm, type?: RideType) {
  return Boolean(
    passenger.sourceGuestId ||
    passenger.name.trim() ||
    passenger.phone.trim() ||
    passenger.festnetznummer?.trim() ||
    passenger.handynummer?.trim() ||
    passenger.hinweise?.trim() ||
    passenger.pickupAddress.trim() ||
    (type !== 'theme' && passenger.destinationAddress.trim()) ||
    passenger.time.trim() ||
    passenger.appointmentTime?.trim() ||
    passenger.endTime?.trim() ||
    passenger.hasReturnTrip ||
    passenger.hatBegleitperson ||
    passenger.hilfsmittel?.trim()
  )
}

// Which address of the way back is the one of the way there.
export const returnAddressOf = { pickupAddress: 'returnDestinationAddress', destinationAddress: 'returnPickupAddress' } as const
type WayThereAddress = keyof typeof returnAddressOf

export const hasOwnReturnAddress = (passenger: PassengerForm, field: WayThereAddress) =>
  Boolean(passenger.ownReturnAddresses?.[returnAddressOf[field]]) || (passenger[returnAddressOf[field]] ?? '').trim() !== passenger[field].trim()

/**
 * Changes an address of the way there. The way back goes along with it, but never an address of its own. That one is
 * remembered, because it can be the same as the other one for a moment while somebody types.
 */
export function changePassengerAddress(passenger: PassengerForm, field: WayThereAddress, address: string): PassengerForm {
  const changed = { ...passenger, [field]: address }
  if (!passenger.hasReturnTrip) return changed

  const returnAddress = returnAddressOf[field]
  return hasOwnReturnAddress(passenger, field)
    ? { ...changed, ownReturnAddresses: { ...passenger.ownReturnAddresses, [returnAddress]: true } }
    : { ...changed, [returnAddress]: address }
}

/** Turns the way back on or off. It starts where the way there ended and leads back to the pickup. */
export function setPassengerReturnTrip(passenger: PassengerForm, hasReturnTrip: boolean): PassengerForm {
  if (!hasReturnTrip) {
    return {
      ...passenger,
      hasReturnTrip: false,
      // Turned on again, it takes the way there as it is by then.
      returnPickupAddress: hasOwnReturnAddress(passenger, 'destinationAddress') ? passenger.returnPickupAddress : '',
      returnDestinationAddress: hasOwnReturnAddress(passenger, 'pickupAddress') ? passenger.returnDestinationAddress : '',
    }
  }

  return {
    ...passenger,
    hasReturnTrip: true,
    ownReturnAddresses: undefined,
    returnPickupAddress: passenger.returnPickupAddress?.trim() ? passenger.returnPickupAddress : passenger.destinationAddress,
    returnDestinationAddress: passenger.returnDestinationAddress?.trim() ? passenger.returnDestinationAddress : passenger.pickupAddress,
  }
}

export function getEarliestPickupTime(passengers: PassengerForm[]) {
  return passengers.map(passenger => passenger.time).filter(isTimeValue).sort()[0] ?? ''
}

export const MISSING_DEPARTURE_ERROR =
  'Bitte die Abfahrt oder bei einem Fahrgast die Abholzeit eintragen. Ohne Uhrzeit lässt sich die Fahrt nur als Entwurf speichern.'

/** The departure of the ride: as entered, otherwise the first pickup. */
export function getDepartureTime(ride: Pick<RideFormState, 'departureTime' | 'passengers'>) {
  return isTimeValue(ride.departureTime) ? ride.departureTime : getEarliestPickupTime(ride.passengers)
}

export type PassengerTimestamps = {
  pickup: RideTimestamp | null
  appointment: RideTimestamp | null
  dropOff: RideTimestamp | null
  returnPickup: RideTimestamp | null
  returnArrival: RideTimestamp | null
}

/** Whether a time of a passenger lies on the following day, by its explicit day or by the rule. */
export function isPassengerTimeOnFollowingDay(passenger: PassengerForm, field: PassengerTimeField, departureTime: string) {
  return isOnFollowingDay(departureTime, passenger[field], passenger.followingDay?.[field])
}

/** The times of a passenger as ride timestamps, each on its day (see isOnFollowingDay). */
export function getPassengerTimestamps(passenger: PassengerForm, rideDate: string, departureTime: string): PassengerTimestamps {
  const at = (field: PassengerTimeField) =>
    toRideTimestamp(rideDate, departureTime, passenger[field], passenger.followingDay?.[field])

  return {
    pickup: at('time'),
    appointment: at('appointmentTime'),
    dropOff: at('endTime'),
    returnPickup: passenger.hasReturnTrip ? at('returnTime') : null,
    returnArrival: passenger.hasReturnTrip ? at('returnEndTime') : null,
  }
}

/** Whether the entered end of the ride lies on the following day. */
export function isRideEndOnFollowingDay(ride: Pick<RideFormState, 'departureTime' | 'passengers' | 'endTime' | 'endOnFollowingDay'>) {
  return isOnFollowingDay(getDepartureTime(ride), ride.endTime, ride.endOnFollowingDay)
}

/**
 * Puts a time of the form on the following day or on the day of the ride. A choice that matches the rule of
 * isOnFollowingDay is not kept, so that the time follows the departure again when that changes.
 */
export function chooseFollowingDay(ride: RideFormState, target: FollowingDayTarget, onFollowingDay: boolean): RideFormState {
  const departureTime = getDepartureTime(ride)
  const explicitDay = (time: string | null | undefined) =>
    onFollowingDay === isOnFollowingDay(departureTime, time) ? undefined : onFollowingDay

  if (target === 'rideEnd') return { ...ride, endOnFollowingDay: explicitDay(ride.endTime) ?? null }

  return {
    ...ride,
    passengers: ride.passengers.map(passenger => {
      if (passenger.id !== target.passengerId) return passenger

      const followingDay = { ...passenger.followingDay }
      const day = explicitDay(passenger[target.field])
      if (day === undefined) delete followingDay[target.field]
      else followingDay[target.field] = day

      return { ...passenger, followingDay }
    }),
  }
}

/** The way there and the way back of a passenger, once a time of the way back is entered. */
export function getPassengerLegs(passenger: PassengerForm, rideDate: string, departureTime: string): RideLegTimes[] {
  const times = getPassengerTimestamps(passenger, rideDate, departureTime)
  const legs: RideLegTimes[] = [{ pickup: times.pickup, appointment: times.appointment, dropOff: times.dropOff }]

  if (times.returnPickup || times.returnArrival) {
    legs.push({ pickup: times.returnPickup, appointment: null, dropOff: times.returnArrival })
  }

  return legs
}

/** The end the ride is planned with while it is entered, by the same rule as the server. */
export function getPlannedEndOfForm(ride: RideFormState, defaultDurationMinutes: number): RideTimestamp | null {
  const departureTime = getDepartureTime(ride)
  if (!isDateValue(ride.date) || !departureTime) return null

  const legs = ride.passengers
    .filter(passenger => hasPassengerDraftContent(passenger))
    .flatMap(passenger => getPassengerLegs(passenger, ride.date, departureTime))

  return getPlannedRideEnd(
    `${ride.date}T${departureTime}:00`,
    toRideTimestamp(ride.date, departureTime, ride.endTime, ride.endOnFollowingDay),
    legs,
    defaultDurationMinutes,
  )
}

/** When the ride needs its vehicle while it is entered. Before the departure is known, that can be any time of the day. */
export function getPeriodOfForm(ride: RideFormState, defaultDurationMinutes: number): { from: RideTimestamp; to: RideTimestamp } | null {
  if (!isDateValue(ride.date)) return null

  const end = getPlannedEndOfForm(ride, defaultDurationMinutes)
  return end
    ? { from: `${ride.date}T${getDepartureTime(ride)}:00`, to: end }
    : { from: `${ride.date}T00:00:00`, to: `${addDaysToDate(ride.date, 1)}T00:00:00` }
}

export function applyThemeDestinationToPassengers(passengers: PassengerForm[], destination: string) {
  return passengers.map((passenger) => changePassengerAddress(passenger, 'destinationAddress', destination))
}

function createRideFormState(): RideFormState {
  return {
    date: '',
    departureTime: '',
    fahrerId: null,
    fahrzeugId: null,
    driverName: '',
    endTime: '',
    endOnFollowingDay: null,
    themeTitle: '',
    themeDestination: '',
    remarks: '',
    tour: '',
    passengers: [createEmptyPassenger(1)],
    passengerOrder: 'pickup',
    series: createEmptySeriesForm(),
    seriesScope: 'single',
    includeChangedDates: false,
    loadedRide: null,
  }
}

export function createInitialRideForms(): Record<RideFormType, RideFormState> {
  return {
    standard: createRideFormState(),
    theme: createRideFormState(),
  }
}

/** The form of a standard or theme ride as it opens for a saved ride. */
export function toRideForm(ride: CalendarRide): RideFormState {
  const isTheme = ride.type === 'theme'
  const themeDestination = isTheme
    ? ride.stored?.destination || (ride.passengers[0]?.destinationAddress ?? '')
    : ''
  const departureTime = ride.time.trim()

  return {
    ...createRideFormState(),
    date: toDateInputValue(ride.date),
    // A departure at the first pickup stays empty, so that it moves along when the pickups change.
    departureTime: departureTime === getEarliestPickupTime(ride.passengers) ? '' : departureTime,
    // Somebody who has been deactivated is not in the list, but stays in the ride until the field is emptied.
    driverName: ride.driverName || (ride.fahrerId ? 'Fahrer nicht in der Liste' : ''),
    fahrerId: ride.fahrerId,
    fahrzeugId: ride.fahrzeugId,
    endTime: (ride.endTime ?? '').trim(),
    // Kept as saved, so that a ride ending on the following day, also after 24 hours, keeps its end.
    endOnFollowingDay: ride.endOnFollowingDay ?? null,
    themeTitle: isTheme ? ride.title : '',
    themeDestination,
    remarks: ride.remarks,
    tour: ride.tour ?? '',
    passengers: ride.passengers.length > 0
      ? ride.passengers
      : applyThemeDestinationToPassengers([createEmptyPassenger(1)], themeDestination),
    passengerOrder: ride.stored?.hasFixedPassengerOrder ? 'fixed' : 'pickup',
    // A series is created with its first ride; a ride of a series changes this date unless chosen otherwise.
    loadedRide: ride,
  }
}

/** The form of a rental as it opens for a saved one. */
export function toRentalForm(ride: CalendarRide): RentalFormState {
  return {
    name: ride.title,
    dateFrom: toDateInputValue(ride.date),
    dateTo: toDateInputValue(ride.dateBis ?? ride.date),
    timeFrom: getRentalStartTime(ride.time),
    timeTo: (ride.endTime ?? '').trim() || getRentalEndTime(ride.time),
    vehicleId: ride.fahrzeugId,
    remarks: ride.remarks,
  }
}
