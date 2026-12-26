export interface Fahrzeug {
  id: number
  kennzeichen: string
  bezeichnung: string
  kapazitaet: number
  kilometerstand: number
  betriebsaufnahme: string
  bemerkung: string | null
  status: string
  aktiv: boolean
  initiativeId: number
  initiativeName: string | null
  letzteWartung: string | null
  naechsteWartung: string | null
  offeneSchaeden: number
  // What a change is based on (F13), see useOpenedEntry. Null for drivers, who change nothing.
  version: string | null
}

export type FahrzeugFormMode = 'create' | 'edit'

export interface FahrzeugFormData {
  kennzeichen: string
  bezeichnung: string
  kapazitaet: string
  kilometerstand: string
  betriebsaufnahme: string
  initiativeId: string
  bemerkung: string
  status: string
}

export type FahrzeugFieldType = 'text' | 'date' | 'textarea' | 'number' | 'select'

export interface FahrzeugFieldConfig {
  name: keyof FahrzeugFormData
  label: string
  type: FahrzeugFieldType
  // The keyboard of a phone, where the type does not say it.
  inputMode?: 'numeric'
  options?: Array<{ label: string; value: string }>
}