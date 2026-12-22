import assert from 'node:assert/strict'
import test from 'node:test'
import type { Fahrzeug } from '../../types/Fahrzeug'
import {
  createRentalRequestForm, describeTakenDays, findFormError, findTakenDays, formatMoment, formatPeriod, rentableVehicles,
  toRentalRequestInput, withDateFrom, type RentalRequestForm,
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

test('a day is taken as a whole', () => {
  const occupancy = [
    { fahrzeugId: 7, von: '2027-01-13T08:00:00', bis: '2027-01-13T09:00:00' },
    { fahrzeugId: 7, von: '2027-01-14T22:00:00', bis: '2027-01-15T01:00:00' },
    { fahrzeugId: 7, von: '2027-01-16T10:00:00', bis: '2027-01-17T00:00:00' },
    { fahrzeugId: 8, von: '2027-01-12T10:00:00', bis: '2027-01-12T12:00:00' },
  ]
  const taken = (change: Partial<RentalRequestForm>) => findTakenDays({ ...form, ...change }, occupancy, now)

  // Another vehicle is taken on that day.
  assert.deepEqual(taken({}), [])
  assert.deepEqual(taken({ dateFrom: '2027-01-13', dateTo: '2027-01-13', timeFrom: '14:00' }), ['2027-01-13'])
  assert.deepEqual(taken({ dateTo: '2027-01-17' }), ['2027-01-13', '2027-01-14', '2027-01-15', '2027-01-16'])
  // Until midnight is not yet the next day.
  assert.deepEqual(taken({ dateTo: '2027-01-13', timeTo: '00:00' }), [])
  assert.deepEqual(taken({ dateFrom: '2027-01-17', dateTo: '2027-01-17' }), [])
  // As long as something is missing or cannot be right, there is nothing to say.
  assert.deepEqual(taken({ vehicleId: '' }), [])
  assert.deepEqual(taken({ dateFrom: '' }), [])
  assert.deepEqual(taken({ dateFrom: '2027-01-13', dateTo: '9999-12-31' }), [])
  // Also before the times are chosen, and on the days the clocks change.
  assert.deepEqual(taken({ dateFrom: '2027-01-13', dateTo: '2027-01-13', timeFrom: '', timeTo: '' }), ['2027-01-13'])
  assert.deepEqual(findTakenDays({ ...form, dateFrom: '2027-03-27', dateTo: '2027-03-29' }, [{ fahrzeugId: 7, von: '2027-03-28T10:00:00', bis: '2027-03-29T08:00:00' }], now), ['2027-03-28', '2027-03-29'])
})

test('the taken days are named', () => {
  assert.match(describeTakenDays(['2027-01-12']), /am 12\.01\.2027 schon belegt/)
  assert.match(describeTakenDays(['2027-01-12', '2027-01-13']), /am 12\.01\.2027 und am 13\.01\.2027 schon/)
  assert.match(describeTakenDays(['2027-01-12', '2027-01-13', '2027-01-14', '2027-01-15']), /12\.01\.2027, 13\.01\.2027, 14\.01\.2027 und an weiteren Tagen/)
})

test('periods and moments are readable', () => {
  assert.equal(formatPeriod('2027-01-12T09:00:00', '2027-01-12T17:00:00'), 'Di., 12.01.2027, 09:00 bis 17:00 Uhr')
  assert.equal(formatPeriod('2027-01-12T18:00:00', '2027-01-13T10:00:00'), 'Di., 12.01.2027, 18:00 Uhr bis Mi., 13.01.2027, 10:00 Uhr')
  assert.equal(formatMoment('2027-01-11T23:30:00Z'), '12.01.2027')
})

test('only vehicles in service can be asked for', () => {
  assert.deepEqual(rentableVehicles([{ id: 1, aktiv: true }, { id: 2, aktiv: false }] as Fahrzeug[]).map(({ id }) => id), [1])
})
