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
  endsOnRideEndDate?: boolean
  hatBegleitperson?: boolean
  hilfsmittel?: string | null
  istAbgehakt?: boolean
  abgehaktAm?: string | null
}

export type RideOccupancy = {
  kapazitaet: number
  maximaleBelegung: number
  abschnitte: Array<{
    startzeit: string
    endzeit: string
    belegt: number
    frei: number
  }>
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
  occupancy?: RideOccupancy | null
  remarks: string
}
