import assert from 'node:assert/strict'
import test from 'node:test'
import type { Fahrzeug } from '../../types/Fahrzeug'
import {
  createRentalRequestForm, describePeriods, endOf, findFormError, findOccupancyOfDays, findTakenPeriods, formatMoment,
  formatPeriod, rentableVehicles, startOf, toRentalPeriod, toRentalRequestInput, withDateFrom, type RentalRequestForm,
} from './utils.ts'

const now = new Date(2027, 0, 4, 12, 0)
const form: RentalRequestForm = {
  vehicleId: '7', dateFrom: '2027-01-12', timeFrom: '09:00', dateTo: '2027-01-12', timeTo: '17:00', purpose: ' Vereinsausflug ',
  persons: '8', renter: 'Testverein', responsible: '', phone: '0170 0000000', remarks: ' ',
}

test('the form starts with the selected day and the own data', () => {
  const person = { vorname: 'Erika', nachname: 'Beispiel', telefonnummer: '0170 0000000' }
  const start = createRentalRequestForm(new Date(2027, 0, 12), now, person)
  assert.deepEqual([start.dateFrom, start.dateTo, start.renter, start.phone], ['2027-01-12', '2027-01-12', 'Erika Beispiel', '0170 0000000'])
  assert.equal(createRentalRequestForm(now, now, null).dateFrom, '2027-01-04')
  // A day that is over is no proposal.
  assert.equal(createRentalRequestForm(new Date(2027, 0, 3), now, null).dateFrom, '')
})

test('the last day follows the first one', () => {
  assert.equal(withDateFrom(form, '2027-01-14').dateTo, '2027-01-14')
  assert.equal(withDateFrom(form, '2027-01-10').dateTo, '2027-01-10')
  assert.equal(withDateFrom({ ...form, dateTo: '' }, '2027-01-10').dateTo, '2027-01-10')
  // A longer rental keeps its last day.
  assert.equal(withDateFrom({ ...form, dateTo: '2027-01-15' }, '2027-01-13').dateTo, '2027-01-15')
})

test('what is missing is said', () => {
  assert.equal(findFormError(form, now), null)
  const errors: Array<[Partial<RentalRequestForm>, RegExp]> = [
    [{ vehicleId: '' }, /Fahrzeug aus/],
    [{ timeFrom: '' }, /abholen/],
    [{ dateTo: '' }, /zurückbringst/],
    [{ timeTo: '09:00' }, /nach dem Beginn/],
    [{ dateFrom: '2027-01-04', timeFrom: '12:00' }, /Zukunft/],
    [{ dateTo: '2029-01-05' }, /zwei Jahre/],
    [{ purpose: ' ' }, /wofür/],
    [{ persons: '' }, /wie viele Personen/],
    [{ persons: '0' }, /wie viele Personen/],
    [{ persons: '2.5' }, /wie viele Personen/],
    [{ persons: '101' }, /wie viele Personen/],
    [{ renter: '' }, /Namen des Vereins/],
    [{ phone: 'unbekannt' }, /Telefonnummer/],
  ]
  for (const [change, expected] of errors) assert.match(findFormError({ ...form, ...change }, now) ?? '', expected)
  assert.equal(findFormError({ ...form, dateFrom: '2027-01-04', timeFrom: '12:05' }, now), null)
})

test('the request is sent without empty entries', () => {
  assert.deepEqual(toRentalRequestInput(form), {
    fahrzeugId: 7, von: '2027-01-12T09:00:00', bis: '2027-01-12T17:00:00', zweck: 'Vereinsausflug', personenzahl: 8,
    mieter: 'Testverein', ansprechperson: null, telefon: '0170 0000000', bemerkung: null,
  })
})

