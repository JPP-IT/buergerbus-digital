import assert from 'node:assert/strict'
import test from 'node:test'
import type { Absence } from '../../types/Absence'
import { mergeEntry } from '../../utils/mergeFields.ts'
import { absenceFields, emptyAbsenceForm, findAbsenceFormError, formatAbsencePeriod, isCurrent, toAbsenceForm, toAbsenceInput, type AbsenceForm } from './utils.ts'

const now = new Date(2027, 0, 4, 12, 0)
const holiday: AbsenceForm = { ...emptyAbsenceForm, kind: 'Urlaub', dateFrom: '2027-01-12', dateTo: '2027-01-15' }
const appointment: AbsenceForm = { kind: 'Sonstiges', dateFrom: '2027-01-12', timeFrom: '09:00', dateTo: '2027-01-12', timeTo: '11:30' }

const absence = (von: string, bis: string): Absence => ({ id: 1, fahrerId: 7, von, bis, art: 'Urlaub', version: 'Stand 1' })

test('without times the days are whole, and the last one ends at midnight of the next', () => {
  assert.deepEqual(toAbsenceInput(holiday), { von: '2027-01-12T00:00:00', bis: '2027-01-16T00:00:00', art: 'Urlaub' })
  assert.deepEqual(toAbsenceInput({ ...holiday, dateFrom: '2027-12-31', dateTo: '2027-12-31' }), { von: '2027-12-31T00:00:00', bis: '2028-01-01T00:00:00', art: 'Urlaub' })
  // Days on which the clock changes have 23 or 25 hours.
  for (const [day, next] of [['2027-03-28', '2027-03-29'], ['2027-10-31', '2027-11-01']]) {
    assert.equal(toAbsenceInput({ ...holiday, dateFrom: day, dateTo: day }).bis, `${next}T00:00:00`)
  }
})

test('times are sent as entered, also only one of them', () => {
  assert.deepEqual(toAbsenceInput(appointment), { von: '2027-01-12T09:00:00', bis: '2027-01-12T11:30:00', art: 'Sonstiges' })
  assert.deepEqual(toAbsenceInput({ ...appointment, timeTo: '' }), { von: '2027-01-12T09:00:00', bis: '2027-01-13T00:00:00', art: 'Sonstiges' })
  assert.deepEqual(toAbsenceInput({ ...appointment, timeFrom: '' }), { von: '2027-01-12T00:00:00', bis: '2027-01-12T11:30:00', art: 'Sonstiges' })
})

test('the form shows what was entered', () => {
  for (const form of [holiday, appointment, { ...appointment, timeTo: '' }, { ...appointment, timeFrom: '' }, { ...holiday, dateFrom: '2027-03-28', dateTo: '2027-03-28' }]) {
    assert.deepEqual(toAbsenceForm({ ...absence('', ''), ...toAbsenceInput(form) }), form)
  }
})

test('what is missing is said', () => {
  assert.equal(findAbsenceFormError(holiday, now), null)
  assert.equal(findAbsenceFormError(appointment, now), null)
  assert.equal(findAbsenceFormError({ ...appointment, timeTo: '' }, now), null)
  assert.equal(findAbsenceFormError({ ...appointment, timeFrom: '' }, now), null)
  const errors: Array<[AbsenceForm, RegExp]> = [
    [emptyAbsenceForm, /Art aus/],
    [{ ...holiday, dateFrom: '' }, /beginnt/],
    [{ ...holiday, dateTo: '' }, /endet/],
    [{ ...holiday, dateTo: '2027-01-11' }, /nach dem Beginn/],
    [{ ...appointment, timeTo: '09:00' }, /nach dem Beginn/],
    [{ ...holiday, dateFrom: '2027-01-02', dateTo: '2027-01-03' }, /vorbei/],
    [{ ...holiday, dateTo: '2029-01-05' }, /zwei Jahre/],
    [{ ...holiday, dateFrom: '1927-01-12' }, /zwei Jahre/],
  ]
  for (const [form, expected] of errors) assert.match(findAbsenceFormError(form, now) ?? '', expected)
  // Who is back earlier deletes the entry.
  const past = { ...holiday, dateFrom: '2027-01-02', dateTo: '2027-01-03' }
  assert.equal(findAbsenceFormError(past, now), 'Der Zeitraum ist schon vorbei.')
  assert.equal(findAbsenceFormError(past, now, true), 'Der Zeitraum ist schon vorbei. Ist die Abwesenheit früher zu Ende, lösche sie.')
  // Somebody who is ill since yesterday, and only for today.
  assert.equal(findAbsenceFormError({ ...holiday, dateFrom: '2027-01-03', dateTo: '2027-01-04' }, now), null)
})

