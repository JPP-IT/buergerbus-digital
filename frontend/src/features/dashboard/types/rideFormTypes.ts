import type { CalendarRide, PassengerForm, PassengerTimeField } from '../../../types/DashboardRide'

export type RideFormType = 'standard' | 'theme'

export type RideFormState = {
  date: string
  // Abfahrt. Empty means the first pickup.
  departureTime: string
  fahrerId: number | null
  fahrzeugId: number | null
  driverName: string
  // Optional. Without it the ride is planned with the standard duration, at least until the last drop-off.
  endTime: string
  // The day of the end where it was chosen explicitly, see PassengerForm.followingDay.
  endOnFollowingDay: boolean | null
  themeTitle: string
  themeDestination: string
  remarks: string
  passengers: PassengerForm[]
  // The ride as it was when the form was opened.
  loadedRide: CalendarRide | null
}

export type RideFormField = keyof Omit<RideFormState, 'passengers' | 'loadedRide'>

// A time in the form whose day can be chosen: the end of the ride or a time of a passenger.
export type FollowingDayTarget = 'rideEnd' | { passengerId: number; field: PassengerTimeField }
