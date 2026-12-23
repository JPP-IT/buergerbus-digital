import type { Fahrzeug } from '../../types/Fahrzeug'
import type { FahrzeugBelegung } from '../../types/FahrzeugBelegung'
import type { RentalRequestInput } from '../../types/RentalRequest'
import { parseDateInputValue, toDateKey } from '../dashboard/utils/dateUtils.ts'

export type RentalPeriod = {
  dateFrom: string
  timeFrom: string
  dateTo: string
  timeTo: string
}

export type RentalRequestForm = RentalPeriod & {
  vehicleId: string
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
export function withDateFrom(period: RentalPeriod, dateFrom: string): Pick<RentalPeriod, 'dateFrom' | 'dateTo'> {
  return { dateFrom, dateTo: !period.dateTo || period.dateTo < dateFrom || period.dateTo === period.dateFrom ? dateFrom : period.dateTo }
}

/** The period of a request, to be changed by the disposition. */
export function toRentalPeriod(from: string, to: string): RentalPeriod {
  return { dateFrom: from.slice(0, 10), timeFrom: from.slice(11, 16), dateTo: to.slice(0, 10), timeTo: to.slice(11, 16) }
}

export function rentableVehicles(vehicles: Fahrzeug[]) {
  return vehicles.filter((vehicle) => vehicle.aktiv)
}

/** What is still missing, in the order of the form. The server checks everything again. */
export function findFormError(form: RentalRequestForm, now: Date): string | null {
  if (!form.vehicleId) return 'Bitte wähle ein Fahrzeug aus.'
  if (!form.dateFrom || !form.timeFrom) return 'Bitte gib an, wann du das Fahrzeug abholen möchtest.'
  if (!form.dateTo || !form.timeTo) return 'Bitte gib an, wann du das Fahrzeug zurückbringst.'
  if (endOf(form) <= startOf(form)) return 'Das Ende muss nach dem Beginn liegen.'
  const current = `${toDateKey(now)}T${String(now.getHours()).padStart(2, '0')}:${String(now.getMinutes()).padStart(2, '0')}:00`
  if (startOf(form) <= current) return 'Der Beginn muss in der Zukunft liegen.'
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

export const isComplete = (period: RentalPeriod) => Boolean(period.dateFrom && period.timeFrom && period.dateTo && period.timeTo)
export const startOf = (period: RentalPeriod) => `${period.dateFrom}T${period.timeFrom}:00`
export const endOf = (period: RentalPeriod) => `${period.dateTo}T${period.timeTo}:00`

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

/** When the vehicle is taken during the rental, in order. The server refuses such a request as well. */
export function findTakenPeriods(vehicleId: string, period: RentalPeriod, occupancy: FahrzeugBelegung[]): FahrzeugBelegung[] {
  return isComplete(period) ? findOccupancy(vehicleId, startOf(period), endOf(period), occupancy) : []
}

/** Everything the vehicle is planned for on the days of the rental, to choose the times by it. */
export function findOccupancyOfDays(vehicleId: string, { dateFrom, dateTo }: RentalPeriod, occupancy: FahrzeugBelegung[]): FahrzeugBelegung[] {
  return dateFrom && dateTo ? findOccupancy(vehicleId, `${dateFrom}T00:00:00`, `${dateTo}T24:00:00`, occupancy) : []
}

// Half-open as on the server: a rental may start when the last ride ends.
function findOccupancy(vehicleId: string, from: string, to: string, occupancy: FahrzeugBelegung[]) {
  const seen = new Set<string>()
  return occupancy
    .filter((entry) => entry.fahrzeugId === Number(vehicleId) && entry.von < to && entry.bis > from)
    // The rides of a tour may have the same times.
    .filter(({ von, bis }) => !seen.has(von + bis) && seen.add(von + bis))
    .sort((a, b) => a.von.localeCompare(b.von))
}

export function describePeriods(periods: FahrzeugBelegung[]) {
  const named = periods.slice(0, 3).map(({ von, bis }) => formatPeriod(von, bis)).join('; ')
  return periods.length > 3 ? `${named} und zu weiteren Zeiten` : named
}

const weekday = new Intl.DateTimeFormat('de-DE', { weekday: 'short', day: '2-digit', month: '2-digit', year: 'numeric' })
/** "Di., 12.01.2027" */
export const formatDay = (time: string) => weekday.format(parseDateInputValue(time))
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
