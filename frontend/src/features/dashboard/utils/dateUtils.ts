export function normalizeDate(date: Date) {
  return new Date(date.getFullYear(), date.getMonth(), date.getDate())
}

export function addDays(date: Date, amount: number) {
  const nextDate = new Date(date)
  nextDate.setDate(nextDate.getDate() + amount)
  return normalizeDate(nextDate)
}

/** The same day of another month, or its last day: a month after 31 January is 28 February, not 3 March. */
export function addMonths(date: Date, amount: number) {
  const lastDay = new Date(date.getFullYear(), date.getMonth() + amount + 1, 0)
  return new Date(lastDay.getFullYear(), lastDay.getMonth(), Math.min(date.getDate(), lastDay.getDate()))
}

export function startOfWeek(date: Date) {
  const nextDate = normalizeDate(date)
  const weekday = nextDate.getDay()
  const mondayOffset = weekday === 0 ? -6 : 1 - weekday
  nextDate.setDate(nextDate.getDate() + mondayOffset)
  return normalizeDate(nextDate)
}

export function isSameDay(left: Date, right: Date) {
  return left.getFullYear() === right.getFullYear()
    && left.getMonth() === right.getMonth()
    && left.getDate() === right.getDate()
}

/** The calendar day of a local date as "YYYY-MM-DD". Not toISOString, which gives the day in UTC. */
export function toDateKey(date: Date) {
  const year = date.getFullYear()
  const month = String(date.getMonth() + 1).padStart(2, '0')
  const day = String(date.getDate()).padStart(2, '0')
  return `${year}-${month}-${day}`
}

/**
 * Reads "YYYY-MM-DD" from a date input as local midnight. new Date("YYYY-MM-DD") would read it as midnight
 * in UTC, which is the previous day west of Greenwich.
 */
export function parseDateInputValue(value: string) {
  const match = value.match(/^(\d{4})-(\d{2})-(\d{2})/)
  if (!match) return normalizeDate(new Date(value))
  return new Date(Number(match[1]), Number(match[2]) - 1, Number(match[3]))
}

export function toDateInputValue(date: Date) {
  return toDateKey(date)
}
