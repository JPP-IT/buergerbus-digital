import type { Absence, AbsenceInput, AbsenceKind } from '../../types/Absence'
import { field, type Field } from '../../utils/mergeFields.ts'
import { addDays, parseDateInputValue, toDateKey } from '../dashboard/utils/dateUtils.ts'
import { endOf, formatDay, formatPeriod, startOf, type RentalPeriod } from '../rentals/utils.ts'

// The times may stay empty: then it begins with the first day and ends with the last one.
export type AbsenceForm = RentalPeriod & { kind: AbsenceKind | '' }

export const absenceKinds: AbsenceKind[] = ['Urlaub', 'Krank', 'Fortbildung', 'Sonstiges']

// As on the server, see AbsenceRules.
const maxYears = 2

export const emptyAbsenceForm: AbsenceForm = { kind: '', dateFrom: '', timeFrom: '', dateTo: '', timeTo: '' }

// Midnight is the start or the end of a whole day, which needs no time.
const clockOf = (time: string) => time.slice(11, 16) === '00:00' ? '' : time.slice(11, 16)
const shiftDay = (day: string, amount: number) => toDateKey(addDays(parseDateInputValue(day), amount))

function toFormPeriod({ von, bis }: Pick<Absence, 'von' | 'bis'>): RentalPeriod {
  const timeTo = clockOf(bis)
  return { dateFrom: von.slice(0, 10), timeFrom: clockOf(von), dateTo: timeTo ? bis.slice(0, 10) : shiftDay(bis, -1), timeTo }
}

export function toAbsenceForm(absence: Absence): AbsenceForm {
  return { kind: absence.art, ...toFormPeriod(absence) }
}

function toPeriod(form: AbsenceForm) {
  return {
    von: form.timeFrom ? startOf(form) : `${form.dateFrom}T00:00:00`,
    bis: form.timeTo ? endOf(form) : `${shiftDay(form.dateTo, 1)}T00:00:00`,
  }
}

export function toAbsenceInput(form: AbsenceForm): AbsenceInput {
  return { ...toPeriod(form), art: form.kind as AbsenceKind }
}

const describeMoment = (day: string, time: string) => `${formatDay(day)}${time && `, ${time} Uhr`}`

// What is compared when somebody else has saved the absence meanwhile. A time counts only together with its day.
export const absenceFields: Field<AbsenceForm>[] = [
  field('Art', ['kind']),
  field('Beginn', ['dateFrom', 'timeFrom'], (form) => toPeriod(form).von, ({ dateFrom, timeFrom }) => describeMoment(dateFrom, timeFrom)),
  field('Ende', ['dateTo', 'timeTo'], (form) => toPeriod(form).bis, ({ dateTo, timeTo }) => describeMoment(dateTo, timeTo)),
]

/** What is still missing, in the order of the form. The server checks everything again. */
export function findAbsenceFormError(form: AbsenceForm, now: Date, isChange = false): string | null {
  if (!form.kind) return 'Bitte wähle eine Art aus.'
  if (!form.dateFrom) return 'Bitte gib an, wann die Abwesenheit beginnt.'
  if (!form.dateTo) return 'Bitte gib an, wann die Abwesenheit endet.'
  const { von, bis } = toPeriod(form)
  if (bis <= von) return 'Das Ende muss nach dem Beginn liegen.'
  if (bis <= toLocalTime(now)) return `Der Zeitraum ist schon vorbei.${isChange ? ' Ist die Abwesenheit früher zu Ende, lösche sie.' : ''}`
  if (von < toLocalTime(now, -maxYears) || bis > toLocalTime(now, maxYears)) return 'Eine Abwesenheit darf höchstens zwei Jahre zurück und zwei Jahre voraus reichen.'
  return null
}

function toLocalTime(now: Date, years = 0) {
  const day = toDateKey(new Date(now.getFullYear() + years, now.getMonth(), now.getDate()))
  return `${day}T${String(now.getHours()).padStart(2, '0')}:${String(now.getMinutes()).padStart(2, '0')}:00`
}

/** "Di., 12.01.2027 bis Fr., 15.01.2027", with the times that were entered. */
export function formatAbsencePeriod(absence: Pick<Absence, 'von' | 'bis'>) {
  const { dateFrom, timeFrom, dateTo, timeTo } = toFormPeriod(absence)
  if (timeFrom && timeTo) return formatPeriod(absence.von, absence.bis)
  if (dateFrom !== dateTo) return `${formatDay(dateFrom)}${timeFrom && `, ${timeFrom} Uhr`} bis ${formatDay(dateTo)}${timeTo && `, ${timeTo} Uhr`}`
  return `${formatDay(dateFrom)}${timeFrom && `, ab ${timeFrom} Uhr`}${timeTo && `, bis ${timeTo} Uhr`}`
}

export function isCurrent(absence: Absence, now: Date) {
  return absence.von <= toLocalTime(now) && absence.bis > toLocalTime(now)
}
