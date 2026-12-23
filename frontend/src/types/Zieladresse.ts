export type Zieladresse = {
  id: number
  bezeichnung: string
  adresse: string
  hinweise: string | null
  initiativeId: number
  initiativeName: string | null
}

// Only admins name the initiative. For everybody else it is the own one.
export type ZieladresseInput = {
  bezeichnung: string
  adresse: string
  hinweise: string | null
  initiativeId?: number
}
