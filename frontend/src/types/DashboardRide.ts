export type RideType = 'standard' | 'theme' | 'rental'

export type RideStatus =
  | 'open'
  | 'assigned'
  | 'completed'
  | 'theme'
  | 'rental'
  | 'saved'

export type PassengerForm = {
  id: number
  sourceGuestId?: number | null
  saveAsGuest?: boolean
  name: string
  phone: string
  pickupAddress: string
  destinationAddress: string
  time: string
  endTime?: string | null
  istAbgehakt?: boolean
  abgehaktAm?: string | null
}

export type CalendarRide = {
  id: number
  date: Date
  dateBis?: Date | null
  type: RideType
  status: RideStatus
  title: string
  time: string
  endTime?: string | null
  fahrerId: number | null
  fahrzeugId: number | null
  driverName: string
  createdByName: string
  passengers: PassengerForm[]
  remarks: string
  // Guests do not get the number.
  passengerCount: number | null
  hasDriver: boolean
  // The server left out all personal data, because it is not the driver's own ride.
  isOverview: boolean
}

// A ride while it is edited, before the server has answered.
export type CalendarRideDraft = Omit<CalendarRide, 'passengerCount' | 'hasDriver' | 'isOverview'>
