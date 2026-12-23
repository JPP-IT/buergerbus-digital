import type { DutyTime } from './DutyTime'

export interface FahrerListItem {
  fahrerId: number
  benutzerId: number
  name: string
  nachname: string | null
  email?: string | null
  telefonnummer?: string | null
  fahrzeug?: string | null
  status: string
  aktiv: boolean
  bemerkung?: string | null
  // The day the driver was added, "2025-07-01".
  fahrerSeit: string
  // In the order of the week.
  dienstzeiten: DutyTime[]
}
