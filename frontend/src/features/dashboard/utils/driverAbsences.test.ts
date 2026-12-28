import assert from 'node:assert/strict'
import test from 'node:test'
import type { Absence } from '../../../types/Absence'
import type { CalendarRide, PassengerForm } from '../../../types/DashboardRide'
import type { RideFormState } from '../types/rideFormTypes'
import { countAbsentDrivers, describeAbsentDrivers, findAbsencesForForm, findAbsencesForRide, findAbsencesOnDay, nameAbsences } from './driverAbsences.ts'
import { createEmptyPassenger, createInitialRideForms } from './rideFormUtils.ts'

const absence = (id: number, von: string, bis: string, fahrerId = 7): Absence => ({ id, fahrerId, von, bis, art: 'Urlaub', version: 'Stand 1' })
const morning = absence(1, '2027-03-10T10:00:00', '2027-03-10T12:00:00')
const holiday = absence(2, '2027-03-11T00:00:00', '2027-03-13T00:00:00')
const colleague = absence(3, '2027-03-01T00:00:00', '2027-04-01T00:00:00', 8)
const absences = [morning, holiday, colleague]

const idsOf = (found: Absence[]) => found.map(({ id }) => id)
const forForm = (changes: Partial<RideFormState>, driverId: number | null = 7) =>
  idsOf(findAbsencesForForm(absences, driverId, { ...createInitialRideForms().standard, date: '2027-03-10', ...changes }, 60))

test('the form finds the absences from the departure to the planned end', () => {
  assert.deepEqual(forForm({ departureTime: '09:30' }), [1])
  // One may start when the other ends.
  assert.deepEqual(forForm({ departureTime: '09:00' }), [])
  assert.deepEqual(forForm({ departureTime: '12:00' }), [])
  assert.deepEqual(forForm({ departureTime: '09:00', endTime: '10:05' }), [1])
  // Over midnight into the holiday.
  assert.deepEqual(forForm({ departureTime: '23:30' }), [2])
})

test('the times of the passengers count as well', () => {
  const withPassenger = (changes: Partial<PassengerForm>, form: Partial<RideFormState> = {}) =>
    forForm({ ...form, passengers: [{ ...createEmptyPassenger(1), ...changes }] })
  // The first pickup is the departure, and without a drop-off a passenger rides the usual hour.
  assert.deepEqual(withPassenger({ time: '08:30' }), [])
  assert.deepEqual(withPassenger({ time: '09:30' }), [1])
  assert.deepEqual(withPassenger({ time: '08:30', endTime: '10:15' }), [1])
  assert.deepEqual(withPassenger({ time: '08:30', hasReturnTrip: true, returnTime: '09:30' }), [1])
  // An end of its own comes first.
  assert.deepEqual(withPassenger({ time: '08:30', endTime: '10:15' }, { endTime: '09:45' }), [])
})

test('a ride over several absences finds all of them', () => {
  assert.deepEqual(forForm({ departureTime: '11:00', endTime: '01:00', endOnFollowingDay: true }), [1, 2])
})

test('without a departure the whole day counts, without a date or a driver nothing', () => {
  assert.deepEqual(forForm({}), [1])
  assert.deepEqual(forForm({ date: '' }), [])
  assert.deepEqual(forForm({}, null), [])
  assert.deepEqual(forForm({}, 8), [3])
})

const ride = {
  type: 'standard', status: 'assigned', date: new Date(2027, 2, 10), time: '09:30', plannedEnd: '2027-03-10T10:30:00', fahrerId: 7, passengers: [],
} as unknown as CalendarRide
const forRide = (changes: Partial<CalendarRide>) => idsOf(findAbsencesForRide(absences, { ...ride, ...changes }))

test('a ride finds the absences of its driver', () => {
  assert.deepEqual(forRide({}), [1])
  assert.deepEqual(forRide({ plannedEnd: '2027-03-10T10:00:00' }), [])
  assert.deepEqual(forRide({ plannedEnd: '2027-03-11T01:00:00' }), [1, 2])
  assert.deepEqual(forRide({ fahrerId: null }), [])
  // A draft without departure.
  assert.deepEqual(forRide({ status: 'saved', time: '', plannedEnd: null }), [1])
})

const calendar = nameAbsences(
  [...absences, absence(4, '2027-03-10T15:00:00', '2027-03-11T00:00:00'), absence(5, '2027-03-09T18:00:00', '2027-03-10T08:00:00', 9), absence(6, '2027-03-10T00:00:00', '2027-03-11T00:00:00', 10)],
  [{ fahrerId: 7, name: 'Erika Beispiel' }, { fahrerId: 8, name: 'Anton Muster' }, { fahrerId: 9, name: 'Zoe Test' }],
)
const onDay = (day: number) => findAbsencesOnDay(calendar, new Date(2027, 2, day))

test('a day of the calendar names the absent drivers in order, with the time of a part of the day', () => {
  // Driver 10 is not in the list, because the account does not drive any more.
  assert.deepEqual(idsOf(onDay(10)), [3, 1, 4, 5])
  assert.equal(describeAbsentDrivers(onDay(10), new Date(2027, 2, 10)),
    'Anton Muster, Erika Beispiel (10:00 bis 12:00 Uhr), Erika Beispiel (ab 15:00 Uhr), Zoe Test (bis 08:00 Uhr)')
  assert.equal(countAbsentDrivers(onDay(10)), 3)
  assert.equal(describeAbsentDrivers([], new Date(2027, 2, 10)), '')
})

test('an absence ends before midnight of the next day', () => {
  assert.deepEqual([12, 13, 31].map((day) => idsOf(onDay(day))), [[3, 2], [3], [3]])
  assert.deepEqual(idsOf(findAbsencesOnDay(calendar, new Date(2027, 3, 1))), [])
  // The clocks go forward on 28 March 2027.
  assert.equal(describeAbsentDrivers(onDay(28), new Date(2027, 2, 28)), 'Anton Muster')
})

test('a ride that is done and a rental need no driver', () => {
  assert.deepEqual(forRide({ status: 'completed' }), [])
  assert.deepEqual(forRide({ type: 'rental', status: 'rental', time: '09:30-10:30' }), [])
})