test('the vehicle is taken only while it is needed', () => {
  const occupancy = [
    { fahrzeugId: 7, von: '2027-01-14T22:00:00', bis: '2027-01-15T01:00:00' },
    { fahrzeugId: 7, von: '2027-01-12T08:00:00', bis: '2027-01-12T09:00:00' },
    { fahrzeugId: 7, von: '2027-01-12T08:00:00', bis: '2027-01-12T09:00:00' },
    { fahrzeugId: 8, von: '2027-01-12T10:00:00', bis: '2027-01-12T12:00:00' },
  ]
  const starts = (periods: Array<{ von: string }>) => periods.map(({ von }) => von.slice(0, 13))
  const taken = (change: Partial<RentalRequestForm>, vehicleId = '7') => starts(findTakenPeriods(vehicleId, { ...form, ...change }, occupancy))

  // One rental may start when the ride ends, and end when the next one starts.
  assert.deepEqual(taken({}), [])
  assert.deepEqual(taken({ timeFrom: '07:00', timeTo: '08:00' }), [])
  assert.deepEqual(taken({ dateTo: '2027-01-14', timeTo: '22:00' }), [])
  assert.deepEqual(taken({ timeFrom: '08:55' }), ['2027-01-12T08'])
  // In order, and the same time only once.
  assert.deepEqual(taken({ timeFrom: '07:00', dateTo: '2027-01-15' }), ['2027-01-12T08', '2027-01-14T22'])
  assert.deepEqual(taken({}, '8'), ['2027-01-12T10'])
  // As long as something is missing, there is nothing to refuse.
  assert.deepEqual(taken({ timeFrom: '07:00', timeTo: '' }), [])
  assert.deepEqual(taken({ timeFrom: '07:00' }, ''), [])

  // To choose the times, all of the day is of interest.
  const ofDays = (change: Partial<RentalRequestForm>) => starts(findOccupancyOfDays('7', { ...form, timeFrom: '', timeTo: '', ...change }, occupancy))
  assert.deepEqual(ofDays({}), ['2027-01-12T08'])
  assert.deepEqual(ofDays({ dateFrom: '2027-01-13', dateTo: '2027-01-13' }), [])
  assert.deepEqual(ofDays({ dateFrom: '2027-01-15', dateTo: '2027-01-15' }), ['2027-01-14T22'])
  assert.deepEqual(ofDays({ dateTo: '' }), [])
})

test('the taken times are named', () => {
  const periods = [12, 13, 14, 15].map((day) => ({ fahrzeugId: 7, von: `2027-01-${day}T08:00:00`, bis: `2027-01-${day}T09:00:00` }))
  assert.equal(describePeriods(periods.slice(0, 2)), 'Di., 12.01.2027, 08:00 bis 09:00 Uhr; Mi., 13.01.2027, 08:00 bis 09:00 Uhr')
  assert.match(describePeriods(periods), /14\.01\.2027, 08:00 bis 09:00 Uhr und zu weiteren Zeiten$/)
})

test('the disposition starts with the period of the request', () => {
  const period = toRentalPeriod('2027-01-12T09:00:00', '2027-01-13T17:30:00')
  assert.deepEqual(period, { dateFrom: '2027-01-12', timeFrom: '09:00', dateTo: '2027-01-13', timeTo: '17:30' })
  assert.deepEqual([startOf(period), endOf(period)], ['2027-01-12T09:00:00', '2027-01-13T17:30:00'])
})

test('periods and moments are readable', () => {
  assert.equal(formatPeriod('2027-01-12T09:00:00', '2027-01-12T17:00:00'), 'Di., 12.01.2027, 09:00 bis 17:00 Uhr')
  assert.equal(formatPeriod('2027-01-12T18:00:00', '2027-01-13T10:00:00'), 'Di., 12.01.2027, 18:00 Uhr bis Mi., 13.01.2027, 10:00 Uhr')
  assert.equal(formatMoment('2027-01-11T23:30:00Z'), '12.01.2027')
})

test('only vehicles in service can be asked for', () => {
  assert.deepEqual(rentableVehicles([{ id: 1, aktiv: true }, { id: 2, aktiv: false }] as Fahrzeug[]).map(({ id }) => id), [1])
})
