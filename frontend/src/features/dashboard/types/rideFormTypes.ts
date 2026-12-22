import type { CalendarRide, PassengerForm, PassengerTimeField } from '../../../types/DashboardRide'
import type { SeriesForm } from '../utils/rideSeries'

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
  // Optional name of the tour of the vehicle. Rides of one tour may overlap.
  tour: string
  passengers: PassengerForm[]
  // A new ride only: the rule that repeats it.
  series: SeriesForm
  // A ride of a series only: whether saving changes this date, or this one and all following.
  seriesScope: SeriesScope
  // With seriesScope "following": also the dates that were changed on their own.
  includeChangedDates: boolean
  // The ride as it was when the form was opened.
  loadedRide: CalendarRide | null
}

// A rental has fields of its own.
export type RentalFormState = {
  name: string
  dateFrom: string
  dateTo: string
  timeFrom: string
  timeTo: string
  vehicleId: number | null
  remarks: string
}

export type SeriesScope = 'single' | 'following'

// The text fields of the form. The series has its own setter.
export type RideFormField = keyof Omit<RideFormState, 'passengers' | 'loadedRide' | 'series' | 'seriesScope' | 'includeChangedDates'>

export type RideSeriesChange = Partial<Pick<RideFormState, 'seriesScope' | 'includeChangedDates'>> & { series?: Partial<SeriesForm> }

// A time in the form whose day can be chosen: the end of the ride or a time of a passenger.
export type FollowingDayTarget = 'rideEnd' | { passengerId: number; field: PassengerTimeField }
