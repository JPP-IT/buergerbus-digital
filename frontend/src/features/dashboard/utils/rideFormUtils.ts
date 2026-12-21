import type { PassengerForm, PassengerTimeField, RideType } from '../../../types/DashboardRide'
import type { FollowingDayTarget, RideFormState, RideFormType } from '../types/rideFormTypes'
import {
  getPlannedRideEnd,
  isDateValue,
  isOnFollowingDay,
  isTimeValue,
  toRideTimestamp,
  type RideLegTimes,
  type RideTimestamp,
} from './rideTimes.ts'
import { createEmptySeriesForm } from './rideSeries.ts'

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

/** Turns the way back on or off. It starts where the way there ended and leads back to the pickup. */
export function setPassengerReturnTrip(passenger: PassengerForm, hasReturnTrip: boolean): PassengerForm {
  if (!hasReturnTrip) return { ...passenger, hasReturnTrip: false }

  return {
    ...passenger,
    hasReturnTrip: true,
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

export function applyThemeDestinationToPassengers(passengers: PassengerForm[], destination: string) {
  return passengers.map((passenger) => ({
    ...passenger,
    destinationAddress: destination,
  }))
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
