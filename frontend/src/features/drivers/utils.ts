import type { Absence } from '../../types/Absence'
import type { FahrerListItem } from '../../types/FahrerListItem'
import { parseDateInputValue } from '../dashboard/utils/dateUtils.ts'
import { findAbsencesOnDay } from '../dashboard/utils/driverAbsences.ts'
import { addDaysToDate, isDateValue } from '../dashboard/utils/rideTimes.ts'
import { isOnDuty, weekdays, type Weekday } from '../dutyTimes/utils.ts'

export type DriverFilter = {
  search: string
  status: 'all' | 'active' | 'inactive'
  availability: 'all' | 'available' | 'absent'
  // The day the availability is about, as from a date input. Empty or over means today.
  day: string
  // The weekday somebody usually drives, with or without a time of that day ("09:30").
  dutyDay: 'all' | Weekday | 'none'
  dutyClock: string
  since: 'all' | 'short' | 'medium' | 'long'
}

export type DriverOrder = 'name' | 'nameReverse' | 'duty' | 'absence' | 'longest' | 'shortest'

export const noDriverFilter: DriverFilter = { search: '', status: 'all', availability: 'all', day: '', dutyDay: 'all', dutyClock: '', since: 'all' }

/** What is over is not loaded, so the filter starts today. */
export const getFilterDay = (day: string, today: string) => isDateValue(day) && day > today ? day : today

export function filterDrivers(drivers: FahrerListItem[], absences: Absence[], filter: DriverFilter, today: string) {
  const search = filter.search.trim().toLowerCase()
  const day = getFilterDay(filter.day, today)
  const onDay = findAbsencesOnDay(absences, parseDateInputValue(day))
  return drivers.filter((driver) =>
    `${driver.fahrerId} ${driver.name} ${driver.telefonnummer ?? ''} ${driver.bemerkung ?? ''}`.toLowerCase().includes(search)
    && (filter.status === 'all' || driver.aktiv === (filter.status === 'active'))
    && matchesDuty(driver, filter)
    && (filter.since === 'all' || getSince(driver.fahrerSeit, today) === filter.since)
    && (filter.availability === 'all' || (driver.aktiv && matchesAvailability(onDay.filter(isOf(driver)), day, filter.availability))))
}

const isOf = (driver: FahrerListItem) => (absence: Absence) => absence.fahrerId === driver.fahrerId

const numberOf = (day: DriverFilter['dutyDay']) => weekdays.indexOf(day as Weekday) + 1

function matchesDuty({ dienstzeiten }: FahrerListItem, { dutyDay, dutyClock }: DriverFilter) {
  if (dutyDay === 'all') return true
  return dutyDay === 'none' ? dienstzeiten.length === 0 : isOnDuty(dienstzeiten, numberOf(dutyDay), dutyClock)
}

// Who is away for a part of the day is in both lists: absent, but there for the rest.
function matchesAvailability(onDay: Absence[], day: string, availability: 'available' | 'absent') {
  return availability === 'absent' ? onDay.length > 0 : hasFreeTime(onDay, day)
}

// The absences are in order and do not overlap, but two of them can take the whole day together.
function hasFreeTime(onDay: Absence[], day: string) {
  let busyUntil = `${day}T00:00:00`
  for (const { von, bis } of onDay) {
    if (von > busyUntil) return true
    busyUntil = bis
  }
  return busyUntil < `${addDaysToDate(day, 1)}T00:00:00`
}

function getSince(since: string, today: string): DriverFilter['since'] {
  const yearsAgo = (years: number) => `${Number(today.slice(0, 4)) - years}${today.slice(4)}`
  if (since > yearsAgo(1)) return 'short'
  return since > yearsAgo(5) ? 'medium' : 'long'
}

/** Filtered by a weekday, the order of the duty times is the one of that day. */
export function sortDrivers(drivers: FahrerListItem[], absences: Absence[], order: DriverOrder, dutyDay: DriverFilter['dutyDay'] = 'all') {
  const compareNames = (left: FahrerListItem, right: FahrerListItem) =>
    (left.nachname || left.name).localeCompare(right.nachname || right.name, 'de', { sensitivity: 'base' })
    || left.name.localeCompare(right.name, 'de', { sensitivity: 'base' })
  // Those without an absence or a duty time come last.
  const nextAbsence = (driver: FahrerListItem) => absences.find(isOf(driver))?.von ?? '9999'
  const firstDuty = ({ dienstzeiten }: FahrerListItem) => {
    const first = dienstzeiten.find(({ wochentag }) => !numberOf(dutyDay) || wochentag === numberOf(dutyDay))
    return first ? `${first.wochentag} ${first.von}` : '9'
  }
  const compare: Record<DriverOrder, typeof compareNames> = {
    name: () => 0,
    nameReverse: (left, right) => compareNames(right, left),
    duty: (left, right) => firstDuty(left).localeCompare(firstDuty(right)),
    absence: (left, right) => nextAbsence(left).localeCompare(nextAbsence(right)),
    longest: (left, right) => left.fahrerSeit.localeCompare(right.fahrerSeit),
    shortest: (left, right) => right.fahrerSeit.localeCompare(left.fahrerSeit),
  }
  return [...drivers].sort((left, right) => compare[order](left, right) || compareNames(left, right))
}

/** The absences of a driver as the list shows them: first the one on the day somebody filters by, then the next ones. */
export function getAbsencesOfDriver(driver: FahrerListItem, absences: Absence[], day: string | null) {
  const own = absences.filter(isOf(driver))
  const onDay = day ? findAbsencesOnDay(own, parseDateInputValue(day)) : []
  return [...onDay, ...own.filter((absence) => !onDay.includes(absence))]
}

const date = new Intl.DateTimeFormat('de-DE', { day: '2-digit', month: '2-digit', year: 'numeric' })

/** "01.07.2025" */
export const formatServiceStart = (since: string) => date.format(parseDateInputValue(since))
