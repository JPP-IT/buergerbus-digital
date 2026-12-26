import assert from 'node:assert/strict'
import test from 'node:test'

// A device somewhere else shows the same times. The module is loaded after that, because it takes over the time zone.
process.env.TZ = 'America/New_York'
const { endOfDay, formatMoment, formatMomentDay, fromClockInput, startOfDay, toClockInput } = await import('./berlinTime.ts')

test('a moment from the server is shown on the clock in Berlin', () => {
  assert.equal(formatMoment('2027-01-15T08:00:00Z'), '15.1.2027, 09:00:00')
  assert.equal(formatMoment('2027-07-01T08:00:00Z'), '1.7.2027, 10:00:00')
  assert.equal(formatMoment(new Date('2027-07-01T08:00:00Z'), { dateStyle: 'medium', timeStyle: 'short' }), '01.07.2027, 10:00')
})

test('shortly before midnight in UTC it is already the next day', () => {
  assert.equal(formatMomentDay('2027-01-11T23:30:00Z'), '12.01.2027')
  assert.equal(formatMomentDay('2027-07-01T22:00:00Z'), '02.07.2027')
  assert.equal(formatMomentDay('2027-07-01T21:59:59Z'), '01.07.2027')
})

test('a moment that is opened and saved unchanged stays the same', () => {
  for (const moment of ['2027-01-15T08:00:00.000Z', '2027-07-01T08:00:00.000Z', '2027-03-28T01:00:00.000Z', '2027-12-31T23:30:00.000Z']) {
    assert.equal(fromClockInput(toClockInput(moment)), moment)
  }
  assert.equal(toClockInput('2027-07-01T08:00:00Z'), '2027-07-01T10:00')
})

test('the change of the clock moves nothing by more than it has to', () => {
  // 02:30 on 28 March 2027 does not exist, 02:30 on 31 October 2027 exists twice.
  assert.equal(fromClockInput('2027-03-28T02:30'), '2027-03-28T01:30:00.000Z')
  assert.equal(fromClockInput('2027-10-31T02:30'), '2027-10-31T01:30:00.000Z')
})

test('as long as the field shows the saved moment, that one stays exactly as it is', () => {
  // The first 02:30 of the night in which the clocks go back, with its seconds.
  const saved = '2027-10-31T00:30:20.123Z'
  assert.equal(toClockInput(saved), '2027-10-31T02:30')
  assert.equal(fromClockInput('2027-10-31T02:30', saved), saved)
  assert.equal(fromClockInput('2027-10-31T02:31', saved), '2027-10-31T01:31:00.000Z')
  assert.equal(fromClockInput('', saved), '')
})

test('an incomplete entry is no moment', () => {
  assert.equal(fromClockInput(''), '')
  assert.equal(toClockInput(''), '')
  // A year typed with two digits. An input shows only years of four digits.
  assert.match(toClockInput('0027-07-01T08:00:00Z'), /^0027-07-01T/)
})

test('a day lasts from midnight to midnight in Berlin', () => {
  assert.deepEqual([startOfDay('2027-01-15'), endOfDay('2027-01-15')], ['2027-01-14T23:00:00.000Z', '2027-01-15T22:59:59.999Z'])
  assert.deepEqual([startOfDay('2027-07-01'), endOfDay('2027-07-01')], ['2027-06-30T22:00:00.000Z', '2027-07-01T21:59:59.999Z'])
  assert.deepEqual([startOfDay('2027-03-28'), endOfDay('2027-03-28')], ['2027-03-27T23:00:00.000Z', '2027-03-28T21:59:59.999Z'])
  assert.deepEqual([startOfDay('2027-10-31'), endOfDay('2027-10-31')], ['2027-10-30T22:00:00.000Z', '2027-10-31T22:59:59.999Z'])
})
