import type { PassengerForm, RideType } from '../../../types/DashboardRide'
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

/** Empty rows are not saved in a draft. In a theme ride the destination belongs to the ride and is in every row. */
export function hasPassengerDraftContent(passenger: PassengerForm, type?: RideType) {
  return Boolean(
    passenger.sourceGuestId ||
    passenger.name.trim() ||
    passenger.phone.trim() ||
    passenger.pickupAddress.trim() ||
    (type !== 'theme' && passenger.destinationAddress.trim()) ||
    passenger.time.trim() ||
    passenger.endTime?.trim() ||
    passenger.hatBegleitperson ||
    passenger.hilfsmittel?.trim()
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
    endDate: '',
    fahrerId: null,
    fahrzeugId: null,
    driverName: '',
    endTime: '',
    themeTitle: '',
    themeDestination: '',
    remarks: '',
    passengers: [createEmptyPassenger(1)],
    loadedRide: null,
  }
}

export function createInitialRideForms(): Record<RideFormType, RideFormState> {
  return {
    standard: createRideFormState(),
    theme: createRideFormState(),
  }
}
