import type { Fahrzeug, FahrzeugFormData } from '../../types/Fahrzeug'
import type { Schaden, SchadenFormData } from '../../types/Schaden'
import type { Wartung, WartungFormData } from '../../types/Wartung'
import { field, initiativeField, type Field } from '../../utils/mergeFields.ts'
import { WHOLE_NUMBER } from '../../utils/wholeNumber.ts'

export function createEmptyVehicleForm(): FahrzeugFormData {
  return {
    kennzeichen: '',
    bezeichnung: '',
    kapazitaet: '',
    kilometerstand: '',
    betriebsaufnahme: '',
    initiativeId: '',
    bemerkung: '',
    status: '',
  }
}

export function toVehicleFormData(vehicle: Fahrzeug): FahrzeugFormData {
  return {
    kennzeichen: vehicle.kennzeichen,
    bezeichnung: vehicle.bezeichnung,
    kapazitaet: String(vehicle.kapazitaet),
    kilometerstand: String(vehicle.kilometerstand),
    betriebsaufnahme: toDateInputValue(vehicle.betriebsaufnahme),
    initiativeId: String(vehicle.initiativeId),
    bemerkung: vehicle.bemerkung ?? '',
    status: vehicle.status,
  }
}

// What is compared when somebody else has saved the vehicle meanwhile.
export function vehicleFields(initiatives: Array<{ id: number; name: string }>): Field<FahrzeugFormData>[] {
  return [
    field('Kennzeichen', ['kennzeichen']),
    field('Bezeichnung', ['bezeichnung']),
    initiativeField(initiatives),
    field('Kapazität', ['kapazitaet']),
    // "123.000" is the same as "123000".
    field('Kilometerstand', ['kilometerstand'], ({ kilometerstand }) => parseKilometerstand(kilometerstand) ?? kilometerstand.trim(),
      ({ kilometerstand }) => formatKilometerstand(parseKilometerstand(kilometerstand))),
    field('Betriebsaufnahme', ['betriebsaufnahme'], undefined, ({ betriebsaufnahme }) => formatDisplayDate(betriebsaufnahme)),
    field('Status', ['status']),
    field('Bemerkung', ['bemerkung']),
  ]
}

export function formatDisplayDate(value: string) {
  if (!value) {
    return '-'
  }

  const parsedDate = new Date(value)
  if (Number.isNaN(parsedDate.getTime())) {
    return value
  }

  return new Intl.DateTimeFormat('de-DE').format(parsedDate)
}

export function toDateInputValue(value?: string | Date | null): string {
  if (!value) {
    return ''
  }

  if (typeof value === 'string') {
    if (/^\d{4}-\d{2}-\d{2}$/.test(value)) {
      return value
    }

    const dateTimeMatch = value.match(/^(\d{4}-\d{2}-\d{2})\s/)
    if (dateTimeMatch) {
      return dateTimeMatch[1]
    }

    const germanDate = value.match(/^(\d{1,2})\.(\d{1,2})\.(\d{4})$/)
    if (germanDate) {
      const [, day, month, year] = germanDate
      return `${year}-${month.padStart(2, '0')}-${day.padStart(2, '0')}`
    }

    const parsedDate = new Date(value)
    if (!Number.isNaN(parsedDate.getTime())) {
      const year = parsedDate.getFullYear()
      const month = String(parsedDate.getMonth() + 1).padStart(2, '0')
      const day = String(parsedDate.getDate()).padStart(2, '0')

      return `${year}-${month}-${day}`
    }

    return ''
  }

  if (value instanceof Date && !Number.isNaN(value.getTime())) {
    const year = value.getFullYear()
    const month = String(value.getMonth() + 1).padStart(2, '0')
    const day = String(value.getDate()).padStart(2, '0')

    return `${year}-${month}-${day}`
  }

  return ''
}

export function formatKilometerstand(value: number | null | undefined) {
  if (value === null || value === undefined) {
    return '-'
  }

  return `${new Intl.NumberFormat('de-DE').format(value)} km`
}

// The server keeps the mileage as an int.
export const MAX_KILOMETERSTAND = 2_147_483_647

const KILOMETERSTAND = new RegExp(String.raw`^${WHOLE_NUMBER}(?:\s*km)?$`)
const KOSTEN = new RegExp(String.raw`^-?${WHOLE_NUMBER}(?:,\d{1,2})?$`)

// The mileage, also as the list shows it ("123.000 km"). Null for everything that could also mean another number,
// such as "123,5".
export function parseKilometerstand(text: string) {
  const mileage = text.trim()
  return KILOMETERSTAND.test(mileage) ? Number(mileage.replace(/\D/g, '')) : null
}

