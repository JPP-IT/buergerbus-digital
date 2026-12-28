// Recurring rides (F09). The rule of a series as the form holds it, and the dates it gives. The server checks the
// rule again with backend/Services/RideSeries.cs; this file follows it, so the form shows the same dates.

export type SeriesRepeat = 'none' | 'daily' | 'weekly' | 'monthly'

export type SeriesForm = {
  repeat: SeriesRepeat
  // Every n days, weeks or months.
  interval: string
  // ISO weekdays, 1 = Monday up to 7 = Sunday. Empty: the weekday of the first date.
  weekdays: number[]
  endMode: 'count' | 'until'
  count: string
  until: string
}

export type SeriesRuleName = 'Taeglich' | 'Woechentlich' | 'Monatlich'

export type SeriesRuleDto = {
  regel: SeriesRuleName
  intervall: number
  wochentage?: number[] | null
  ende?: string | null
  anzahl?: number | null
}

type RideOfSeries = { id: number; date: Date; series?: { id: number } | null }

// A year of daily rides. More would be a typing error rather than a plan.
export const MAX_SERIES_RIDES = 366

export const WEEKDAY_LABELS = ['Mo', 'Di', 'Mi', 'Do', 'Fr', 'Sa', 'So']

const ruleNames: Record<Exclude<SeriesRepeat, 'none'>, SeriesRuleName> = {
  daily: 'Taeglich',
  weekly: 'Woechentlich',
  monthly: 'Monatlich',
}

const DAY = 24 * 60 * 60 * 1000

export function createEmptySeriesForm(): SeriesForm {
  return { repeat: 'none', interval: '1', weekdays: [], endMode: 'count', count: '4', until: '' }
}

/** The rule as the server takes it, or nothing for a single ride. */
export function toSeriesRuleDto(form: SeriesForm): SeriesRuleDto | null {
  if (form.repeat === 'none') return null

  return {
    regel: ruleNames[form.repeat],
    intervall: toWholeNumber(form.interval),
    wochentage: form.repeat === 'weekly' && form.weekdays.length > 0 ? [...form.weekdays].sort((a, b) => a - b) : null,
    ende: form.endMode === 'until' ? form.until || null : null,
    anzahl: form.endMode === 'count' ? toWholeNumber(form.count) : null,
  }
}

/** Why the server would refuse the rule, in its words, or nothing. */
export function validateSeriesRule(rule: SeriesRuleDto, start: string): string | null {
  if (!Object.values(ruleNames).includes(rule.regel)) return 'Bitte täglich, wöchentlich oder monatlich wählen.'
  if (!(rule.intervall >= 1 && rule.intervall <= 99)) return 'Der Abstand der Wiederholung muss zwischen 1 und 99 liegen.'

  const hasEnd = Boolean(rule.ende)
  const hasCount = Number.isFinite(rule.anzahl)
  if (hasEnd === hasCount) return 'Bitte für die Serie entweder ein Enddatum oder eine Anzahl von Terminen angeben.'
  if (hasEnd && rule.ende! < start) return 'Das Enddatum der Serie darf nicht vor dem ersten Termin liegen.'
  if (hasCount && rule.anzahl! > MAX_SERIES_RIDES) return tooMany

  if (rule.wochentage && rule.wochentage.length > 0) {
    if (rule.regel !== 'Woechentlich') return 'Wochentage gibt es nur bei einer wöchentlichen Serie.'
    if (rule.wochentage.some(day => day < 1 || day > 7)) return 'Wochentage sind 1 (Montag) bis 7 (Sonntag).'
  }

  const count = datesOf(rule, start, MAX_SERIES_RIDES + 1).length
  if (count > MAX_SERIES_RIDES) return tooMany

  return count < 2 ? 'Eine Serie braucht mindestens zwei Termine.' : null
}

const tooMany = `Eine Serie kann höchstens ${MAX_SERIES_RIDES} Termine haben.`

/** The dates of a valid rule as YYYY-MM-DD, the first date included if it matches the rule. */
export function getSeriesDates(rule: SeriesRuleDto, start: string): string[] {
  return datesOf(rule, start, MAX_SERIES_RIDES)
}

function datesOf(rule: SeriesRuleDto, start: string, limit: number): string[] {
  const first = parseDay(start)
  const last = rule.ende ? parseDay(rule.ende) : Number.MAX_SAFE_INTEGER
  const max = Math.min(limit, rule.anzahl ?? limit)
  const interval = Math.max(1, rule.intervall)
  const dates: number[] = []

  if (Number.isNaN(first) || Number.isNaN(last) || !Number.isFinite(interval)) return []

  switch (rule.regel) {
    case 'Taeglich':
      for (let day = first; day <= last && dates.length < max; day += interval * DAY) dates.push(day)
      break

    case 'Woechentlich': {
      const weekdays = rule.wochentage && rule.wochentage.length > 0
        ? [...new Set(rule.wochentage)].sort((a, b) => a - b)
        : [isoWeekday(first)]
      // Weeks start on Monday, also for an interval of more than one week.
      for (let monday = first - (isoWeekday(first) - 1) * DAY; monday <= last && dates.length < max; monday += 7 * interval * DAY) {
        for (const day of weekdays.map(weekday => monday + (weekday - 1) * DAY)) {
          if (day < first) continue
          if (day > last || dates.length === max) break
          dates.push(day)
        }
      }
      break
    }

    case 'Monatlich':
      // Always counted from the first date, so the 31st stays the 31st after a shorter month.
      for (let month = 0; dates.length < max; month += interval) {
        const day = addMonths(first, month)
        if (day > last) break
        dates.push(day)
      }
      break
  }

  return dates.map(formatDay)
}

