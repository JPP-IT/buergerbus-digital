import type { CalendarRide } from '../../../types/DashboardRide'
import { canManagePassengerChecksForRide, canToggleDriverAssignmentForRide, describeMissedAnswer, describeOpenSelfAssignment, describeSelfAssignment, isRideAssignedToDriver } from './driverAssignmentUtils.ts'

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
const buttonFor = (ride: CalendarRide, driver = 'Anna Test') =>
  !canToggleDriverAssignmentForRide(ride, driver) ? 'none' : isRideAssignedToDriver(ride, driver) ? 'Abmelden' : 'Anmelden'
const openRide: CalendarRide = { ...ownRide, status: 'open', fahrerId: null, driverName: '', hasDriver: false, isOverview: true }

assertEqual(buttonFor(openRide), 'Anmelden', 'offene Fahrt')
// A theme ride is "theme" as soon as somebody drives it, see mapBackendStatusToRideStatus.
const takenThemeRide: CalendarRide = { ...ownRide, type: 'theme', status: 'theme' }
assertEqual(buttonFor({ ...openRide, type: 'theme' }), 'Anmelden', 'offene Themenfahrt')
assertEqual(buttonFor(ownRide), 'Abmelden', 'eigene Fahrt')
assertEqual(buttonFor(takenThemeRide), 'Abmelden', 'eigene Themenfahrt')
assertEqual(buttonFor(ownRide, ' anna test '), 'Abmelden', 'eigene Fahrt, Name anders geschrieben')
// Without a name nobody is taken for the driver of a ride whose driver is not known either.
assertEqual(buttonFor({ ...ownRide, driverName: '' }, ''), 'none', 'Name nicht geladen')
assertEqual(buttonFor({ ...otherRide, driverName: 'Bert Test' }), 'none', 'Fahrt eines anderen Fahrers')
assertEqual(buttonFor({ ...takenThemeRide, fahrerId: null, driverName: '', isOverview: true }), 'none', 'Themenfahrt eines anderen Fahrers')
assertEqual(buttonFor({ ...openRide, status: 'saved' }), 'none', 'Entwurf')
assertEqual(buttonFor({ ...openRide, type: 'theme', status: 'saved' }), 'none', 'Entwurf einer Themenfahrt')
assertEqual(buttonFor({ ...openRide, type: 'theme', status: 'completed' }), 'none', 'abgeschlossene Themenfahrt ohne Fahrer')
assertEqual(buttonFor({ ...ownRide, status: 'completed' }), 'none', 'eigene abgeschlossene Fahrt')
assertEqual(buttonFor({ ...openRide, type: 'rental', status: 'rental' }), 'none', 'Vermietung')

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