// An amount in euros, also as the list shows it ("1.250,50 €"). A dot before one or two digits can only be meant as
// a comma. Null for everything that could also mean another amount, such as "1,250".
export function parseKosten(text: string) {
  const amount = text.trim().replace(/\s*(?:€|EUR|Euro)$/i, '')
  if (/^-?\d+\.\d{1,2}$/.test(amount)) return Number(amount)
  return KOSTEN.test(amount) ? Number(amount.replace(/[.\s]/g, '').replace(',', '.')) : null
}

// An amount for the form, "1250" or "1250,50", as parseKosten reads it.
export function toKostenInput(value: number | null) {
  if (value === null) return ''
  return new Intl.NumberFormat('de-DE', {
    useGrouping: false,
    minimumFractionDigits: Number.isInteger(value) ? 0 : 2,
    maximumFractionDigits: 2,
  }).format(value)
}

export function formatCurrency(value: number) {
  return new Intl.NumberFormat('de-DE', {
    style: 'currency',
    currency: 'EUR',
  }).format(value)
}

export function getWartungBadgeClass(value?: string | Date | null): string {
  if (!value) {
    return ''
  }

  const today = new Date()
  today.setHours(0, 0, 0, 0)

  let wartungDate: Date

  if (value instanceof Date) {
    wartungDate = new Date(value.getFullYear(), value.getMonth(), value.getDate())
  } else {
    const text = value.trim()

    if (/^\d{4}-\d{2}-\d{2}/.test(text)) {
      const [year, month, day] = text.substring(0, 10).split('-').map(Number)
      wartungDate = new Date(year, month - 1, day)
    } else {
      const match = text.match(/^(\d{1,2})\.(\d{1,2})\.(\d{2}|\d{4})$/)
      if (!match) {
        return ''
      }

      const day = Number(match[1])
      const month = Number(match[2])
      let year = Number(match[3])

      if (year < 100) {
        year += 2000
      }

      wartungDate = new Date(year, month - 1, day)
    }
  }

  if (Number.isNaN(wartungDate.getTime())) {
    return ''
  }

  wartungDate.setHours(0, 0, 0, 0)

  const diffMs = wartungDate.getTime() - today.getTime()
  const diffDays = Math.ceil(diffMs / (1000 * 60 * 60 * 24))

  if (diffDays <= 0) {
    return 'badge bg-danger'
  }

  if (diffDays <= 30) {
    return 'badge bg-warning text-dark'
  }

  return ''
}

export function getStatusBadgeClasses(status: string) {
  const base = 'inline-flex items-center rounded-full px-2 py-0.5 text-xs font-semibold'

  switch (status) {
    case 'Einsatzbereit':
      return `${base} bg-emerald-100 text-emerald-700`
    // The status is free text, so a value typed without umlauts gets the same colour.
    case 'Wartung fällig':
    case 'Wartung faellig': // eslint-disable-line no-restricted-syntax
      return `${base} bg-amber-100 text-amber-700`
    case 'Werkstatt':
      return `${base} bg-amber-100 text-amber-800`
    case 'Außer Betrieb':
    case 'Ausser Betrieb':
      return `${base} bg-rose-100 text-rose-700`
    default:
      return `${base} bg-slate-100 text-slate-600`
  }
}

export function getAktivBadgeClasses(isAktiv: boolean) {
  return isAktiv
    ? 'inline-flex items-center rounded-full bg-emerald-100 px-2 py-0.5 text-xs font-semibold text-emerald-700'
    : 'inline-flex items-center rounded-full bg-slate-100 px-2 py-0.5 text-xs font-semibold text-slate-600'
}

export function createEmptyWartungForm(): WartungFormData {
  return {
    letzterTermin: '',
    naechsterTermin: '',
    grund: '',
    ort: '',
    kosten: '',
  }
}

export function createEmptySchadenForm(): SchadenFormData {
  return {
    beschreibung: '',
    entstandenAm: '',
    behobenAm: '',
    status: 'Offen',
  }
}

export function toWartungFormData(wartung: Wartung): WartungFormData {
  return {
    letzterTermin: toDateInputValue(wartung.letzterTermin),
    naechsterTermin: toDateInputValue(wartung.naechsterTermin),
    grund: wartung.grund ?? '',
    ort: wartung.ort,
    kosten: toKostenInput(wartung.kosten),
  }
}

export function toSchadenFormData(schaden: Schaden): SchadenFormData {
  return {
    beschreibung: schaden.beschreibung,
    entstandenAm: toDateInputValue(schaden.entstandenAm),
    behobenAm: toDateInputValue(schaden.behobenAm),
    status: schaden.status,
  }
}

// Whether a form is as it was when it was opened.
export function hasSameValues<T extends object>(form: T, opened: T) {
  return (Object.keys(opened) as Array<keyof T>).every((field) => form[field] === opened[field])
}
