import type { PassengerForm, RideChange } from '../../../types/DashboardRide'
import { formatMoment, formatMomentDay } from '../../../utils/berlinTime.ts'

// Who changed what in a ride and when (F13), in words.

export const RIDE_DELETED_MESSAGE = 'Diese Fahrt wurde inzwischen gelöscht.'

/** "am 22.12.2026 um 10:05 Uhr von Dora Dispo" for a time in UTC. Without a name the account is deleted. */
export function describeWhenAndWho(utc: string, person: string | null) {
  const time = formatMoment(utc, { hour: '2-digit', minute: '2-digit' })
  return `am ${formatMomentDay(utc)} um ${time} Uhr von ${person ?? 'einem gelöschten Konto'}`
}

/** "Abfahrt: 09:30 (vorher 09:00)", or only "Telefon geändert" where the server does not keep the values. */
export function describeRideChange({ feld, alt, neu, fahrgast }: RideChange) {
  // "Fahrgast hinzugefügt" already says what happened, other than a name of two nouns such as "Abholung Rückfahrt".
  if (/ \p{Ll}\S*$/u.test(feld)) {
    const subject = fahrgast ?? neu ?? alt
    return subject ? `${feld}: ${subject}` : feld
  }

  const change = alt === null && neu === null
    ? `${feld} geändert`
    : `${feld}: ${neu ?? 'leer'} (vorher ${alt ?? 'leer'})`
  return fahrgast ? `${fahrgast}: ${change}` : change
}

/** What the planner should know before deleting a ride that is already on its way. */
export function describeCheckedPassengers(passengers: Array<Pick<PassengerForm, 'istAbgehakt'>>): string | null {
  const checked = passengers.filter(passenger => passenger.istAbgehakt).length
  if (checked === 0) return null
  return checked === 1
    ? 'Bei dieser Fahrt ist schon 1 Fahrgast abgehakt.'
    : `Bei dieser Fahrt sind schon ${checked} Fahrgäste abgehakt.`
}
