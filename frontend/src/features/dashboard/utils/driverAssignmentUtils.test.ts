import type { CalendarRide } from '../../../types/DashboardRide'
import { canManagePassengerChecksForRide, canToggleDriverAssignmentForRide, describeSelfAssignment, isDriverOfRide, isRideAssignedToDriver } from './driverAssignmentUtils.ts'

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

// F18: which rides have a button for the driver, and whether it says "Anmelden" or "Abmelden".
const buttonFor = (ride: CalendarRide, driver: number | null = 1) =>
  !canToggleDriverAssignmentForRide(ride, driver) ? 'none' : isRideAssignedToDriver(ride, driver) ? 'Abmelden' : 'Anmelden'
const openRide: CalendarRide = { ...ownRide, status: 'open', fahrerId: null, driverName: '', hasDriver: false, isOverview: true }

assertEqual(buttonFor(openRide), 'Anmelden', 'offene Fahrt')
// A theme ride is "theme" as soon as somebody drives it, see mapBackendStatusToRideStatus.
const takenThemeRide: CalendarRide = { ...ownRide, type: 'theme', status: 'theme' }
assertEqual(buttonFor({ ...openRide, type: 'theme' }), 'Anmelden', 'offene Themenfahrt')
assertEqual(buttonFor(ownRide), 'Abmelden', 'eigene Fahrt')
assertEqual(buttonFor(takenThemeRide), 'Abmelden', 'eigene Themenfahrt')
assertEqual(buttonFor({ ...ownRide, driverName: '' }), 'Abmelden', 'eigene Fahrt, Name nicht geladen')
// Somebody who is no driver is not taken for the driver of a ride whose driver is not known either.
assertEqual(buttonFor(otherRide, null), 'none', 'kein Fahrer')
assertEqual(buttonFor({ ...ownRide, fahrerId: 2 }), 'none', 'Fahrt eines anderen Fahrers mit demselben Namen')
assertEqual(buttonFor({ ...takenThemeRide, fahrerId: null, driverName: '', isOverview: true }), 'none', 'Themenfahrt eines anderen Fahrers')
// The server lets nobody take over a ride that still has a driver.
assertEqual(buttonFor({ ...openRide, fahrerId: 8, hasInactiveDriver: true }), 'none', 'Fahrer nicht mehr aktiv')
assertEqual(buttonFor({ ...openRide, status: 'saved' }), 'none', 'Entwurf')
assertEqual(buttonFor({ ...openRide, type: 'theme', status: 'saved' }), 'none', 'Entwurf einer Themenfahrt')
assertEqual(buttonFor({ ...openRide, type: 'theme', status: 'completed' }), 'none', 'abgeschlossene Themenfahrt ohne Fahrer')
assertEqual(buttonFor({ ...ownRide, status: 'completed' }), 'none', 'eigene abgeschlossene Fahrt')
assertEqual(buttonFor({ ...openRide, type: 'rental', status: 'rental' }), 'none', 'Vermietung')
// Whose ride it is does not depend on whether it is over.
assertEqual([ownRide, { ...ownRide, status: 'completed' as const }, openRide, { ...ownRide, fahrerId: 2 }].map((ride) => isDriverOfRide(ride, 1)).join(), 'true,true,false,false', 'wer fährt')
assertEqual(isDriverOfRide(openRide, null), false, 'wer fährt, kein Fahrer')

// F15: after "Anmelden" the driver is told which ride is now theirs, because in the filter "Offene Fahrten" it
// leaves the list at once.
assertEqual(describeSelfAssignment(ownRide, true), 'Du fährst am Mittwoch, 10.03. um 09:00 Uhr: Testfahrt.', 'assigned')
assertEqual(describeSelfAssignment(ownRide, false), 'Du bist am Mittwoch, 10.03. um 09:00 Uhr abgemeldet: Testfahrt.', 'given back')
assertEqual(describeSelfAssignment({ ...ownRide, time: '' }, true), 'Du fährst am Mittwoch, 10.03.: Testfahrt.', 'without a time')
