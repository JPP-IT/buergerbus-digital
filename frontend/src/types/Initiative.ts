export type Initiative = {
  id: number
  name: string
  beschreibung: string | null
  angelegtAm: string
  geaendertAm: string | null
}

// What an initiative decides for itself.
export type InitiativeSettings = {
  // Drivers take open rides themselves and give them back (F18). Otherwise the disposition assigns them.
  fahrerDuerfenUebernehmen: boolean
}

export type CreateInitiativeRequest = {
  name: string
  beschreibung: string
}

export type UpdateInitiativeRequest = {
  name: string
  beschreibung: string
}

export type InitiativeDeletePreviewAffected = {
  users: number
  vehicles: number
  maintenanceRecords: number
  damageReports: number
  rides: number
  passengers: number
  rideSegments: number
  rentalRequests: number
  blockedPeriods: number
  targetAddresses: number
  notices: number
}

export type InitiativeDeletePreview = {
  initiativeId: number
  initiativeName: string
  canDelete: boolean
  isDefault: boolean
  reason: string | null
  affected: InitiativeDeletePreviewAffected
}
