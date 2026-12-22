import type { Fahrzeug } from '../../types/Fahrzeug'
import type { FahrzeugBelegung } from '../../types/FahrzeugBelegung'
import type { RentalRequestInput } from '../../types/RentalRequest'
import { addDays, parseDateInputValue, toDateKey } from '../dashboard/utils/dateUtils.ts'

export type RentalRequestForm = {
  vehicleId: string
  dateFrom: string
  timeFrom: string
  dateTo: string
  timeTo: string
  purpose: string
  persons: string
  renter: string
  responsible: string
  phone: string
  remarks: string
}

// As on the server, see RentalRequestRules.
export const maxPersons = 100
export const maxYearsAhead = 2

type Person = { vorname?: string | null; nachname?: string | null; telefonnummer?: string | null } | null

export function createRentalRequestForm(selectedDate: Date | null, today: Date, person: Person): RentalRequestForm {
  const date = selectedDate && toDateKey(selectedDate) >= toDateKey(today) ? toDateKey(selectedDate) : ''
  return {
    vehicleId: '',
    dateFrom: date,
    timeFrom: '',
    dateTo: date,
    timeTo: '',
    purpose: '',
    persons: '',
    renter: [person?.vorname, person?.nachname].filter(Boolean).join(' '),
    responsible: '',
    phone: person?.telefonnummer ?? '',
    remarks: '',
  }
}

// The last day follows the first one, until it lies behind it on purpose.
export function withDateFrom(form: RentalRequestForm, dateFrom: string): RentalRequestForm {
  return { ...form, dateFrom, dateTo: !form.dateTo || form.dateTo < dateFrom || form.dateTo === form.dateFrom ? dateFrom : form.dateTo }
}

export function rentableVehicles(vehicles: Fahrzeug[]) {
  return vehicles.filter((vehicle) => vehicle.aktiv)
}

/** What is still missing, in the order of the form. The server checks everything again. */
export function findFormError(form: RentalRequestForm, now: Date): string | null {
  if (!form.vehicleId) return 'Bitte wähle ein Fahrzeug aus.'
  if (!form.dateFrom || !form.timeFrom) return 'Bitte gib an, wann du das Fahrzeug abholen möchtest.'
  if (!form.dateTo || !form.timeTo) return 'Bitte gib an, wann du das Fahrzeug zurückbringst.'
  const [from, to] = [startOf(form), endOf(form)]
  if (to <= from) return 'Das Ende muss nach dem Beginn liegen.'
  const current = `${toDateKey(now)}T${String(now.getHours()).padStart(2, '0')}:${String(now.getMinutes()).padStart(2, '0')}:00`
  if (from <= current) return 'Der Beginn muss in der Zukunft liegen.'
  if (form.dateTo > latestDate(now)) return 'Eine Mietanfrage ist höchstens zwei Jahre im Voraus möglich.'
  if (!form.purpose.trim()) return 'Bitte gib an, wofür du das Fahrzeug brauchst.'
  const persons = Number(form.persons)
  if (!Number.isInteger(persons) || persons < 1 || persons > maxPersons) return `Bitte gib an, wie viele Personen mitfahren (1 bis ${maxPersons}).`
  if (!form.renter.trim()) return 'Bitte gib deinen Namen oder den Namen des Vereins an.'
  if (!/\d/.test(form.phone)) return 'Bitte gib eine Telefonnummer für Rückfragen an.'
  return null
}

export function latestDate(now: Date) {
  return toDateKey(new Date(now.getFullYear() + maxYearsAhead, now.getMonth(), now.getDate()))
}

const startOf = (form: RentalRequestForm) => `${form.dateFrom}T${form.timeFrom}:00`
const endOf = (form: RentalRequestForm) => `${form.dateTo}T${form.timeTo}:00`

export function toRentalRequestInput(form: RentalRequestForm): RentalRequestInput {
  return {
    fahrzeugId: Number(form.vehicleId),
    von: startOf(form),
    bis: endOf(form),
    zweck: form.purpose.trim(),
    personenzahl: Number(form.persons),
    mieter: form.renter.trim(),
    ansprechperson: form.responsible.trim() || null,
    telefon: form.phone.trim(),
    bemerkung: form.remarks.trim() || null,
  }
}

/**
 * The days of the rental on which the vehicle is not free, as "YYYY-MM-DD". A day counts as taken as a whole, even
 * if the vehicle is needed for one hour only. The server refuses such a request as well.
 */
export function findTakenDays(form: RentalRequestForm, occupancy: FahrzeugBelegung[], now: Date): string[] {
  if (!form.vehicleId || !form.dateFrom || !form.dateTo || form.dateTo > latestDate(now)) return []

  const own = occupancy.filter((entry) => entry.fahrzeugId === Number(form.vehicleId))
  const days: string[] = []
  // Until midnight does not touch the day that begins then.
  const isInRental = (day: string) => day < form.dateTo || (day === form.dateTo && (form.timeTo !== '00:00' || form.dateFrom === form.dateTo))
  for (let date = parseDateInputValue(form.dateFrom); isInRental(toDateKey(date)); date = addDays(date, 1)) {
    const [day, nextDay] = [toDateKey(date), toDateKey(addDays(date, 1))]
    if (own.some((entry) => entry.von < `${nextDay}T00:00:00` && entry.bis > `${day}T00:00:00`)) days.push(day)
  }
  return days
}

const shortDate = (day: string) => day.split('-').reverse().join('.')

export function describeTakenDays(days: string[]) {
  const named = days.slice(0, 3).map(shortDate)
  const text = days.length > 3
    ? `${named.join(', ')} und an weiteren Tagen`
    : named.length > 1 ? `${named.slice(0, -1).join(', ')} und am ${named.at(-1)}` : named[0]
  return `Das Fahrzeug ist am ${text} schon belegt. Bitte wähle andere Tage oder ein anderes Fahrzeug.`
}

const weekday = new Intl.DateTimeFormat('de-DE', { weekday: 'short', day: '2-digit', month: '2-digit', year: 'numeric' })
const formatDay = (time: string) => weekday.format(parseDateInputValue(time))
const formatClock = (time: string) => time.slice(11, 16)

/** "Di., 12.01.2027, 09:00 bis 17:00 Uhr" */
export function formatPeriod(from: string, to: string) {
  return from.slice(0, 10) === to.slice(0, 10)
    ? `${formatDay(from)}, ${formatClock(from)} bis ${formatClock(to)} Uhr`
    : `${formatDay(from)}, ${formatClock(from)} Uhr bis ${formatDay(to)}, ${formatClock(to)} Uhr`
}

const berlinMoment = new Intl.DateTimeFormat('de-DE', { timeZone: 'Europe/Berlin', day: '2-digit', month: '2-digit', year: 'numeric' })

/** The day of a moment that the server gives in UTC. */
export function formatMoment(moment: string) {
  return berlinMoment.format(new Date(moment))
}
