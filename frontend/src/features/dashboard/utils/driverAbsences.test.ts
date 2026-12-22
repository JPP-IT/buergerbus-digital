import assert from 'node:assert/strict'
import test from 'node:test'
import type { Absence } from '../../../types/Absence'
import type { CalendarRide } from '../../../types/DashboardRide'
import type { RideFormState } from '../types/rideFormTypes'
import { findAbsencesForForm, findAbsencesForRide } from './driverAbsences.ts'
import { createInitialRideForms } from './rideFormUtils.ts'

const absence = (id: number, von: string, bis: string, fahrerId = 7): Absence => ({ id, fahrerId, von, bis, art: 'Urlaub' })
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

test('a ride that is done and a rental need no driver', () => {
  assert.deepEqual(forRide({ status: 'completed' }), [])
  assert.deepEqual(forRide({ type: 'rental', status: 'rental', time: '09:30-10:30' }), [])
})
