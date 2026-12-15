import type { CalendarRide } from '../../../types/DashboardRide'
import { canManagePassengerChecksForRide } from './driverAssignmentUtils.ts'

function assertEqual(actual: unknown, expected: unknown, label: string) {
  if (actual !== expected) {
    throw new Error(`${label}: expected ${String(expected)}, received ${String(actual)}`)
  }
}

// A driver gets all details only for the own rides, so the server has already decided whose ride it is.
const ownRide: CalendarRide = {
  id: 1,
  date: new Date(2027, 2, 10),
  dateBis: null,
  type: 'standard',
  status: 'assigned',
  title: 'Testfahrt',
  time: '09:00',
  endTime: '11:00',
  fahrerId: 1,
  fahrzeugId: 1,
  driverName: 'Anna Test',
  createdByName: '',
  passengers: [],
  remarks: '',
  passengerCount: 1,
  hasDriver: true,
  isOverview: false,
}
const otherRide: CalendarRide = { ...ownRide, fahrerId: null, driverName: '', isOverview: true }

const asDriver = (ride: CalendarRide) => canManagePassengerChecksForRide(ride, false)
const asStaff = (ride: CalendarRide) => canManagePassengerChecksForRide(ride, true)

assertEqual(asDriver(ownRide), true, 'eigene Fahrt')
// The last check mark completes the ride. It has to be possible to take it back.
assertEqual(asDriver({ ...ownRide, status: 'completed' }), true, 'eigene Fahrt, alle abgehakt')
assertEqual(asDriver({ ...ownRide, driverName: '' }), true, 'Fahrerliste nicht geladen')
assertEqual(asDriver(otherRide), false, 'fremde Fahrt')
assertEqual(asDriver({ ...otherRide, status: 'completed' }), false, 'fremde abgeschlossene Fahrt')
assertEqual(asStaff({ ...ownRide, status: 'completed' }), true, 'Disposition')
assertEqual(asStaff({ ...ownRide, status: 'saved' }), false, 'Entwurf')
