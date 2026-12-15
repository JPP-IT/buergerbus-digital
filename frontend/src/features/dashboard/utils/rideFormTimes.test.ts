import {
  chooseFollowingDay,
  createEmptyPassenger,
  createInitialRideForms,
  getDepartureTime,
  getPassengerLegs,
  getPassengerTimestamps,
  getPlannedEndOfForm,
  hasPassengerDraftContent,
  isPassengerTimeOnFollowingDay,
  isRideEndOnFollowingDay,
  setPassengerReturnTrip,
} from './rideFormUtils.ts'
import {
  formatReturnTrip,
  formatRideClockTime,
  formatTimeLabels,
  getPassengerTimeLabels,
  getRideTimeLabels,
  hasReturnTrips,
} from './rideTimeLabels.ts'

function assertEqual(actual: unknown, expected: unknown, label: string) {
  if (JSON.stringify(actual) !== JSON.stringify(expected)) {
    throw new Error(`${label}: erwartet ${JSON.stringify(expected)}, erhalten ${JSON.stringify(actual)}`)
  }
}

const passenger = {
  ...createEmptyPassenger(1),
  name: 'Ada Muster',
  pickupAddress: 'Lindenweg 1',
  destinationAddress: 'Praxis Dr. Berg',
  time: '09:10',
  appointmentTime: '09:40',
}
const ride = { ...createInitialRideForms().standard, date: '2026-07-16', passengers: [passenger] }

// Abfahrt: as entered, otherwise the first pickup.
assertEqual(getDepartureTime(ride), '09:10', 'Abfahrt ist die erste Abholung')
assertEqual(getDepartureTime({ ...ride, departureTime: '08:50' }), '08:50', 'angegebene Abfahrt')
assertEqual(getDepartureTime({ ...ride, passengers: [createEmptyPassenger(1)] }), '', 'ohne Abholung keine Abfahrt')
// A ride without departure and pickup has no departure, also with an appointment: it is saved only as a draft.
assertEqual(
  getDepartureTime({ ...ride, passengers: [{ ...createEmptyPassenger(1), appointmentTime: '10:00' }] }),
  '',
  'ein Termin allein gibt keine Abfahrt',
)

// The way back starts where the way there ended and leads back to the pickup.
const withReturn = setPassengerReturnTrip(passenger, true)
assertEqual(
  [withReturn.hasReturnTrip, withReturn.returnPickupAddress, withReturn.returnDestinationAddress],
  [true, 'Praxis Dr. Berg', 'Lindenweg 1'],
  'Rückfahrt vorbelegt',
)
assertEqual(
  setPassengerReturnTrip({ ...passenger, returnPickupAddress: 'Apotheke' }, true).returnPickupAddress,
  'Apotheke',
  'eingegebener Abholort bleibt',
)
assertEqual(setPassengerReturnTrip(withReturn, false).hasReturnTrip, false, 'Rückfahrt abgewählt')
assertEqual(hasPassengerDraftContent({ ...createEmptyPassenger(2), hasReturnTrip: true }), true, 'Rückfahrt ist Inhalt')
assertEqual(hasPassengerDraftContent({ ...createEmptyPassenger(2), appointmentTime: '10:00' }), true, 'Termin ist Inhalt')

// The times as the server receives them, across midnight too.
const backHome = { ...withReturn, returnTime: '12:00', returnEndTime: '12:30' }
assertEqual(getPassengerTimestamps(backHome, '2026-07-16', '09:10'), {
  pickup: '2026-07-16T09:10:00',
  appointment: '2026-07-16T09:40:00',
  dropOff: null,
  returnPickup: '2026-07-16T12:00:00',
  returnArrival: '2026-07-16T12:30:00',
}, 'Zeiten einer Rückfahrt')
assertEqual(
  getPassengerTimestamps({ ...passenger, time: '23:50', appointmentTime: null, endTime: '00:20' }, '2026-12-31', '23:40').dropOff,
  '2027-01-01T00:20:00',
  'Ausstieg nach Mitternacht',
)
assertEqual(
  getPassengerTimestamps({ ...backHome, hasReturnTrip: false }, '2026-07-16', '09:10').returnPickup,
  null,
  'abgewählte Rückfahrt wird nicht gesendet',
)
assertEqual(getPassengerLegs(backHome, '2026-07-16', '09:10').length, 2, 'Hin- und Rückfahrt')
assertEqual(getPassengerLegs(withReturn, '2026-07-16', '09:10').length, 1, 'Rückfahrt ohne Zeiten zählt noch nicht')

// The planned end shown in the form, as the server computes it.
assertEqual(getPlannedEndOfForm(ride, 60), '2026-07-16T10:10:00', 'Standarddauer ab Abfahrt')
assertEqual(getPlannedEndOfForm({ ...ride, passengers: [backHome] }, 60), '2026-07-16T12:30:00', 'bis zum Ende der Rückfahrt')
assertEqual(getPlannedEndOfForm({ ...ride, endTime: '11:00' }, 60), '2026-07-16T11:00:00', 'angegebene Endzeit')
assertEqual(getPlannedEndOfForm({ ...ride, departureTime: '23:30', endTime: '00:30' }, 60), '2026-07-17T00:30:00', 'Endzeit am Folgetag')
assertEqual(getPlannedEndOfForm({ ...ride, date: '' }, 60), null, 'ohne Datum')
assertEqual(
  getPlannedEndOfForm({ ...ride, departureTime: '08:00', endTime: '08:30', endOnFollowingDay: true }, 60),
  '2026-07-17T08:30:00',
  'Endzeit ausdrücklich am Folgetag',
)

