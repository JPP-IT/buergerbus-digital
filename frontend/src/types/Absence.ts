export type AbsenceKind = 'Urlaub' | 'Krank' | 'Fortbildung' | 'Sonstiges'

// When a driver cannot drive (F04). Local times of the initiative without an offset, as for a ride. The end does not
// belong to it: a whole day ends at midnight of the next one.
export type Absence = {
  id: number
  fahrerId: number
  von: string
  bis: string
  art: AbsenceKind
  // What a change is based on (F13), see useOpenedEntry.
  version: string
}

export type AbsenceInput = Pick<Absence, 'von' | 'bis' | 'art'>