test('the period names the last day and the times that were entered', () => {
  assert.equal(formatAbsencePeriod(toAbsenceInput(holiday)), 'Di., 12.01.2027 bis Fr., 15.01.2027')
  assert.equal(formatAbsencePeriod(toAbsenceInput({ ...holiday, dateTo: '2027-01-12' })), 'Di., 12.01.2027')
  assert.equal(formatAbsencePeriod(toAbsenceInput(appointment)), 'Di., 12.01.2027, 09:00 bis 11:30 Uhr')
  assert.equal(formatAbsencePeriod(toAbsenceInput({ ...appointment, timeTo: '' })), 'Di., 12.01.2027, ab 09:00 Uhr')
  assert.equal(formatAbsencePeriod(toAbsenceInput({ ...appointment, timeFrom: '' })), 'Di., 12.01.2027, bis 11:30 Uhr')
  assert.equal(formatAbsencePeriod(toAbsenceInput({ ...holiday, timeFrom: '14:00' })), 'Di., 12.01.2027, 14:00 Uhr bis Fr., 15.01.2027')
  assert.equal(formatAbsencePeriod(toAbsenceInput({ ...holiday, timeTo: '12:00' })), 'Di., 12.01.2027 bis Fr., 15.01.2027, 12:00 Uhr')
})

test('an absence is current until its end', () => {
  assert.equal(isCurrent(absence('2027-01-04T12:00:00', '2027-01-05T00:00:00'), now), true)
  assert.equal(isCurrent(absence('2027-01-04T00:00:00', '2027-01-04T12:00:00'), now), false)
  assert.equal(isCurrent(absence('2027-01-05T00:00:00', '2027-01-06T00:00:00'), now), false)
})

// F13: somebody else has saved the absence while it was open in the form.
test('a day and its time are taken over together, and named together', () => {
  const longer = { ...holiday, dateTo: '2027-01-18', timeTo: '12:00' }
  assert.deepEqual(mergeEntry(absenceFields, holiday, { ...holiday, kind: 'Krank' }, longer),
    { form: { ...longer, kind: 'Krank' }, hasOwnChanges: true, takenOver: ['Ende'], changedByBoth: [] })
  assert.deepEqual(mergeEntry(absenceFields, holiday, { ...holiday, dateTo: '2027-01-14' }, { ...longer, dateFrom: '2027-01-11' }),
    { form: { ...holiday, dateFrom: '2027-01-11', dateTo: '2027-01-14' }, hasOwnChanges: true, takenOver: ['Beginn'], changedByBoth: ['Ende: Mo., 18.01.2027, 12:00 Uhr'] })
  assert.deepEqual(mergeEntry(absenceFields, holiday, { ...holiday, dateFrom: '2027-01-13' }, { ...holiday, dateFrom: '2027-01-14' }).changedByBoth, ['Beginn: Do., 14.01.2027'])
})

test('midnight is the same as no time', () => {
  const midnight = { ...holiday, timeFrom: '00:00', dateTo: '2027-01-16', timeTo: '00:00' }
  assert.deepEqual(mergeEntry(absenceFields, holiday, midnight, { ...holiday, kind: 'Krank' }),
    { form: { ...holiday, kind: 'Krank' }, hasOwnChanges: false, takenOver: ['Art'], changedByBoth: [] })
})
