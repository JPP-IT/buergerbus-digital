import type { CalendarRide } from '../../../types/DashboardRide'
import { canManagePassengerChecksForRide, describeMissedAnswer, describeOpenSelfAssignment, describeSelfAssignment } from './driverAssignmentUtils.ts'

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
  version: '1',
  changedAt: null,
  changedByName: null,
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

// F15: after "Anmelden" the driver is told which ride is now theirs, because in the filter "Offene Fahrten" it
// leaves the list at once.
assertEqual(describeSelfAssignment(ownRide, true), 'Du fährst am Mittwoch, 10.03. um 09:00 Uhr: Testfahrt.', 'assigned')
assertEqual(describeSelfAssignment(ownRide, false), 'Du bist am Mittwoch, 10.03. um 09:00 Uhr abgemeldet: Testfahrt.', 'given back')
assertEqual(describeSelfAssignment({ ...ownRide, time: '' }, true), 'Du fährst am Mittwoch, 10.03.: Testfahrt.', 'without a time')
assertEqual(describeOpenSelfAssignment(ownRide), 'Du bist am Mittwoch, 10.03. um 09:00 Uhr noch nicht angemeldet: Testfahrt.', 'asked about an overlap')

// F18: the day was closed before the answer came.
assertEqual(describeMissedAnswer(ownRide, 'Du bist schon eingeplant.', true),
  'Du bist am Mittwoch, 10.03. um 09:00 Uhr noch nicht angemeldet: Testfahrt. Du bist schon eingeplant. Öffne den Tag noch einmal, wenn du die Fahrt trotzdem übernehmen möchtest.', 'a question nobody saw')
assertEqual(describeMissedAnswer(ownRide, 'Fahrt wurde nicht gefunden.', false), 'Testfahrt am Mittwoch, 10.03. um 09:00 Uhr: Fahrt wurde nicht gefunden.', 'a refusal nobody saw')
