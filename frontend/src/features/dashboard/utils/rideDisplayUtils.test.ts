import type { CalendarRide } from '../../../types/DashboardRide'
import {
  compareRidesOnDay,
  continuesFromDayBefore,
  formatTripTimeRange,
  getRideCalendarDisplayTime,
  getRideDriver,
} from './rideDisplayUtils.ts'

function assertEqual(actual: unknown, expected: unknown, label: string) {
  if (actual !== expected) {
    throw new Error(`${label}: expected ${String(expected)}, received ${String(actual)}`)
  }
}

const rental: Pick<CalendarRide, 'type' | 'time' | 'passengers' | 'date' | 'dateBis'> = {
  type: 'rental',
  time: '08:00-18:00',
  passengers: [],
  date: new Date(2027, 2, 10),
  dateBis: new Date(2027, 2, 12),
}

// F15: a rental over several days shows on each day the part of that day.
assertEqual(formatTripTimeRange(rental, new Date(2027, 2, 10)), '08:00 – 24:00 Uhr', 'first day')
assertEqual(formatTripTimeRange(rental, new Date(2027, 2, 11)), '00:00 – 24:00 Uhr', 'day in between')
assertEqual(formatTripTimeRange(rental, new Date(2027, 2, 12)), '00:00 – 18:00 Uhr', 'last day')
assertEqual(getRideCalendarDisplayTime(rental, new Date(2027, 2, 10)), '08:00', 'start on the first day')
assertEqual(getRideCalendarDisplayTime(rental, new Date(2027, 2, 12)), '00:00', 'start on the last day')
assertEqual(formatTripTimeRange(rental), '08:00 – 18:00 Uhr', 'without a day the whole rental')

const oneDay = { ...rental, dateBis: rental.date }
assertEqual(formatTripTimeRange(oneDay, new Date(2027, 2, 10)), '08:00 – 18:00 Uhr', 'rental on one day')

const ride: Pick<CalendarRide, 'type' | 'time' | 'endTime' | 'passengers' | 'date'> = {
  type: 'standard',
  time: '09:00',
  endTime: '11:00',
  passengers: [],
  date: new Date(2027, 2, 10),
}
assertEqual(formatTripTimeRange(ride, new Date(2027, 2, 10)), '09:00 – 11:00 Uhr', 'a ride keeps its times')

// F15: from the second day on, the rental goes on from the day before. It comes first on that day, and the
// day view still opens at the first ride of its own.
assertEqual(continuesFromDayBefore(rental, new Date(2027, 2, 10)), false, 'the first day has the start')
assertEqual(continuesFromDayBefore(rental, new Date(2027, 2, 11)), true, 'the day in between')
assertEqual(continuesFromDayBefore(rental, new Date(2027, 2, 12)), true, 'the last day')
assertEqual(continuesFromDayBefore(oneDay, new Date(2027, 2, 10)), false, 'a rental on one day')
assertEqual(continuesFromDayBefore(ride, new Date(2027, 2, 10)), false, 'a ride')

const rentalOfTheWeek = { ...rental, id: 9 }
const earlyRide = { ...ride, id: 3, time: '07:00', date: new Date(2027, 2, 11) }
const sortedOn = (day: Date) =>
  [earlyRide, rentalOfTheWeek].sort((left, right) => compareRidesOnDay(left, right, day)).map((entry) => entry.id).join(',')
assertEqual(sortedOn(new Date(2027, 2, 11)), '9,3', 'the rental from midnight comes before the ride at seven')
assertEqual(sortedOn(new Date(2027, 2, 10)), '3,9', 'on its first day the rental starts at eight')

// F10: week and plan of the day say who drives. The name is missing where the server left it out.
const driven = { type: 'standard', status: 'assigned', driverName: 'Erika Beispiel', hasDriver: true } as const
assertEqual(getRideDriver(driven), 'Erika Beispiel', 'the name of the driver')
assertEqual(getRideDriver({ ...driven, driverName: '' }), 'eingetragen', 'the ride of another driver')
assertEqual(getRideDriver({ ...driven, driverName: '', hasDriver: false }), 'noch keiner', 'a ride without a driver')
// The list of the drivers can be older than the ride and still have the name.
assertEqual(['', 'Erika Beispiel'].map(driverName => getRideDriver({ ...driven, status: 'open', driverName, hasDriver: false, hasInactiveDriver: true })).join(), 'nicht mehr aktiv,nicht mehr aktiv', 'a driver who cannot drive any more')
assertEqual(getRideDriver({ ...driven, type: 'rental', driverName: '', hasDriver: false }), '', 'a rental needs no driver')
assertEqual(getRideDriver({ ...driven, driverName: '', hasDriver: false, vehicleColor: 'bg-blue-600' }), '', 'guests do not learn whether there is one')
assertEqual(getRideDriver({ ...driven, status: 'completed' }), 'Erika Beispiel', 'who drove a completed ride')
assertEqual(getRideDriver({ ...driven, status: 'completed', driverName: '', hasDriver: false }), '', 'a completed ride needs no driver any more')