/** "wöchentlich (Mo, Do), 5 Termine" */
export function describeSeriesRule(rule: SeriesRuleDto) {
  const every = rule.intervall > 1
  const repeat = rule.regel === 'Taeglich'
    ? every ? `alle ${rule.intervall} Tage` : 'täglich'
    : rule.regel === 'Woechentlich'
      ? `${every ? `alle ${rule.intervall} Wochen` : 'wöchentlich'}${rule.wochentage?.length ? ` (${rule.wochentage.map(day => WEEKDAY_LABELS[day - 1]).join(', ')})` : ''}`
      : every ? `alle ${rule.intervall} Monate` : 'monatlich'
  const end = rule.ende ? `bis ${formatGermanDate(rule.ende)}` : rule.anzahl ? `${rule.anzahl} Termine` : ''

  return end ? `${repeat}, ${end}` : repeat
}

/** Monday = 1 up to Sunday = 7. */
export function isoWeekdayOf(date: string) {
  return isoWeekday(parseDay(date))
}

export function formatGermanDate(date: string) {
  const [year, month, day] = date.slice(0, 10).split('-')
  return `${day}.${month}.${year}`
}

function toWholeNumber(value: string) {
  const number = Number(value.trim())
  return value.trim() && Number.isInteger(number) ? number : Number.NaN
}

// Days as midnight in UTC, so that a change to summer time does not move them.
function parseDay(value: string) {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value.slice(0, 10))
  return match ? Date.UTC(Number(match[1]), Number(match[2]) - 1, Number(match[3])) : Number.NaN
}

function formatDay(day: number) {
  return new Date(day).toISOString().slice(0, 10)
}

function isoWeekday(day: number) {
  return ((new Date(day).getUTCDay() + 6) % 7) + 1
}

// A month without the day gets its last day instead, as AddMonths on the server.
function addMonths(day: number, months: number) {
  const date = new Date(day)
  const year = date.getUTCFullYear()
  const month = date.getUTCMonth() + months
  const lastOfMonth = new Date(Date.UTC(year, month + 1, 0)).getUTCDate()
  return Date.UTC(year, month, Math.min(date.getUTCDate(), lastOfMonth))
}

/**
 * What the planner needs to know after a change of a series: dates that were left as they are, and dates that kept a
 * driver of their own instead of the one in the form. Nothing if every date was changed as the form says.
 */
export function describeSeriesResult(unchanged: number, keptDriver: number): string | null {
  const parts = [
    unchanged === 1
      ? '1 Termin blieb unverändert, weil er einzeln geändert, abgeschlossen oder abgehakt ist.'
      : unchanged > 1
        ? `${unchanged} Termine blieben unverändert, weil sie einzeln geändert, abgeschlossen oder abgehakt sind.`
        : null,
    keptDriver === 1
      ? '1 Termin behält seinen eigenen Fahrer.'
      : keptDriver > 1
        ? `${keptDriver} Termine behalten ihren eigenen Fahrer.`
        : null,
  ].filter((part): part is string => part !== null)

  return parts.length > 0 ? `Die Serie wurde gespeichert. ${parts.join(' ')}` : null
}

/** Whether a ride may have been deleted: the ride itself, or its series from that date on or as a whole. Some dates can stay. */
export function isDeletedWith(ride: RideOfSeries, deleted: RideOfSeries, scope: 'single' | 'following' | 'all'): boolean {
  return ride.id === deleted.id
    || scope !== 'single' && Boolean(deleted.series) && ride.series?.id === deleted.series?.id && (scope === 'all' || ride.date >= deleted.date)
}

/**
 * What the planner needs to know after deleting dates of a series: the dates that stayed. Completed dates and those
 * with a passenger checked off always stay, with the whole series also past dates. Nothing if every date went.
 */
export function describeSeriesDeletion(deleted: number, kept: number, wholeSeries: boolean): string | null {
  if (kept === 0) return null

  const reason = wholeSeries ? 'vergangen, abgeschlossen oder abgehakt' : 'abgeschlossen oder abgehakt'
  const keptText = kept === 1
    ? `1 Termin bleibt erhalten, weil er ${reason} ist.`
    : `${kept} Termine bleiben erhalten, weil sie ${reason} sind.`
  const deletedText = deleted === 0
    ? 'Es wurde kein Termin gelöscht.'
    : deleted === 1 ? '1 Termin wurde gelöscht.' : `${deleted} Termine wurden gelöscht.`
  return `${deletedText} ${keptText}`
}
