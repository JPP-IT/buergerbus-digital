import assert from 'node:assert/strict'
import test from 'node:test'
import type { BlockedPeriod } from '../../types/BlockedPeriod'
import type { Fahrzeug } from '../../types/Fahrzeug'
import {
  createBlockedPeriodForm, describeAvailability, findBlockedPeriodError, findBlocks, formatBlockedPeriod, getBlocksOfDay,
  getPeriodOfRide, isBlockOver, sortBlockedPeriods, toBlockedPeriodForm, toBlockedPeriodInput, toPeriod, type BlockedPeriodForm,
} from './blockedPeriods.ts'

const block = (id: number, von: string, bis: string, fahrzeugId = 1): BlockedPeriod => ({ id, fahrzeugId, von: `${von}:00`, bis: `${bis}:00`, grund: 'Werkstatt' })
const vehicle = (id: number) => ({ id, bezeichnung: `Testbus ${id}` }) as Fahrzeug

const wholeDays = block(1, '2027-01-11T00:00', '2027-01-14T00:00')
const withTimes = block(2, '2027-01-11T09:00', '2027-01-13T12:00')
const form: BlockedPeriodForm = { dateFrom: '2027-01-11', dateTo: '2027-01-13', isWholeDay: true, timeFrom: '', timeTo: '', reason: ' Werkstatt ' }

test('F19: whole days end at midnight after the last day', () => {
  assert.deepEqual(toBlockedPeriodInput(form), { von: wholeDays.von, bis: wholeDays.bis, grund: 'Werkstatt' })
  assert.deepEqual(toBlockedPeriodInput({ ...form, dateTo: '2027-01-31' }).bis, '2027-02-01T00:00:00')
  assert.deepEqual(toBlockedPeriodInput({ ...form, isWholeDay: false, timeFrom: '09:00', timeTo: '12:00' }), { von: withTimes.von, bis: withTimes.bis, grund: 'Werkstatt' })
})

test('F19: a stored period opens in the form as it was entered', () => {
  for (const entry of [wholeDays, withTimes, block(3, '2027-01-11T00:00', '2027-01-11T12:00'), block(4, '2027-03-28T00:00', '2027-03-29T00:00')]) {
    const { von, bis, grund } = entry
    assert.deepEqual(toBlockedPeriodInput(toBlockedPeriodForm(entry)), { von, bis, grund })
  }
  assert.deepEqual(toBlockedPeriodForm(wholeDays), { ...form, reason: 'Werkstatt' })
})

test('F19: what is missing is said', () => {
  assert.equal(findBlockedPeriodError(form), null)
  assert.equal(findBlockedPeriodError({ ...form, dateTo: form.dateFrom }), null)
  const errors: Array<[Partial<BlockedPeriodForm>, RegExp]> = [
    [{ dateFrom: '' }, /von wann bis wann/],
    [{ dateTo: '' }, /von wann bis wann/],
    [{ isWholeDay: false, timeFrom: '09:00' }, /Uhrzeiten/],
    [{ dateTo: '2027-01-10' }, /nach dem Beginn/],
    [{ dateTo: form.dateFrom, isWholeDay: false, timeFrom: '09:00', timeTo: '09:00' }, /nach dem Beginn/],
    [{ reason: ' ' }, /warum/],
  ]
  for (const [changes, message] of errors) assert.match(findBlockedPeriodError({ ...form, ...changes }) ?? '', message)
  assert.match(findBlockedPeriodError(createBlockedPeriodForm('2027-01-11')) ?? '', /warum/)
})

test('F19: a period reads like a person would say it', () => {
  assert.equal(formatBlockedPeriod(wholeDays), 'Mo., 11.01.2027 bis Mi., 13.01.2027, ganztägig')
  assert.equal(formatBlockedPeriod(block(3, '2027-01-11T00:00', '2027-01-12T00:00')), 'Mo., 11.01.2027, ganztägig')
  assert.equal(formatBlockedPeriod(withTimes), 'Mo., 11.01.2027, 09:00 Uhr bis Mi., 13.01.2027, 12:00 Uhr')
  assert.equal(formatBlockedPeriod(block(3, '2027-01-11T09:00', '2027-01-11T12:00')), 'Mo., 11.01.2027, 09:00 bis 12:00 Uhr')
})

