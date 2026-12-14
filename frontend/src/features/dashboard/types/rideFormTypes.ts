import type { PassengerForm } from '../../../types/DashboardRide'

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
  themeTitle: string
  themeDestination: string
  remarks: string
  passengers: PassengerForm[]
}
