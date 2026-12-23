import assert from 'node:assert/strict'
import test from 'node:test'
import type { DutyTime } from '../../types/DutyTime'
import { findDutyTimeFormError, formatDutyTime, isOnDuty, summarizeDutyTimes } from './utils.ts'

const time = (wochentag: number, von: string, bis: string): DutyTime => ({ id: wochentag, wochentag, von: `${von}:00`, bis: `${bis}:00` })

test('the form needs a day, a start and a later end', () => {
  const complete = { wochentage: [2], von: '08:00', bis: '12:00' }
  assert.equal(findDutyTimeFormError(complete), null)
  assert.equal(findDutyTimeFormError({ ...complete, wochentage: [] }), 'Bitte wähle mindestens einen Wochentag aus.')
  assert.equal(findDutyTimeFormError({ ...complete, von: '' }), 'Bitte gib an, wann die Dienstzeit beginnt.')
  assert.equal(findDutyTimeFormError({ ...complete, bis: '' }), 'Bitte gib an, wann die Dienstzeit endet.')
  assert.equal(findDutyTimeFormError({ ...complete, bis: '08:00' }), 'Das Ende muss nach dem Beginn liegen.')
})

test('a duty time is named with its day', () => {
  assert.equal(formatDutyTime(time(2, '08:00', '12:30')), 'Dienstag, 08:00 bis 12:30 Uhr')
  assert.equal(formatDutyTime(time(7, '09:05', '10:00')), 'Sonntag, 09:05 bis 10:00 Uhr')
})

test('days with the same time share a line', () => {
  assert.deepEqual(summarizeDutyTimes([]), [])
  assert.deepEqual(summarizeDutyTimes([time(1, '08:00', '12:00'), time(1, '13:00', '17:00'), time(2, '08:00', '12:00'), time(4, '08:00', '12:00')]), [
    { days: 'Mo., Di., Do.', period: '08:00–12:00 Uhr' },
    { days: 'Mo.', period: '13:00–17:00 Uhr' },
  ])
  assert.deepEqual(summarizeDutyTimes([1, 2, 3, 4, 5].map((day) => time(day, '08:00', '12:00'))), [{ days: 'Mo. bis Fr.', period: '08:00–12:00 Uhr' }])
  // Two days are no row.
  assert.deepEqual(summarizeDutyTimes([6, 7].map((day) => time(day, '08:00', '12:00'))), [{ days: 'Sa., So.', period: '08:00–12:00 Uhr' }])
})

test('somebody is on duty on a day or at a time of it', () => {
  const times = [time(2, '08:00', '12:00'), time(2, '13:00', '17:00')]
  assert.equal(isOnDuty(times, 2, ''), true)
  assert.equal(isOnDuty(times, 3, ''), false)
  // From the start until the end, but not at the end.
  assert.deepEqual(['07:55', '08:00', '11:55', '12:00', '12:30', '13:00'].map((clock) => isOnDuty(times, 2, clock)), [false, true, true, false, false, true])
  assert.equal(isOnDuty(times, 3, '09:00'), false)
})
