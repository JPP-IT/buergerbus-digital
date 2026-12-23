import type { BlockedPeriod, BlockedPeriodInput } from '../../types/BlockedPeriod'
import type { CalendarRide } from '../../types/DashboardRide'
import type { Fahrzeug } from '../../types/Fahrzeug'
import { toDateKey } from '../dashboard/utils/dateUtils.ts'
import { addDaysToDate } from '../dashboard/utils/rideTimes.ts'
import { formatDay, formatPeriod } from '../rentals/utils.ts'

// Half-open as on the server, compared as text: a ride may start when the blocked period ends.
export type Period = { from: string; to: string }

export type BlockedPeriodForm = {
  dateFrom: string
  dateTo: string
  isWholeDay: boolean
  timeFrom: string
  timeTo: string
  reason: string
}

/** A blocked period on one day of the calendar. */
export type BlockOfDay = {
  id: number
  vehicle: Fahrzeug
  // "ganztägig", "ab 09:00 Uhr", "bis 12:00 Uhr" or "09:00 bis 12:00 Uhr"
  time: string
  reason: string | null
}

const midnight = 'T00:00:00'
const startOfDay = (date: string) => `${date}${midnight}`
const clock = (time: string) => `${time.slice(11, 16)} Uhr`

export function createBlockedPeriodForm(date = ''): BlockedPeriodForm {
  return { dateFrom: date, dateTo: date, isWholeDay: true, timeFrom: '', timeTo: '', reason: '' }
}

const isWholeDays = ({ von, bis }: BlockedPeriod) => von.endsWith(midnight) && bis.endsWith(midnight)
// The day before the end, which lies at midnight.
const lastDayOf = ({ bis }: BlockedPeriod) => addDaysToDate(bis.slice(0, 10), -1)

export function toBlockedPeriodForm(block: BlockedPeriod): BlockedPeriodForm {
  const isWholeDay = isWholeDays(block)
  return {
    dateFrom: block.von.slice(0, 10),
    dateTo: isWholeDay ? lastDayOf(block) : block.bis.slice(0, 10),
    isWholeDay,
    timeFrom: isWholeDay ? '' : block.von.slice(11, 16),
    timeTo: isWholeDay ? '' : block.bis.slice(11, 16),
    reason: block.grund ?? '',
  }
}

export function toBlockedPeriodInput(form: BlockedPeriodForm): BlockedPeriodInput {
  return {
    von: form.isWholeDay ? startOfDay(form.dateFrom) : `${form.dateFrom}T${form.timeFrom}:00`,
    bis: form.isWholeDay ? startOfDay(addDaysToDate(form.dateTo, 1)) : `${form.dateTo}T${form.timeTo}:00`,
    grund: form.reason.trim(),
  }
}

/** What is still missing, in the order of the form. The server checks everything again. */
export function findBlockedPeriodError(form: BlockedPeriodForm): string | null {
  if (!form.dateFrom || !form.dateTo) return 'Bitte gib an, von wann bis wann das Fahrzeug gesperrt ist.'
  if (!form.isWholeDay && (!form.timeFrom || !form.timeTo)) return 'Bitte gib die Uhrzeiten an oder wähle „Ganztägig“.'
  const { von, bis } = toBlockedPeriodInput(form)
  if (bis <= von) return 'Das Ende muss nach dem Beginn liegen.'
  if (!form.reason.trim()) return 'Bitte gib an, warum das Fahrzeug gesperrt ist.'
  return null
}

/** "Mo., 11.01.2027 bis Mi., 13.01.2027, ganztägig" or, with times, as for a rental. */
export function formatBlockedPeriod(block: BlockedPeriod) {
  if (!isWholeDays(block)) return formatPeriod(block.von, block.bis)
  const [first, last] = [block.von.slice(0, 10), lastDayOf(block)]
  return `${formatDay(first)}${last === first ? '' : ` bis ${formatDay(last)}`}, ganztägig`
}