test('F19: what is over comes last', () => {
  const now = new Date(2027, 0, 14, 0, 0)
  assert.equal(isBlockOver(wholeDays, now), true)
  assert.equal(isBlockOver(wholeDays, new Date(2027, 0, 13, 23, 59)), false)
  const [older, later, next] = [block(5, '2027-01-02T00:00', '2027-01-03T00:00'), block(6, '2027-03-01T00:00', '2027-03-02T00:00'), block(7, '2027-02-01T00:00', '2027-02-02T00:00')]
  assert.deepEqual(sortBlockedPeriods([older, later, wholeDays, next], now).map(({ id }) => id), [7, 6, 1, 5])
})

test('F19: a vehicle is marked for the time of the ride', () => {
  const at = (from: string, to: string) => describeAvailability([withTimes], 1, { from: `${from}:00`, to: `${to}:00` })
  assert.equal(at('2027-01-12T09:00', '2027-01-12T11:00'), 'gesperrt')
  assert.equal(at('2027-01-11T08:00', '2027-01-11T10:00'), 'zeitweise gesperrt')
  // Half-open: right before and right after it the vehicle is free.
  assert.equal(at('2027-01-11T08:00', '2027-01-11T09:00'), '')
  assert.equal(at('2027-01-13T12:00', '2027-01-13T13:00'), '')
  assert.equal(describeAvailability([withTimes], 2, { from: '2027-01-12T09:00:00', to: '2027-01-12T11:00:00' }), '')
  assert.deepEqual(findBlocks([wholeDays], null, { from: '2027-01-12T09:00:00', to: '2027-01-12T11:00:00' }), [])
})

test('F19: without a time the whole day counts', () => {
  assert.deepEqual(toPeriod('2027-01-31', '', '', ''), { from: '2027-01-31T00:00:00', to: '2027-02-01T00:00:00' })
  assert.deepEqual(toPeriod('2027-01-11', '09:00', '2027-01-12', '17:00'), { from: '2027-01-11T09:00:00', to: '2027-01-12T17:00:00' })
  assert.equal(toPeriod('', '09:00', '', ''), null)
  assert.equal(describeAvailability([wholeDays], 1, toPeriod('2027-01-13', '', '', '')), 'gesperrt')
  assert.equal(describeAvailability([wholeDays], 1, null), '')
})

test('F19: a ride needs its vehicle until its planned end', () => {
  const date = new Date(2027, 0, 13)
  assert.deepEqual(getPeriodOfRide({ type: 'standard', date, time: '23:30', plannedEnd: '2027-01-14T00:30:00' }), { from: '2027-01-13T23:30:00', to: '2027-01-14T00:30:00' })
  assert.equal(getPeriodOfRide({ type: 'standard', date, time: '', plannedEnd: null }), null)
  assert.deepEqual(getPeriodOfRide({ type: 'rental', date, dateBis: new Date(2027, 0, 15), time: '09:00-17:00' }), { from: '2027-01-13T09:00:00', to: '2027-01-15T17:00:00' })
  assert.deepEqual(getPeriodOfRide({ type: 'rental', date, dateBis: null, time: '09:00-17:00' }), { from: '2027-01-13T09:00:00', to: '2027-01-13T17:00:00' })
})

test('F19: the calendar names each blocked vehicle of a day', () => {
  const short = block(3, '2027-01-12T09:00', '2027-01-12T12:00', 2)
  const timesOn = (day: number) => getBlocksOfDay([withTimes, short], [vehicle(1), vehicle(2)], new Date(2027, 0, day)).map((entry) => `${entry.vehicle.bezeichnung} ${entry.time}`)
  assert.deepEqual(timesOn(10), [])
  assert.deepEqual(timesOn(11), ['Testbus 1 ab 09:00 Uhr'])
  assert.deepEqual(timesOn(12), ['Testbus 1 ganztägig', 'Testbus 2 09:00 bis 12:00 Uhr'])
  assert.deepEqual(timesOn(13), ['Testbus 1 bis 12:00 Uhr'])
  // The administration gets the periods of all initiatives, but sees the vehicles of one.
  assert.deepEqual(getBlocksOfDay([withTimes], [vehicle(2)], new Date(2027, 0, 12)), [])
})