// The day of a time can be chosen; a choice that matches the rule is not kept.
const longRide = { ...ride, departureTime: '08:00', endTime: '08:30' }
const endNextDay = chooseFollowingDay(longRide, 'rideEnd', true)
assertEqual([endNextDay.endOnFollowingDay, isRideEndOnFollowingDay(endNextDay)], [true, true], 'Ende am Folgetag gewählt')
assertEqual(chooseFollowingDay(endNextDay, 'rideEnd', false).endOnFollowingDay, null, 'zurück zur Regel')
const overnightRide = { ...ride, departureTime: '23:40', endTime: '00:30' }
assertEqual(isRideEndOnFollowingDay(overnightRide), true, 'Ende nach Mitternacht')
assertEqual(chooseFollowingDay(overnightRide, 'rideEnd', true).endOnFollowingDay, null, 'Folgetag nach der Regel wird nicht gespeichert')
const returnNextDay = chooseFollowingDay(
  { ...endNextDay, passengers: [backHome] },
  { passengerId: backHome.id, field: 'returnTime' },
  true,
)
assertEqual(returnNextDay.passengers[0].followingDay, { returnTime: true }, 'Rückfahrt am Folgetag gewählt')
assertEqual(isPassengerTimeOnFollowingDay(returnNextDay.passengers[0], 'returnTime', '08:00'), true, 'Rückfahrt am Folgetag')
assertEqual(
  getPassengerTimestamps(returnNextDay.passengers[0], '2026-07-16', '08:00').returnPickup,
  '2026-07-17T12:00:00',
  'Rückfahrt am Folgetag wird so gesendet',
)
assertEqual(
  chooseFollowingDay(returnNextDay, { passengerId: backHome.id, field: 'returnTime' }, false).passengers[0].followingDay,
  {},
  'Rückfahrt zurück am Fahrtdatum',
)

// Labels in the day view.
assertEqual(formatRideClockTime('00:20', '23:40'), '00:20 Uhr (Folgetag)', 'Folgetag kenntlich')
assertEqual(formatRideClockTime('', '23:40'), '', 'leere Uhrzeit')
assertEqual(formatRideClockTime('08:30', '08:00', true), '08:30 Uhr (Folgetag)', 'ausdrücklich am Folgetag')
assertEqual(
  formatTimeLabels(getPassengerTimeLabels({ ...passenger, followingDay: { appointmentTime: true } }, '09:10')),
  'Abholung 09:10 Uhr · Termin/Ankunft 09:40 Uhr (Folgetag)',
  'Termin am Folgetag',
)
assertEqual(
  formatTimeLabels(getPassengerTimeLabels({ ...passenger, endTime: '09:35' }, '09:10')),
  'Abholung 09:10 Uhr · Termin/Ankunft 09:40 Uhr · Ausstieg 09:35 Uhr',
  'Zeitarten je Fahrgast',
)
assertEqual(
  formatReturnTrip(backHome, '09:10'),
  'Praxis Dr. Berg → Lindenweg 1, Abholung Rückfahrt 12:00 Uhr · Ankunft Rückfahrt 12:30 Uhr',
  'Rückfahrt mit Ort und Zeit',
)
assertEqual(formatReturnTrip(passenger, '09:10'), '', 'ohne Rückfahrt')

const calendarRide = { date: new Date(2026, 6, 16), time: '09:00', endTime: null, plannedEnd: '2026-07-16T10:00:00', passengers: [backHome] }
assertEqual(
  formatTimeLabels(getRideTimeLabels(calendarRide)),
  'Abfahrt 09:00 Uhr · Ende ca. 10:00 Uhr, geplant',
  'geplantes Ende ohne Endzeit',
)
assertEqual(
  formatTimeLabels(getRideTimeLabels({ ...calendarRide, time: '23:40', plannedEnd: '2026-07-17T00:40:00' })),
  'Abfahrt 23:40 Uhr · Ende ca. 00:40 Uhr (Folgetag), geplant',
  'geplantes Ende am Folgetag',
)
assertEqual(
  formatTimeLabels(getRideTimeLabels({ ...calendarRide, endTime: '11:15' })),
  'Abfahrt 09:00 Uhr · Ende 11:15 Uhr',
  'angegebene Endzeit',
)
assertEqual(
  formatTimeLabels(getRideTimeLabels({ ...calendarRide, endTime: '09:30', endOnFollowingDay: true })),
  'Abfahrt 09:00 Uhr · Ende 09:30 Uhr (Folgetag)',
  'Endzeit nach mehr als 24 Stunden',
)
assertEqual(hasReturnTrips(calendarRide), true, 'Fahrt mit Rückfahrt')
assertEqual(hasReturnTrips({ passengers: [passenger] }), false, 'Fahrt ohne Rückfahrt')
