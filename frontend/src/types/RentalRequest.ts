// 'Entfallen': accepted, but the disposition has taken the rental out of the calendar before it was over.
export type RentalRequestStatus = 'Offen' | 'Angenommen' | 'Abgelehnt' | 'Entfallen'

// A guest asks to rent a vehicle (F16). Times are local times of the initiative without an offset, as for a ride.
export type RentalRequest = {
  id: number
  initiativeId: number
  initiative: string | null
  // Once accepted, vehicle and period are those of the rental in the calendar.
  // Missing when the vehicle has been deleted since.
  fahrzeugId: number | null
  fahrzeug: string | null
  von: string
  bis: string
  zweck: string
  personenzahl: number
  mieter: string
  ansprechperson: string | null
  telefon: string
  email: string | null
  bemerkung: string | null
  status: RentalRequestStatus
  antwort: string | null
  angelegtAm: string
  bearbeitetAm: string | null
  // Only for the disposition.
  bearbeitetVon: string | null
  fahrtId: number | null
}

export type RentalRequestInput = {
  fahrzeugId: number
  von: string
  bis: string
  zweck: string
  personenzahl: number
  mieter: string
  ansprechperson: string | null
  telefon: string
  bemerkung: string | null
}
