import type { DutyTime, DutyTimeInput } from '../../types/DutyTime'

export const weekdays = ['Montag', 'Dienstag', 'Mittwoch', 'Donnerstag', 'Freitag', 'Samstag', 'Sonntag'] as const
export type Weekday = typeof weekdays[number]

export const emptyDutyTimeForm: DutyTimeInput = { wochentage: [], von: '', bis: '' }

/** What is still missing, in the order of the form. The server checks everything again. */
export function findDutyTimeFormError(form: DutyTimeInput): string | null {
  if (!form.wochentage.length) return 'Bitte wähle mindestens einen Wochentag aus.'
  if (!form.von) return 'Bitte gib an, wann die Dienstzeit beginnt.'
  if (!form.bis) return 'Bitte gib an, wann die Dienstzeit endet.'
  return form.bis <= form.von ? 'Das Ende muss nach dem Beginn liegen.' : null
}

/** "Dienstag, 08:00 bis 12:00 Uhr" */
export const formatDutyTime = ({ wochentag, von, bis }: DutyTime) => `${weekdays[wochentag - 1]}, ${von.slice(0, 5)} bis ${bis.slice(0, 5)} Uhr`

/** For the list of the drivers, with the days of the same time in one line: "Mo. bis Fr." and "08:00–12:00 Uhr". */
export function summarizeDutyTimes(times: DutyTime[]) {
  const daysOf = new Map<string, number[]>()
  for (const { wochentag, von, bis } of times) {
    const period = `${von.slice(0, 5)}–${bis.slice(0, 5)} Uhr`
    daysOf.set(period, [...daysOf.get(period) ?? [], wochentag])
  }
  return [...daysOf].map(([period, days]) => ({ days: formatDays(days), period }))
}

/** Whether somebody usually drives on that day, or at a time of it ("09:30"). */
export const isOnDuty = (times: DutyTime[], day: number, clock: string) =>
  times.some(({ wochentag, von, bis }) => wochentag === day && (!clock || (von.slice(0, 5) <= clock && clock < bis.slice(0, 5))))

const shortNameOf = (day: number) => `${weekdays[day - 1].slice(0, 2)}.`

function formatDays(days: number[]) {
  const isRow = days.length > 2 && days.every((day, index) => day === days[0] + index)
  return isRow ? `${shortNameOf(days[0])} bis ${shortNameOf(days[days.length - 1])}` : days.map(shortNameOf).join(', ')
}
