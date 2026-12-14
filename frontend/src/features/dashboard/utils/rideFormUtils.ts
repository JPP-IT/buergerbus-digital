import type { PassengerForm } from '../../../types/DashboardRide'
import type { RideFormState, RideFormType } from '../types/rideFormTypes'
import {
  getPlannedRideEnd,
  isDateValue,
  isTimeValue,
  toRideTimestamp,
  type RideLegTimes,
  type RideTimestamp,
} from './rideTimes.ts'

export function createEmptyPassenger(id: number): PassengerForm {
  return {
    id,
    sourceGuestId: null,
    saveAsGuest: false,
    name: '',
    phone: '',
    pickupAddress: '',
    destinationAddress: '',
    time: '',
    istAbgehakt: false,
    abgehaktAm: null,
  }
}

export function hasPassengerDraftContent(passenger: PassengerForm) {
  return Boolean(
    passenger.sourceGuestId ||
    passenger.name.trim() ||
    passenger.phone.trim() ||
    passenger.pickupAddress.trim() ||
    passenger.destinationAddress.trim() ||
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

/** The times of a passenger as ride timestamps; a time before the departure is on the following day. */
export function getPassengerTimestamps(passenger: PassengerForm, rideDate: string, departureTime: string): PassengerTimestamps {
  const at = (time: string | null | undefined) => toRideTimestamp(rideDate, departureTime, time)

  return {
    pickup: at(passenger.time),
    appointment: at(passenger.appointmentTime),
    dropOff: at(passenger.endTime),
    returnPickup: passenger.hasReturnTrip ? at(passenger.returnTime) : null,
    returnArrival: passenger.hasReturnTrip ? at(passenger.returnEndTime) : null,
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
    .filter(hasPassengerDraftContent)
    .flatMap(passenger => getPassengerLegs(passenger, ride.date, departureTime))

  return getPlannedRideEnd(
    `${ride.date}T${departureTime}:00`,
    toRideTimestamp(ride.date, departureTime, ride.endTime),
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
    themeTitle: '',
    themeDestination: '',
    remarks: '',
    passengers: [createEmptyPassenger(1)],
  }
}

export function createInitialRideForms(): Record<RideFormType, RideFormState> {
  return {
    standard: createRideFormState(),
    theme: createRideFormState(),
  }
}
