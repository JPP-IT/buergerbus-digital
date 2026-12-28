import {
  createEmptySeriesForm,
  describeSeriesDeletion,
  describeSeriesResult,
  describeSeriesRule,
  getSeriesDates,
  isDeletedWith,
  isoWeekdayOf,
  toSeriesRuleDto,
  validateSeriesRule,
  type SeriesRuleDto,
} from './rideSeries.ts'

function assertEqual(actual: unknown, expected: unknown, label: string) {
  if (JSON.stringify(actual) !== JSON.stringify(expected)) {
    throw new Error(`${label}: expected ${JSON.stringify(expected)}, received ${JSON.stringify(actual)}`)
  }
}

function assertIncludes(actual: string | null, expected: string, label: string) {
  if (!actual?.includes(expected)) {
    throw new Error(`${label}: expected "${expected}" in ${JSON.stringify(actual)}`)
  }
}

const monday = '2027-01-04'
const rule = (changes: Partial<SeriesRuleDto>): SeriesRuleDto => ({ regel: 'Woechentlich', intervall: 1, ...changes })

// The same dates as the server, see RideSeriesTests.
assertEqual(getSeriesDates(rule({ anzahl: 4 }), monday), ['2027-01-04', '2027-01-11', '2027-01-18', '2027-01-25'], 'wöchentlich am Tag des ersten Termins')
assertEqual(getSeriesDates(rule({ wochentage: [4, 1], ende: '2027-01-14' }), '2027-01-06'), ['2027-01-07', '2027-01-11', '2027-01-14'], 'mehrere Wochentage bis zum Enddatum, ohne den Tag davor')
assertEqual(getSeriesDates(rule({ intervall: 2, wochentage: [1, 5], anzahl: 4 }), monday), ['2027-01-04', '2027-01-08', '2027-01-18', '2027-01-22'], 'jede zweite Woche')
assertEqual(getSeriesDates(rule({ regel: 'Taeglich', anzahl: 3 }), monday), ['2027-01-04', '2027-01-05', '2027-01-06'], 'täglich')
assertEqual(getSeriesDates(rule({ regel: 'Taeglich', intervall: 3, ende: '2027-01-12' }), monday), ['2027-01-04', '2027-01-07', '2027-01-10'], 'alle drei Tage')
assertEqual(getSeriesDates(rule({ regel: 'Monatlich', anzahl: 4 }), '2027-01-31'), ['2027-01-31', '2027-02-28', '2027-03-31', '2027-04-30'], 'der 31. bleibt der 31.')
assertEqual(getSeriesDates(rule({ regel: 'Monatlich', intervall: 3, ende: '2027-06-30' }), '2027-01-31'), ['2027-01-31', '2027-04-30'], 'jedes Quartal')
assertEqual(getSeriesDates(rule({ regel: 'Taeglich', anzahl: 3 }), '2027-03-27'), ['2027-03-27', '2027-03-28', '2027-03-29'], 'über die Zeitumstellung')
assertEqual(isoWeekdayOf('2027-01-10'), 7, 'Sonntag')

// The refusals of the server, before the form is sent.
assertEqual(validateSeriesRule(rule({ anzahl: 4 }), monday), null, 'gültige Regel')
assertIncludes(validateSeriesRule(rule({ intervall: 0, anzahl: 5 }), monday), 'zwischen 1 und 99', 'Abstand 0')
assertIncludes(validateSeriesRule(rule({ intervall: Number.NaN, anzahl: 5 }), monday), 'zwischen 1 und 99', 'Abstand leer')
assertIncludes(validateSeriesRule(rule({}), monday), 'entweder ein Enddatum oder eine Anzahl', 'ohne Ende')
assertIncludes(validateSeriesRule(rule({ anzahl: 5, ende: '2027-02-01' }), monday), 'entweder ein Enddatum oder eine Anzahl', 'beides')
assertIncludes(validateSeriesRule(rule({ anzahl: Number.NaN }), monday), 'entweder ein Enddatum oder eine Anzahl', 'Anzahl leer')
assertIncludes(validateSeriesRule(rule({ anzahl: 1 }), monday), 'mindestens zwei Termine', 'ein Termin')
assertIncludes(validateSeriesRule(rule({ anzahl: 367 }), monday), 'höchstens 366 Termine', 'zu viele')
assertIncludes(validateSeriesRule(rule({ ende: '2027-01-03' }), monday), 'nicht vor dem ersten Termin', 'Ende davor')
assertEqual(validateSeriesRule(rule({ regel: 'Taeglich', ende: '2028-01-04' }), monday), null, 'ein Jahr täglich')
assertIncludes(validateSeriesRule(rule({ regel: 'Taeglich', ende: '2028-01-05' }), monday), 'höchstens 366 Termine', 'mehr als ein Jahr täglich')
assertIncludes(validateSeriesRule(rule({ regel: 'Monatlich', wochentage: [1], anzahl: 3 }), monday), 'nur bei einer wöchentlichen Serie', 'Wochentage monatlich')
assertIncludes(validateSeriesRule(rule({ wochentage: [0], anzahl: 3 }), monday), '1 (Montag) bis 7 (Sonntag)', 'Wochentag 0')

