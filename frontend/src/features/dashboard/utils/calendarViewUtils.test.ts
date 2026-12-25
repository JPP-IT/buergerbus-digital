import assert from 'node:assert/strict'
import { test } from 'node:test'

import { buildCalendarDays, formatCalendarDayLabel, getVisiblePeriod } from './calendarViewUtils.ts'
import { addMonths, toDateKey } from './dateUtils.ts'

// F10: the calendar asks the server only for the days it shows.
const day = (key: string) => new Date(`${key}T00:00:00`)
const period = (view: Parameters<typeof getVisiblePeriod>[0], month: string, selected = month) =>
  getVisiblePeriod(view, day(month), day(selected))

test('the month has only the weeks its own days are in, filled up with the days of its neighbours', () => {
  const weeks = (month: string) => buildCalendarDays('Monat', day(month), day(month)).length / 7
  assert.deepEqual(period('Monat', '2026-12-01'), { from: '2026-11-30', to: '2027-01-03' })
  assert.equal(weeks('2026-12-01'), 5)
  // February 2027 goes from a Monday to a Sunday.
  assert.deepEqual(period('Monat', '2027-02-01'), { from: '2027-02-01', to: '2027-02-28' })
  assert.equal(weeks('2027-02-01'), 4)
  // August 2027 begins on a Sunday.
  assert.deepEqual(period('Monat', '2027-08-01'), { from: '2027-07-26', to: '2027-09-05' })
  assert.equal(weeks('2027-08-01'), 6)
})

test('a month never leaves out one of its own days, also when the clocks change', () => {
  for (let index = 0; index < 48; index += 1) {
    const month = new Date(2027, index, 1)
    const days = buildCalendarDays('Monat', month, month)
    const own = days.filter(({ isCurrentMonth }) => isCurrentMonth)
    assert.equal(own.length, new Date(2027, index + 1, 0).getDate(), toDateKey(month))
    assert.equal(days.length % 7, 0)
    assert.equal(days[0].date.getDay(), 1)
    // No week belongs to a neighbour alone.
    assert.ok(days.slice(0, 7).some(({ isCurrentMonth }) => isCurrentMonth))
    assert.ok(days.slice(-7).some(({ isCurrentMonth }) => isCurrentMonth), toDateKey(month))
  }
})

test('the week goes from Monday to Sunday, also over the end of the year and when the clocks change', () => {
  assert.deepEqual(period('Woche', '2026-12-01', '2027-01-01'), { from: '2026-12-28', to: '2027-01-03' })
  assert.deepEqual(period('Woche', '2027-03-01', '2027-03-28'), { from: '2027-03-22', to: '2027-03-28' })
  assert.deepEqual(period('Woche', '2027-10-01', '2027-10-31'), { from: '2027-10-25', to: '2027-10-31' })
})

test('the day asks for itself, whatever month was shown before', () => {
  assert.deepEqual(period('Tag', '2026-12-01', '2027-01-02'), { from: '2027-01-02', to: '2027-01-02' })
})

test('a month after its last day comes the last day of the next month', () => {
  const later = (from: string, amount: number) => toDateKey(addMonths(day(from), amount))
  assert.equal(later('2027-01-31', 1), '2027-02-28')
  assert.equal(later('2028-01-31', 1), '2028-02-29')
  assert.equal(later('2027-03-31', -1), '2027-02-28')
  assert.equal(later('2027-01-15', -1), '2026-12-15')
  assert.equal(later('2026-12-31', 2), '2027-02-28')
})

test('the name of a day says when its rides are not known yet', () => {
  const name = (count: number | null, rides?: string[]) => formatCalendarDayLabel(day('2026-12-15'), count, rides)
  assert.equal(name(0), 'Dienstag, 15. Dezember 2026, keine Fahrten')
  assert.equal(name(1, ['09:00 – 10:00 Uhr Arztfahrt']), 'Dienstag, 15. Dezember 2026, 1 Fahrt: 09:00 – 10:00 Uhr Arztfahrt')
  assert.equal(name(null), 'Dienstag, 15. Dezember 2026, noch nicht geladen')
})

test('the name of a day ends with the absent drivers and the blocked vehicles', () => {
  const name = (blocked: string[], absent: string) => formatCalendarDayLabel(day('2026-12-15'), 0, [], blocked, absent)
  const [vehicle, driver] = ['Bürgerbus 1 (ganztägig)', 'Erika Beispiel']
  assert.equal(name([vehicle], ''), 'Dienstag, 15. Dezember 2026, keine Fahrten. Gesperrt: Bürgerbus 1 (ganztägig)')
  assert.equal(name([], driver), 'Dienstag, 15. Dezember 2026, keine Fahrten, abwesend: Erika Beispiel')
  assert.equal(name([vehicle], driver), 'Dienstag, 15. Dezember 2026, keine Fahrten, abwesend: Erika Beispiel. Gesperrt: Bürgerbus 1 (ganztägig)')
})