export function isBlockOver(block: BlockedPeriod, now: Date) {
  const time = `${String(now.getHours()).padStart(2, '0')}:${String(now.getMinutes()).padStart(2, '0')}`
  return block.bis <= `${toDateKey(now)}T${time}:00`
}

/** Current and coming ones first, then the ones that are over, the latest of them on top. */
export function sortBlockedPeriods(blocks: BlockedPeriod[], now: Date) {
  return [...blocks].sort((a, b) => {
    const [isAOver, isBOver] = [isBlockOver(a, now), isBlockOver(b, now)]
    if (isAOver !== isBOver) return isAOver ? 1 : -1
    return isAOver ? b.von.localeCompare(a.von) : a.von.localeCompare(b.von)
  })
}

/** What is known of the time of a ride or a rental. Without a time the whole day counts. */
export function toPeriod(dateFrom: string, timeFrom: string, dateTo: string, timeTo: string): Period | null {
  if (!dateFrom) return null
  return {
    from: `${dateFrom}T${timeFrom || '00:00'}:00`,
    to: timeTo ? `${dateTo || dateFrom}T${timeTo}:00` : startOfDay(addDaysToDate(dateTo || dateFrom, 1)),
  }
}

/** When a ride of the calendar needs its vehicle, null for a draft that has no departure yet. */
export function getPeriodOfRide(ride: Pick<CalendarRide, 'type' | 'date' | 'dateBis' | 'time' | 'plannedEnd'>): Period | null {
  const day = toDateKey(ride.date)
  if (ride.type === 'rental') {
    const [timeFrom = '', timeTo = ''] = ride.time.split('-').map((time) => time.trim())
    return toPeriod(day, timeFrom, ride.dateBis ? toDateKey(ride.dateBis) : day, timeTo)
  }
  return ride.time && ride.plannedEnd ? { from: `${day}T${ride.time}:00`, to: ride.plannedEnd } : null
}

export function findBlocks(blocks: BlockedPeriod[], vehicleId: number | null, period: Period | null) {
  if (vehicleId === null || !period) return []
  return blocks.filter((block) => block.fahrzeugId === vehicleId && block.von < period.to && block.bis > period.from)
}

/** Whether a ride needs its vehicle while that is blocked. For one that has taken place it does not matter any more. */
export function hasBlockedVehicle(blocks: BlockedPeriod[], ride: CalendarRide) {
  return ride.status !== 'completed' && findBlocks(blocks, ride.fahrzeugId, getPeriodOfRide(ride)).length > 0
}

/** What the name of a vehicle is marked with in a list, empty if it is available. */
export function describeAvailability(blocks: BlockedPeriod[], vehicleId: number, period: Period | null) {
  const found = findBlocks(blocks, vehicleId, period)
  if (!period || found.length === 0) return ''
  return found.some((block) => block.von <= period.from && block.bis >= period.to) ? 'gesperrt' : 'zeitweise gesperrt'
}

function describeTimeOnDay({ von, bis }: BlockedPeriod, { from, to }: Period) {
  if (von <= from && bis >= to) return 'ganztägig'
  if (von <= from) return `bis ${clock(bis)}`
  return bis >= to ? `ab ${clock(von)}` : `${von.slice(11, 16)} bis ${clock(bis)}`
}

/** The blocked vehicles of a day, without the ones that are not in the list, such as those of another initiative. */
export function getBlocksOfDay(blocks: BlockedPeriod[], vehicles: Fahrzeug[], date: Date): BlockOfDay[] {
  const day = toDateKey(date)
  const period = { from: startOfDay(day), to: startOfDay(addDaysToDate(day, 1)) }
  return vehicles.flatMap((vehicle) => findBlocks(blocks, vehicle.id, period).map((block) => ({
    id: block.id,
    vehicle,
    time: describeTimeOnDay(block, period),
    reason: block.grund,
  })))
}