// The form sends either the end or the count, and weekdays only for a weekly series.
const form = createEmptySeriesForm()
assertEqual(toSeriesRuleDto(form), null, 'keine Wiederholung')
assertEqual(toSeriesRuleDto({ ...form, repeat: 'weekly', weekdays: [5, 2] }), { regel: 'Woechentlich', intervall: 1, wochentage: [2, 5], ende: null, anzahl: 4 }, 'wöchentlich')
assertEqual(toSeriesRuleDto({ ...form, repeat: 'daily', weekdays: [5], endMode: 'until', until: '2027-02-01' }), { regel: 'Taeglich', intervall: 1, wochentage: null, ende: '2027-02-01', anzahl: null }, 'täglich bis')
assertEqual(Number.isNaN(toSeriesRuleDto({ ...form, repeat: 'monthly', interval: '1,5' })!.intervall), true, 'kein ganzer Abstand')

assertEqual(describeSeriesRule(rule({ wochentage: [1, 4], anzahl: 5 })), 'wöchentlich (Mo, Do), 5 Termine', 'Beschreibung wöchentlich')
assertEqual(describeSeriesRule(rule({ regel: 'Monatlich', intervall: 2, ende: '2027-12-31' })), 'alle 2 Monate, bis 31.12.2027', 'Beschreibung monatlich')

// After a change of the series: what stayed as it was (F09).
assertEqual(describeSeriesResult(0, 0), null, 'alle Termine geändert')
assertEqual(describeSeriesResult(3, 0), 'Die Serie wurde gespeichert. 3 Termine blieben unverändert, weil sie einzeln geändert, abgeschlossen oder abgehakt sind.', 'drei Termine unverändert')
assertEqual(describeSeriesResult(1, 1), 'Die Serie wurde gespeichert. 1 Termin blieb unverändert, weil er einzeln geändert, abgeschlossen oder abgehakt ist. 1 Termin behält seinen eigenen Fahrer.', 'einer unverändert, einer mit eigenem Fahrer')
assertEqual(describeSeriesResult(0, 2), 'Die Serie wurde gespeichert. 2 Termine behalten ihren eigenen Fahrer.', 'zwei mit eigenem Fahrer')

// F09: deleting dates of a series says which ones stayed, also when none went.
assertEqual(describeSeriesDeletion(4, 0, true), null, 'alle Termine gelöscht')
assertEqual(describeSeriesDeletion(0, 4, true), 'Es wurde kein Termin gelöscht. 4 Termine bleiben erhalten, weil sie vergangen, abgeschlossen oder abgehakt sind.', 'alle Termine vergangen')
assertEqual(describeSeriesDeletion(2, 1, false), '2 Termine wurden gelöscht. 1 Termin bleibt erhalten, weil er abgeschlossen oder abgehakt ist.', 'ab diesem Termin, einer abgehakt')
assertEqual(describeSeriesDeletion(1, 2, true), '1 Termin wurde gelöscht. 2 Termine bleiben erhalten, weil sie vergangen, abgeschlossen oder abgehakt sind.', 'ganze Serie, zwei vergangen')

// F18: what the calendar still says about a ride goes with it, also if it is another date of the same series.
const dateOf = (id: number, day: number, series: number | null) => ({ id, date: new Date(2027, 0, day), series: series === null ? null : { id: series } })
const deletedDate = dateOf(2, 11, 5)
const remaining = (scope: 'single' | 'following' | 'all') => [dateOf(1, 4, 5), deletedDate, dateOf(3, 18, 5), dateOf(4, 18, 6), dateOf(5, 18, null)]
  .filter((ride) => !isDeletedWith(ride, deletedDate, scope)).map(({ id }) => id)
assertEqual([remaining('single'), remaining('following'), remaining('all')], [[1, 3, 4, 5], [1, 4, 5], [4, 5]], 'mit einem Termin gelöscht')
assertEqual(isDeletedWith(dateOf(5, 18, null), dateOf(6, 18, null), 'all'), false, 'zwei Fahrten ohne Serie')
