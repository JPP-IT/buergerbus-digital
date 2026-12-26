export type Zieladresse = {
  id: number
  bezeichnung: string
  adresse: string
  hinweise: string | null
  initiativeId: number
  initiativeName: string | null
  // What a change is based on (F13), see useOpenedEntry.
  version: string
}

// Only admins name the initiative. For everybody else it is the own one.
export type ZieladresseInput = {
  bezeichnung: string
  adresse: string
  hinweise: string | null
  initiativeId?: number
  version?: string
}
