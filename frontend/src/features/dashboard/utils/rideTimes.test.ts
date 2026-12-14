import {
  addDaysToDate,
  addMinutesInBerlin,
  getLegEnd,
  getPlannedRideEnd,
  getSeatIntervals,
  isOnFollowingDay,
  isSkippedByClockChange,
  toRideTimestamp,
} from './rideTimes.ts'

function assertEqual(actual: unknown, expected: unknown, label: string) {
  if (JSON.stringify(actual) !== JSON.stringify(expected)) {
    throw new Error(`${label}: erwartet ${JSON.stringify(expected)}, erhalten ${JSON.stringify(actual)}`)
  }
}

// Midnight: a time before the departure belongs to the following day.
assertEqual(isOnFollowingDay('23:40', '00:20'), true, 'Uhrzeit nach Mitternacht')
assertEqual(isOnFollowingDay('23:40', '23:55'), false, 'Uhrzeit vor Mitternacht')
assertEqual(isOnFollowingDay('09:00', '09:00'), false, 'Uhrzeit der Abfahrt')
assertEqual(isOnFollowingDay('', '00:20'), false, 'ohne Abfahrt kein Folgetag')
assertEqual(toRideTimestamp('2026-12-31', '23:40', '00:20'), '2027-01-01T00:20:00', 'Jahreswechsel')
assertEqual(toRideTimestamp('2026-07-16', '09:00', '10:15'), '2026-07-16T10:15:00', 'selber Tag')
assertEqual(toRideTimestamp('2026-07-16', '09:00', ''), null, 'leere Uhrzeit')
assertEqual(toRideTimestamp('2026-07-16', '09:00', '25:00'), null, 'ungültige Uhrzeit')
assertEqual(addDaysToDate('2028-02-28', 1), '2028-02-29', 'Schaltjahr')

// Real durations in Europe/Berlin, also on the days the clocks change.
assertEqual(addMinutesInBerlin('2026-07-16T10:00:00', 60), '2026-07-16T11:00:00', '60 Minuten')
assertEqual(addMinutesInBerlin('2026-07-16T23:30:00', 90), '2026-07-17T01:00:00', '90 Minuten über Mitternacht')
assertEqual(addMinutesInBerlin('2027-03-28T01:30:00', 60), '2027-03-28T03:30:00', 'Sommerzeit: eine Stunde fehlt')
assertEqual(addMinutesInBerlin('2027-03-28T01:00:00', 180), '2027-03-28T05:00:00', 'Sommerzeit: drei Stunden ab 01:00')
assertEqual(addMinutesInBerlin('2027-10-31T01:30:00', 60), '2027-10-31T02:30:00', 'Winterzeit: vor der doppelten Stunde')
assertEqual(addMinutesInBerlin('2027-10-31T02:30:00', 60), '2027-10-31T03:30:00', 'Winterzeit: doppelte Stunde zählt als Winterzeit')
assertEqual(addMinutesInBerlin('2027-10-31T01:00:00', 180), '2027-10-31T03:00:00', 'Winterzeit: drei Stunden ab 01:00')
assertEqual(isSkippedByClockChange('2027-03-28', '02:30'), true, 'die übersprungene Stunde')
assertEqual(isSkippedByClockChange('2027-03-28', '03:00'), false, 'nach der Umstellung')
assertEqual(isSkippedByClockChange('2027-10-31', '02:30'), false, 'die doppelte Stunde gibt es')
assertEqual(isSkippedByClockChange('2026-07-16', '02:30'), false, 'ein gewöhnlicher Tag')

// The planned end: the stated end, otherwise at least the standard duration and until the last passenger is out.
const departure = '2026-07-16T09:00:00'
assertEqual(getPlannedRideEnd(departure, '2026-07-16T09:30:00', [], 60), '2026-07-16T09:30:00', 'angegebene Endzeit gilt')
assertEqual(getPlannedRideEnd(departure, null, [], 60), '2026-07-16T10:00:00', 'Standarddauer ab Abfahrt')
assertEqual(
  getPlannedRideEnd(departure, null, [{ pickup: '2026-07-16T09:10:00', appointment: '2026-07-16T09:40:00', dropOff: null }], 60),
  '2026-07-16T10:00:00',
  'Termin vor dem Ende der Standarddauer',
)
assertEqual(
  getPlannedRideEnd(departure, null, [
    { pickup: '2026-07-16T09:10:00', appointment: '2026-07-16T09:40:00', dropOff: null },
    { pickup: '2026-07-16T12:00:00', appointment: null, dropOff: '2026-07-16T12:30:00' },
  ], 60),
  '2026-07-16T12:30:00',
  'bis zum Ende der Rückfahrt',
)
assertEqual(
  getPlannedRideEnd(departure, null, [{ pickup: '2026-07-16T12:00:00', appointment: null, dropOff: null }], 45),
  '2026-07-16T12:45:00',
  'ohne Ausstieg Standarddauer ab der Abholung',
)
assertEqual(
  getPlannedRideEnd('2026-07-16T23:40:00', null, [{ pickup: '2026-07-16T23:50:00', appointment: null, dropOff: '2026-07-17T00:20:00' }], 30),
  '2026-07-17T00:20:00',
  'über Mitternacht',
)
assertEqual(getLegEnd({ pickup: null, appointment: null, dropOff: null }, 60), null, 'ein Abschnitt ohne Zeiten hat kein Ende')

// Seats: from the pickup until the drop-off or the appointment, without them until the way back or the end.
assertEqual(
  getSeatIntervals([
    { pickup: '2026-07-16T12:00:00', appointment: null, dropOff: null },
    { pickup: '2026-07-16T09:10:00', appointment: '2026-07-16T09:40:00', dropOff: null },
  ], departure, '2026-07-16T13:00:00'),
  [
    { start: '2026-07-16T09:10:00', end: '2026-07-16T09:40:00' },
    { start: '2026-07-16T12:00:00', end: '2026-07-16T13:00:00' },
  ],
  'Hin- und Rückfahrt getrennt',
)
assertEqual(
  getSeatIntervals([
    { pickup: '2026-07-16T09:10:00', appointment: null, dropOff: null },
    { pickup: '2026-07-16T12:00:00', appointment: null, dropOff: '2026-07-16T12:30:00' },
  ], departure, '2026-07-16T13:00:00'),
  [
    { start: '2026-07-16T09:10:00', end: '2026-07-16T12:00:00' },
    { start: '2026-07-16T12:00:00', end: '2026-07-16T12:30:00' },
  ],
  'ohne Ausstieg bis zur Rückfahrt',
)
assertEqual(
  getSeatIntervals([{ pickup: null, appointment: null, dropOff: null }], departure, '2026-07-16T10:00:00'),
  [{ start: departure, end: '2026-07-16T10:00:00' }],
  'ohne Zeiten die ganze Fahrt',
)
