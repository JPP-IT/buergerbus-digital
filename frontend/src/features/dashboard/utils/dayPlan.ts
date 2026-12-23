import type { BlockedPeriod } from '../../../types/BlockedPeriod'
import type { CalendarRide, PassengerForm, RideStatus, RideType } from '../../../types/DashboardRide'
import type { Fahrzeug } from '../../../types/Fahrzeug'
import { hasBlockedVehicle } from '../../vehicles/blockedPeriods.ts'
import { isSameDay, toDateKey } from './dateUtils.ts'
import { getPassengerPhones, type PassengerPhone } from './passengerPhones.ts'
import { compareRidesOnDay, formatTripTimeRange, getRideCalendarDisplayTime } from './rideDisplayUtils.ts'
import { formatTimeLabels, getPassengerTimeLabels, getReturnTripSummary, RIDE_TIME_LABELS } from './rideTimeLabels.ts'
import { dateOfTimestamp, isOnFollowingDay, isTimeValue } from './rideTimes.ts'
import { getRentalEndTime, getRentalStartTime } from './timeUtils.ts'

// The plan of one day (F10): what the disposition and the drivers need to know of each ride without opening it.
// The screen and the printout are made of the same plan. Which fields each of them shows is decided there.

// Without a time or an address it is not known yet.
export type DayPlanStop = { address: string; time: string }

export type DayPlanPassenger = {
  id: number
  name: string
  pickup: DayPlanStop
  destination: DayPlanStop
  returnTrip: { from: string; to: string; time: string } | null
  phones: PassengerPhone[]
  // What to prepare for: an aid such as "Rollator", or somebody who comes along.
  needs: string[]
  notes: string
  isDone: boolean
}

export type DayPlanRide = {
  id: number
  title: string
  typeLabel: string
  isRental: boolean
  status: RideStatus
  // "09:00 – 11:00 Uhr". Of a rental over several days only the part of this day.
  timeRange: string
  // What the range does not say, such as an end that is only planned.
  timeNote: string
  vehicle: string
  // It is not available at the time of the ride (F19). Why is said above the calendar, to planning only.
  isVehicleBlocked: boolean
  // The name, or only whether there is one. Empty for a rental, which needs no driver.
  driver: string
  isWithoutDriver: boolean
  tour: string
  seats: string
  passengerCount: number
  // In the order of the ride: as it was set, otherwise by pickup time.
  passengers: DayPlanPassenger[]
  remarks: string
  // The server left out all personal data, or the printout does.
  isOverview: boolean
}

const RIDE_TYPE_LABELS: Record<RideType, string> = {
  standard: 'Standardfahrt',
  theme: 'Themenfahrt',
  rental: 'Vermietung',
}

// There is one, but which one is not known here.
const REGISTERED = 'eingetragen'

const shortDate = new Intl.DateTimeFormat('de-DE', { day: '2-digit', month: '2-digit', year: 'numeric' })

function planPassenger(passenger: PassengerForm, index: number, departureTime: string): DayPlanPassenger {
  const times = getPassengerTimeLabels(passenger, departureTime)
  const returnTrip = getReturnTripSummary(passenger, departureTime)
  return {
    id: passenger.id,
    name: passenger.name.trim() || `Fahrgast ${index + 1}`,
    pickup: {
      address: passenger.pickupAddress.trim(),
      time: times.find(entry => entry.label === RIDE_TIME_LABELS.pickup)?.value ?? '',
    },
    destination: {
      address: passenger.destinationAddress.trim(),
      time: formatTimeLabels(times.filter(entry => entry.label !== RIDE_TIME_LABELS.pickup)),
    },
    // It stands under "Rückfahrt", so "Abholung" is enough there.
    returnTrip: returnTrip && {
      from: returnTrip.from,
      to: returnTrip.to,
      time: formatTimeLabels(returnTrip.times.map(entry => ({ ...entry, label: entry.label.replace(' Rückfahrt', '') }))),
    },
    phones: getPassengerPhones(passenger),
    needs: [passenger.hilfsmittel?.trim() ?? '', passenger.hatBegleitperson ? 'Mit Begleitperson' : ''].filter(Boolean),
    notes: passenger.hinweise?.trim() ?? '',
    isDone: Boolean(passenger.istAbgehakt),
  }
}

function describeTime(ride: CalendarRide) {
  if (ride.type === 'rental') {
    if (!ride.dateBis || isSameDay(ride.date, ride.dateBis)) return ''
    const until = getRentalEndTime(ride.time)
    return `${shortDate.format(ride.date)}, ${getRentalStartTime(ride.time)} Uhr bis ${shortDate.format(ride.dateBis)}${until ? `, ${until} Uhr` : ''}`
  }

  const endsNextDay = isTimeValue(ride.endTime)
    ? isOnFollowingDay(ride.time.trim(), ride.endTime, ride.endOnFollowingDay)
    : Boolean(ride.plannedEnd) && dateOfTimestamp(ride.plannedEnd) > toDateKey(ride.date)
  const isPlanned = !isTimeValue(ride.endTime) && Boolean(ride.plannedEnd)
  return [isPlanned ? 'Ende geplant' : '', endsNextDay ? 'Ende am Folgetag' : ''].filter(Boolean).join(', ')
}

