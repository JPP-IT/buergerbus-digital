import type { PassengerForm } from '../../../types/DashboardRide'

type PassengerPhoneFields = Pick<PassengerForm, 'phone' | 'handynummer' | 'festnetznummer'>

export type PassengerPhone = { label: string; number: string }

/** Every number of the passenger that is filled in, so the driver can try the next one. */
export function getPassengerPhones(passenger: PassengerPhoneFields): PassengerPhone[] {
  return [
    { label: 'Telefon', number: passenger.phone },
    { label: 'Handy', number: passenger.handynummer ?? '' },
    { label: 'Festnetz', number: passenger.festnetznummer ?? '' },
  ]
    .map(entry => ({ ...entry, number: entry.number.trim() }))
    .filter(entry => entry.number)
}
