import type { CalendarRide, PassengerForm } from '../../../types/DashboardRide'

export type RideFormType = 'standard' | 'theme'

export type RideFormState = {
  date: string
  endDate: string
  fahrerId: number | null
  fahrzeugId: number | null
  driverName: string
  endTime: string
  themeTitle: string
  themeDestination: string
  remarks: string
  passengers: PassengerForm[]
  // The ride as it was when the form was opened.
  loadedRide: CalendarRide | null
}

export type RideFormField = keyof Omit<RideFormState, 'passengers' | 'loadedRide'>