function describeSeats({ occupancy }: CalendarRide) {
  if (!occupancy || occupancy.abschnitte.length === 0) return ''
  const free = occupancy.kapazitaet - occupancy.maximaleBelegung
  const taken = `höchstens ${occupancy.maximaleBelegung} von ${occupancy.kapazitaet} Plätzen belegt`
  return free < 0 ? `${taken}, ${-free} überbucht` : `${taken}, mindestens ${free} frei`
}

/** The rides of a day in the order of the calendar. A rental over several days belongs to each of them. */
export function getRidesOfDay(rides: CalendarRide[], day: Date) {
  const key = toDateKey(day)
  return rides
    .filter(ride => {
      const lastDay = ride.type === 'rental' && ride.dateBis ? ride.dateBis : ride.date
      return toDateKey(ride.date) <= key && key <= toDateKey(lastDay)
    })
    .sort((left, right) => compareRidesOnDay(left, right, day))
}

export function buildDayPlan(rides: CalendarRide[], vehicles: Fahrzeug[], blockedPeriods: BlockedPeriod[], day: Date): DayPlanRide[] {
  return rides.map(ride => {
    const vehicle = vehicles.find(item => item.id === ride.fahrzeugId)
    const isRental = ride.type === 'rental'
    return {
      id: ride.id,
      title: ride.title,
      typeLabel: RIDE_TYPE_LABELS[ride.type],
      isRental,
      status: ride.status,
      timeRange: getRideCalendarDisplayTime(ride, day) ? formatTripTimeRange(ride, day) : 'Ohne Uhrzeit',
      timeNote: describeTime(ride),
      vehicle: vehicle ? `${vehicle.bezeichnung} (${vehicle.kennzeichen})` : ride.fahrzeugId === null ? 'Kein Fahrzeug' : REGISTERED,
      isVehicleBlocked: hasBlockedVehicle(blockedPeriods, ride),
      driver: ride.driverName || (ride.hasDriver ? REGISTERED : isRental ? '' : 'noch keiner'),
      isWithoutDriver: !ride.hasDriver && !isRental,
      tour: ride.tour?.trim() ?? '',
      seats: describeSeats(ride),
      passengerCount: ride.passengerCount ?? ride.passengers.length,
      passengers: ride.passengers.map((passenger, index) => planPassenger(passenger, index, ride.time.trim())),
      remarks: ride.remarks.trim(),
      isOverview: ride.isOverview,
    }
  })
}

/** "7 Fahrten · 12 Fahrgäste". */
export function describeDayPlan(plan: DayPlanRide[]) {
  const passengers = plan.reduce((sum, ride) => sum + ride.passengerCount, 0)
  return `${plan.length === 1 ? '1 Fahrt' : `${plan.length} Fahrten`} · ${passengers === 1 ? '1 Fahrgast' : `${passengers} Fahrgäste`}`
}

// With isDriver the label names the driver.
export type PrintChoice = { value: string; label: string; rides: CalendarRide[]; isDriver?: boolean }

// A draft may still change or never take place, so nobody should drive by it.
const isPrinted = (ride: CalendarRide) => ride.status !== 'saved'

/**
 * The rides somebody can print: only what is needed for the purpose, for a driver the own rides. The first choice
 * is the usual one. The rides are those the server has answered for this role and initiative.
 */
export function getPrintChoices(dayRides: CalendarRide[], isPlanner: boolean): PrintChoice[] {
  const rides = dayRides.filter(isPrinted)
  const all: PrintChoice = { value: 'all', label: 'Alle Fahrten', rides }
  if (!isPlanner) {
    const own = rides.filter(ride => !ride.isOverview)
    return own.length > 0 ? [{ value: 'own', label: 'Meine Fahrten', rides: own }, all] : [all]
  }

  const driverIds = [...new Set(rides.flatMap(ride => ride.fahrerId ?? []))]
  const nameOf = (id: number) => rides.find(ride => ride.fahrerId === id)?.driverName || 'ohne Namen'
  const names = driverIds.map(nameOf)
  const drivers = driverIds.map(id => {
    const own = rides.filter(ride => ride.fahrerId === id)
    const name = nameOf(id)
    // Two people of the same name are told apart by when they start.
    const start = names.filter(other => other === name).length > 1 && own[0].time.trim()
    return { value: `driver-${id}`, label: `Fahrer: ${name}${start ? `, ab ${start} Uhr` : ''}`, rides: own, isDriver: true }
  }).sort((left, right) => left.label.localeCompare(right.label, 'de'))
  const withoutDriver = rides.filter(ride => !ride.hasDriver && ride.type !== 'rental')
  return [all, ...drivers, ...(withoutDriver.length > 0 ? [{ value: 'without-driver', label: 'Ohne Fahrer', rides: withoutDriver }] : [])]
}

export function countDrafts(dayRides: CalendarRide[]) {
  return dayRides.filter(ride => !isPrinted(ride)).length
}

/** A ride as drivers see the rides of others, see docs/role-permissions.md: a title or a remark can name people. */
export function withoutPersonalData(ride: DayPlanRide): DayPlanRide {
  return {
    ...ride,
    title: ride.typeLabel === RIDE_TYPE_LABELS.theme ? ride.title : ride.typeLabel,
    driver: ride.driver && !ride.isWithoutDriver ? REGISTERED : ride.driver,
    seats: '',
    passengers: [],
    remarks: '',
    isOverview: true,
  }
}
