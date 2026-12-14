import type { PassengerForm } from '../../../types/DashboardRide'
import type { RideFormState, RideFormType } from '../types/rideFormTypes'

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
    passenger.endTime?.trim() ||
    passenger.hatBegleitperson ||
    passenger.hilfsmittel?.trim()
  )
}

export function getPassengerEndTimestamp(passenger: PassengerForm, rideDate: string, rideEndDate: string) {
  if (!passenger.endTime) return null

  const date = passenger.endsOnRideEndDate ? rideEndDate : rideDate
  return `${date}T${passenger.endTime}:00`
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
    endDate: '',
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
