import type { SeriesRuleDto } from '../features/dashboard/utils/rideSeries.ts'

export type RideType = 'standard' | 'theme' | 'rental'

export type RideStatus =
  | 'open'
  | 'assigned'
  | 'completed'
  | 'theme'
  | 'rental'
  | 'saved'

export type PassengerTimeField = 'time' | 'appointmentTime' | 'endTime' | 'returnTime' | 'returnEndTime'

export type PassengerForm = {
  id: number
  sourceGuestId?: number | null
  saveAsGuest?: boolean
  name: string
  phone: string
  festnetznummer?: string
  handynummer?: string
  hinweise?: string
  pickupAddress: string
  destinationAddress: string
  // Abholung. All times are wall-clock times in Europe/Berlin; a time before the departure of the ride is on
  // the following day.
  time: string
  // The fixed appointment or arrival at the destination.
  appointmentTime?: string | null
  // Ausstieg.
  endTime?: string | null
  // The way back is part of the same ride, with its own place and time of pickup.
  hasReturnTrip?: boolean
  returnPickupAddress?: string
  returnDestinationAddress?: string
  // Only in the form: which of the two have not gone along with the way there, see changePassengerAddress.
  ownReturnAddresses?: { returnPickupAddress?: boolean; returnDestinationAddress?: boolean }
  returnTime?: string
  returnEndTime?: string
  // The day of a time above, where it was chosen or saved explicitly and differs from the rule of
  // isOnFollowingDay: true for the following day, false for the day of the ride.
  followingDay?: Partial<Record<PassengerTimeField, boolean>>
  hatBegleitperson?: boolean
  hilfsmittel?: string | null
  istAbgehakt?: boolean
  abgehaktAm?: string | null
  // Who the server has in this row. Missing for a passenger who is not saved yet.
  stored?: {
    id: number
    fahrgastId: number | null
    vorname: string
    nachname: string
    name: string
  }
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
  // The state the server knows the ride by (F13). Every write sends it back exactly as it came.
  version: string
  date: Date
  dateBis?: Date | null
  type: RideType
  status: RideStatus
  title: string
  // The departure (Abfahrt); for a rental the range "HH:mm-HH:mm".
  time: string
  // The end as it was entered, empty when the ride has none.
  endTime?: string | null
  // The explicit day of the end, as PassengerForm.followingDay.
  endOnFollowingDay?: boolean | null
  // The planned end the server computed, also for a ride without an end: "YYYY-MM-DDTHH:mm:00".
  plannedEnd?: string | null
  fahrerId: number | null
  fahrzeugId: number | null
  driverName: string
  createdByName: string
  // The last change (F13), in UTC. The name is only sent to the administration and the disposition; without it
  // the account is deleted.
  changedAt: string | null
  changedByName: string | null
  // In the order of the ride: the one somebody has put them in, otherwise by pickup.
  passengers: PassengerForm[]
  occupancy?: RideOccupancy | null
  remarks: string
  // Rides of one tour share their vehicle (F09). A short name such as "Vormittag", never a person's name,
  // because the drivers see it too.
  tour?: string | null
  // The series the ride belongs to, if any (F09).
  series?: RideSeriesInfo | null
  // Not known in the calendar of the guests.
  passengerCount: number | null
  // Somebody who can drive.
  hasDriver: boolean
  // The ride keeps a driver who cannot drive any more, so hasDriver is false. Only planners learn that.
  hasInactiveDriver?: boolean
  // The server left out all personal data, because it is not the driver's own ride.
  isOverview: boolean
  // What the server has and the calendar does not show.
  stored?: {
    destination: string
    // Somebody has put the passengers in order (F07).
    hasFixedPassengerOrder: boolean
  }
  // Only in the calendar of the guests, which shows occupied vehicles instead of rides.
  vehicleColor?: string
}

export type RideSeriesInfo = {
  id: number
  rule: SeriesRuleDto
  // This date was changed on its own and differs from the rest of the series.
  changedOnItsOwn: boolean
}

// A ride while it is edited, before the server has answered.
export type CalendarRideDraft = Omit<CalendarRide, 'version' | 'changedAt' | 'changedByName' | 'passengerCount' | 'hasDriver' | 'hasInactiveDriver' | 'isOverview' | 'stored' | 'series'> & {
  destination: string
  // Somebody was moved in the form: the order of the passengers is saved too.
  savesPassengerOrder?: boolean
}

// One change of a ride as the server describes it (F13). Without both values only the field is known, because
// the server does not keep them; without one of them the field was or is empty.
export type RideChange = {
  feld: string
  alt: string | null
  neu: string | null
  // The passenger it concerns.
  fahrgast: string | null
}

export type RideHistoryEntry = {
  // In UTC.
  zeitpunkt: string
  // Nobody for a deleted account.
  person: string | null
  art: 'Angelegt' | 'Geaendert'
  aenderungen: RideChange[]
}
