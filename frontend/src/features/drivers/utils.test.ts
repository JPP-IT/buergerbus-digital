import assert from 'node:assert/strict'
import test from 'node:test'
import type { Absence } from '../../types/Absence'
import type { DutyTime } from '../../types/DutyTime'
import type { FahrerListItem } from '../../types/FahrerListItem'
import { filterDrivers, formatServiceStart, getAbsencesOfDriver, noDriverFilter, sortDrivers, type DriverFilter, type DriverOrder } from './utils.ts'

const today = '2027-03-10'
const driver = (fahrerId: number, name: string, fahrerSeit: string, changes: Partial<FahrerListItem> = {}): FahrerListItem =>
  ({ fahrerId, benutzerId: fahrerId, name, nachname: name.split(' ')[1] ?? null, fahrerSeit, status: 'Aktiv', aktiv: true, dienstzeiten: [], ...changes })
const duty = (wochentag: number, von: string, bis: string): DutyTime => ({ id: wochentag, wochentag, von: `${von}:00`, bis: `${bis}:00` })
const drivers = [
  driver(1, 'Zoe Ähnlich', '2020-01-01', { telefonnummer: '0123 456', dienstzeiten: [duty(2, '13:00', '17:00'), duty(5, '08:00', '12:00')] }),
  driver(2, 'Anton Zander', '2026-03-10', { bemerkung: 'Nur vormittags' }),
  driver(3, 'Berta Bald', '2026-03-11', { dienstzeiten: [duty(1, '08:00', '12:00'), duty(2, '14:00', '18:00')] }),
  driver(4, 'Ina Inaktiv', '2022-03-11', { status: 'Inaktiv', aktiv: false }),
]

const absence = (id: number, fahrerId: number, von: string, bis: string): Absence => ({ id, fahrerId, von, bis, art: 'Urlaub', version: 'Stand 1' })
const absences = [
  absence(1, 1, '2027-03-10T00:00:00', '2027-03-10T12:00:00'),
  absence(2, 1, '2027-03-10T12:00:00', '2027-03-11T00:00:00'),
  absence(3, 2, '2027-03-10T14:00:00', '2027-03-10T16:00:00'),
  absence(4, 4, '2027-03-10T00:00:00', '2027-03-20T00:00:00'),
  absence(5, 2, '2027-03-12T00:00:00', '2027-03-13T00:00:00'),
]

const found = (changes: Partial<DriverFilter>) => filterDrivers(drivers, absences, { ...noDriverFilter, ...changes }, today).map(({ fahrerId }) => fahrerId)
const sorted = (order: DriverOrder) => sortDrivers(drivers, absences, order).map(({ fahrerId }) => fahrerId)

test('the search looks at the name, the number, the phone number and the remark', () => {
  assert.deepEqual(found({}), [1, 2, 3, 4])
  assert.deepEqual(found({ search: ' ANTON z' }), [2])
  assert.deepEqual(found({ search: '0123' }), [1])
  assert.deepEqual(found({ search: 'vormittags' }), [2])
})

test('drivers are filtered by their status', () => {
  assert.deepEqual(found({ status: 'active' }), [1, 2, 3])
  assert.deepEqual(found({ status: 'inactive' }), [4])
})

test('drivers are filtered by their availability on a day', () => {
  // Driver 1 is away the whole day in two parts, driver 2 for two hours. An inactive one is neither.
  assert.deepEqual(found({ availability: 'absent' }), [1, 2])
  assert.deepEqual(found({ availability: 'available' }), [2, 3])
  assert.deepEqual(found({ availability: 'absent', day: '2027-03-12' }), [2])
  assert.deepEqual(found({ availability: 'available', day: '2027-03-12' }), [1, 3])
  // A day that is over or not complete yet means today.
  for (const day of ['2027-03-09', '', '0002-03-12']) assert.deepEqual(found({ availability: 'absent', day }), [1, 2], day)
})

test('drivers are filtered by the time since they started', () => {
  assert.deepEqual(found({ since: 'short' }), [3])
  // A year to the day is a year.
  assert.deepEqual(found({ since: 'medium' }), [2, 4])
  assert.deepEqual(found({ since: 'long' }), [1])
})

test('drivers are filtered by their duty times', () => {
  assert.deepEqual(found({ dutyDay: 'Dienstag' }), [1, 3])
  assert.deepEqual(found({ dutyDay: 'Montag' }), [3])
  assert.deepEqual(found({ dutyDay: 'Sonntag' }), [])
  assert.deepEqual(found({ dutyDay: 'none' }), [2, 4])
  assert.deepEqual(found({ dutyDay: 'Dienstag', dutyClock: '13:30' }), [1])
  assert.deepEqual(found({ dutyDay: 'Dienstag', dutyClock: '17:00' }), [3])
  // A time without a day is left over from a day chosen before.
  assert.deepEqual(found({ dutyClock: '13:30' }), [1, 2, 3, 4])
  assert.deepEqual(found({ dutyDay: 'none', dutyClock: '13:30' }), [2, 4])
})

test('filters count together', () => {
  assert.deepEqual(found({ since: 'medium', status: 'active' }), [2])
  assert.deepEqual(found({ since: 'medium', availability: 'available', search: 'berta' }), [])
  // Driver 1 is on duty on Tuesdays, but away on that day.
  assert.deepEqual(found({ dutyDay: 'Dienstag', availability: 'available' }), [3])
})

test('drivers are sorted by last name, duty time, next absence and the time since they started', () => {
  assert.deepEqual(sorted('name'), [1, 3, 4, 2])
  assert.deepEqual(sorted('nameReverse'), [2, 4, 3, 1])
  assert.deepEqual(sorted('longest'), [1, 4, 2, 3])
  assert.deepEqual(sorted('shortest'), [3, 2, 4, 1])
  assert.deepEqual(sorted('duty'), [3, 1, 4, 2])
  // On Tuesdays driver 1 starts first.
  assert.deepEqual(sortDrivers(drivers, absences, 'duty', 'Dienstag').map(({ fahrerId }) => fahrerId), [1, 3, 4, 2])
  // The same start: by name. Without an absence at the end.
  assert.deepEqual(sorted('absence'), [1, 4, 2, 3])
  // Without a last name the name counts that is shown.
  assert.deepEqual(sortDrivers([driver(8, 'Zoe Alt', today), driver(9, 'fahrer9', today)], [], 'name').map(({ fahrerId }) => fahrerId), [8, 9])
})

test('the absence on the day of the filter comes first', () => {
  const idsOf = (day: string | null) => getAbsencesOfDriver(drivers[1], absences, day).map(({ id }) => id)
  assert.deepEqual(idsOf(null), [3, 5])
  assert.deepEqual(idsOf('2027-03-12'), [5, 3])
  assert.deepEqual(idsOf('2027-03-20'), [3, 5])
})

test('the start is a day, whatever the time zone', () => {
  assert.equal(formatServiceStart('2025-07-01'), '01.07.2025')
})
