import type { CalendarRide, PassengerForm } from '../../../types/DashboardRide'
import { getNextDayLimit, getRideDestination, getRideStart, moveDay, renamePassenger, toPassengerWriteDto } from './rideEditing.ts'
import { hasPassengerDraftContent } from './rideFormUtils.ts'

function assertEqual(actual: unknown, expected: unknown, label: string) {
  if (JSON.stringify(actual) !== JSON.stringify(expected)) {
    throw new Error(`${label}: expected ${JSON.stringify(expected)}, received ${JSON.stringify(actual)}`)
  }
}

const day = '2026-12-16'
const next = '2026-12-17'

function stored(id: number, time: string, changes: Partial<PassengerForm> = {}): PassengerForm {
  return {
    id,
    sourceGuestId: null,
    name: 'Anna Maria Test',
    phone: '',
    pickupAddress: 'Testweg 1',
    destinationAddress: 'Rathaus',
    time,
    endTime: null,
    stored: {
      id,
      fahrgastId: null,
      vorname: 'Anna Maria',
      nachname: 'Test',
      name: 'Anna Maria Test',
      time,
      endTime: null,
      endsOnRideEndDate: false,
      startzeit: time ? `${day}T${time}:00` : null,
      endzeit: null,
    },
    ...changes,
  }
}

function added(time: string, changes: Partial<PassengerForm> = {}): PassengerForm {
  return { ...stored(1, time, changes), stored: undefined }
}

function ride(start: string, ...passengers: PassengerForm[]) {
  return { date: new Date(2026, 11, 16), passengers, stored: { start: `${day}T${start}:00`, destination: 'Rathaus' } } as CalendarRide
}

// The start has no field of its own in the form.
const first = stored(7, '09:00')
const second = stored(8, '10:00')
const loaded = ride('09:00', first, second)
const start = (passengers: PassengerForm[], from: CalendarRide | null = loaded, date = day) => getRideStart(passengers, date, from)
assertEqual(start([added('09:30'), added('08:15')], null), `${day}T08:15:00`, 'neue Fahrt: erste Abholung')
assertEqual(start([added('')], null), `${day}T00:00:00`, 'neue Fahrt ohne Abholzeit')
assertEqual(start([first, second, added('11:00')]), `${day}T09:00:00`, 'späterer Fahrgast dazu')
assertEqual(start([first, second, added('08:30')]), `${day}T08:30:00`, 'früherer Fahrgast dazu')
assertEqual(start([second]), `${day}T09:00:00`, 'erster Fahrgast entfernt')
assertEqual(start([{ ...first, time: '09:30' }, second]), `${day}T09:30:00`, 'erste Abholung verschoben')
assertEqual(start([first, { ...second, time: '10:30' }]), `${day}T09:00:00`, 'andere Abholung verschoben')
assertEqual(start([]), `${day}T09:00:00`, 'alle entfernt')
assertEqual(start([added('09:45')]), `${day}T09:45:00`, 'alle ersetzt')
assertEqual(start([first, second], loaded, '2027-01-04'), '2027-01-04T09:00:00', 'nur das Datum geändert')
const withApproach = ride('08:45', first, second)
assertEqual(start([first, second, added('11:00')], withApproach), `${day}T08:45:00`, 'Beginn vor der ersten Abholung bleibt')
const lateStart = ride('09:15', first, second)
assertEqual(start([first, second], lateStart), `${day}T09:00:00`, 'Beginn nach der ersten Abholung wird berichtigt')
const draft = ride('00:00', stored(7, ''))
assertEqual(start([stored(7, '')], draft), `${day}T00:00:00`, 'Entwurf ohne Zeiten')
assertEqual(start([{ ...stored(7, ''), time: '09:00' }], draft), `${day}T09:00:00`, 'Entwurf bekommt eine Zeit')

// Pickups after midnight belong to the next day, which the form does not show.
const late = stored(7, '23:30')
const getsOut = { endTime: '00:40', endsOnRideEndDate: true }
const afterMidnight = stored(8, '00:15', getsOut)
afterMidnight.stored = { ...afterMidnight.stored!, ...getsOut, startzeit: '2026-12-17T00:15:00', endzeit: '2026-12-17T00:40:00' }
const nightRide = ride('23:30', late, afterMidnight)
assertEqual(start([late, afterMidnight], nightRide), `${day}T23:30:00`, 'Fahrt über Mitternacht')
const nightEnd = '2026-12-17T01:00:00'
assertEqual(getNextDayLimit([late], day, nightEnd, null), '01:00', 'neue Fahrt über Mitternacht')
assertEqual(getNextDayLimit([added('00:15')], day, nightEnd, null), '', 'neue Fahrt ohne Abholung vor Mitternacht')
assertEqual(getNextDayLimit([late], day, '2026-12-17T07:00:00', null), '07:00', 'neue Fahrt bis zum Morgen')
assertEqual(getNextDayLimit([added('17:30'), added('18:00')], day, '2026-12-17T17:45:00', null), '', 'neue Fahrt bis zum nächsten Abend')
assertEqual(getNextDayLimit([late], day, nightEnd, draft), '01:00', 'Entwurf ohne Beginn')
assertEqual(getNextDayLimit([], day, nightEnd, nightRide), '12:15', 'Mitte zwischen Ende und Beginn der geladenen Fahrt')
assertEqual(getNextDayLimit([late], day, `${day}T23:50:00`, nightRide), '', 'endet am selben Tag')
assertEqual(getNextDayLimit([late], day, '2026-12-18T01:00:00', nightRide), '', 'endet erst am übernächsten Tag')
assertEqual(getNextDayLimit([late], day, null, nightRide), '', 'ohne Ende')
// Longer than a day.
assertEqual(getNextDayLimit([added('14:00')], day, '2026-12-17T12:00:00', ride('08:00')), '', 'zwei Tage')
assertEqual(getNextDayLimit([late], day, nightEnd, ride('00:30')), '01:00', 'Fahrt begann nach Mitternacht und beginnt jetzt davor')
assertEqual(getNextDayLimit([added('00:20')], day, nightEnd, ride('00:30')), '', 'beginnt weiter nach Mitternacht')
const nightStart = (passengers: PassengerForm[]) => getRideStart(passengers, day, nightRide, '12:15')
assertEqual(nightStart([late, afterMidnight, added('00:30')]), `${day}T23:30:00`, 'Fahrgast nach Mitternacht dazu')
assertEqual(nightStart([late, { ...afterMidnight, time: '00:20' }]), `${day}T23:30:00`, 'Abholung nach Mitternacht verschoben')
assertEqual(nightStart([{ ...late, time: '00:05' }, afterMidnight]), `${day}T23:30:00`, 'erste Abholung erst nach Mitternacht')
assertEqual(nightStart([late, afterMidnight, added('22:45')]), `${day}T22:45:00`, 'früherer Fahrgast am Abend')

assertEqual(getRideDestination([added('', { destinationAddress: 'Klinik' }), added('')], null), 'Klinik', 'neue Fahrt: Ziel des ersten')
assertEqual(getRideDestination([added('', { destinationAddress: 'Klinik' }), added('', { destinationAddress: '' })], null), 'Klinik', 'neue Fahrt, ein Ziel fehlt noch')
assertEqual(getRideDestination([added('', { destinationAddress: '' }), added('', { destinationAddress: 'Klinik' })], null), 'Klinik', 'neue Fahrt, erstes Ziel fehlt noch')
assertEqual(getRideDestination([], null), '', 'neue Fahrt ohne Fahrgäste')
assertEqual(getRideDestination([added('', { destinationAddress: 'Klinik' }), stored(7, '', { destinationAddress: ' rathaus ' })], loaded), 'Rathaus', 'jemand fährt noch dorthin')
assertEqual(getRideDestination([stored(7, '', { destinationAddress: 'Klinik' })], loaded), 'Klinik', 'niemand fährt mehr dorthin')
assertEqual(getRideDestination([], loaded), 'Rathaus', 'alle entfernt: Ziel bleibt')
// Deleting a regular passenger empties the addresses in the ride.
const deleted = stored(7, '', { destinationAddress: '' })
const toClinic = stored(8, '', { destinationAddress: 'Klinik' })
const withoutAddress = ride('09:00', deleted, toClinic)
assertEqual(getRideDestination([deleted, { ...toClinic, phone: '123' }], withoutAddress), 'Rathaus', 'nur die Telefonnummer geändert')
assertEqual(getRideDestination([deleted, { ...toClinic, destinationAddress: 'Bahnhof' }], withoutAddress), 'Bahnhof', 'ein Ziel geändert')
assertEqual(getRideDestination([toClinic], withoutAddress), 'Klinik', 'Fahrgast ohne Ziel entfernt')
assertEqual(getRideDestination([added('', { destinationAddress: 'Klinik' })], ride('09:00')), 'Klinik', 'Entwurf bekommt den ersten Fahrgast')

// The form always shows at least one row, in a theme ride with the destination of the ride.
const emptyRow = { name: '', pickupAddress: '', destinationAddress: 'Marktplatz' }
assertEqual(hasPassengerDraftContent(added('', emptyRow), 'theme'), false, 'leere Zeile einer Themenfahrt')
assertEqual(hasPassengerDraftContent(added('', { ...emptyRow, name: 'Anna' }), 'theme'), true, 'Fahrgast einer Themenfahrt')
for (const change of [{ phone: '1' }, { pickupAddress: 'Weg' }, { time: '09:00' }, { endTime: '10:00' }, { hatBegleitperson: true }, { hilfsmittel: 'Rollator' }]) {
  assertEqual(hasPassengerDraftContent(added('', { ...emptyRow, ...change }), 'theme'), true, 'nur ein Feld')
}
assertEqual(hasPassengerDraftContent(added('', emptyRow), 'standard'), true, 'nur das Ziel eingetragen')
assertEqual(hasPassengerDraftContent(added('', { ...emptyRow, destinationAddress: ' ' }), 'standard'), false, 'leere Zeile')

const write = (passenger: PassengerForm, date = day) => toPassengerWriteDto(passenger, date, date, loaded)
assertEqual(write(afterMidnight), {
  id: 8,
  fahrgastId: null,
  vorname: 'Anna Maria',
  nachname: 'Test',
  adresse: null,
  telefonnummer: null,
  alsStammgastSpeichern: false,
  hatBegleitperson: false,
  hilfsmittel: null,
  abholadresse: 'Testweg 1',
  zieladresse: 'Rathaus',
  startzeit: '2026-12-17T00:15:00',
  endzeit: '2026-12-17T00:40:00',
  reihenfolge: null,
  status: null,
}, 'unverändert')
const times = ({ startzeit, endzeit }: ReturnType<typeof write>) => [startzeit, endzeit]
assertEqual(times(write(afterMidnight, '2026-12-20')), ['2026-12-21T00:15:00', '2026-12-21T00:40:00'], 'Zeiten ziehen mit dem Datum um')
assertEqual(times(write({ ...afterMidnight, time: '22:00' })), [`${day}T22:00:00`, '2026-12-17T00:40:00'], 'neue Abholzeit, der Ausstieg bleibt')
assertEqual(times(write(stored(7, ''))), [null, null], 'ohne Abholzeit')
const writeNight = (passenger: PassengerForm) => times(toPassengerWriteDto(passenger, day, next, nightRide, '12:15'))
assertEqual(writeNight({ ...afterMidnight, time: '00:20' }), ['2026-12-17T00:20:00', '2026-12-17T00:40:00'], 'andere Zeit nach Mitternacht')
assertEqual(writeNight({ ...afterMidnight, endTime: '00:50' }), ['2026-12-17T00:15:00', '2026-12-17T00:50:00'], 'anderer Ausstieg')
assertEqual(writeNight({ ...afterMidnight, endTime: '' }), ['2026-12-17T00:15:00', null], 'Ausstieg entfernt')
assertEqual(writeNight(added('23:45', { endTime: '23:55' })), [`${day}T23:45:00`, `${day}T23:55:00`], 'Ausstieg vor Mitternacht')
assertEqual(writeNight(added('23:45', { endTime: '00:10' })), [`${day}T23:45:00`, '2026-12-17T00:10:00'], 'Ausstieg nach Mitternacht')
assertEqual(writeNight(added('00:20', { endTime: '00:30' })), ['2026-12-17T00:20:00', '2026-12-17T00:30:00'], 'beides nach Mitternacht')
assertEqual(writeNight(added('', { endTime: '00:30', endsOnRideEndDate: true })), [null, '2026-12-17T00:30:00'], 'Ausstieg am Enddatum ohne Abholzeit')
assertEqual(times(write(added('09:00', { endTime: '08:30' }))), [`${day}T09:00:00`, `${day}T08:30:00`], 'Ausstieg vor dem Einstieg lehnt der Server ab')
assertEqual(writeNight(added('01:00')), ['2026-12-17T01:00:00', null], 'Abholung am Ende der Fahrt')
// The server refuses this one. On the first day it would move the start of the ride by almost a day.
assertEqual(writeNight(added('01:05')), ['2026-12-17T01:05:00', null], 'nach dem Ende der Fahrt')
assertEqual(writeNight(added('20:00')), [`${day}T20:00:00`, null], 'am Abend davor')
assertEqual(writeNight(added('')), [null, null], 'nachts ohne Abholzeit')
const name = ({ id, vorname, nachname }: ReturnType<typeof write>) => [id, vorname, nachname]
assertEqual(name(write(stored(7, '', { name: 'Anna Maria Neu' }))), [7, 'Anna Maria', 'Neu'], 'Nachname berichtigt')
assertEqual(name(write(stored(7, '', { name: ' Anne  Marie Test ' }))), [7, 'Anne Marie', 'Test'], 'Vorname berichtigt')
assertEqual(name(write(stored(7, '', { name: 'Anna Mariana Neu' }))), [7, 'Anna', 'Mariana Neu'], 'anderer Name')
assertEqual(name(write(stored(7, '', { name: 'Berta Test' }))), [7, 'Berta', 'Test'], 'anderer Vorname')
assertEqual(name(write(stored(7, '', { name: 'Berta von der Test' }))), [7, 'Berta', 'von der Test'], 'Nachname ist nur das Ende des neuen')
assertEqual(name(write(stored(7, '', { name: 'Test' }))), [7, 'Test', 'Test'], 'nur noch ein Name')
assertEqual(name(write(added(''))), [null, 'Anna', 'Maria Test'], 'neuer Fahrgast')
const guest = write(added('', { name: ' Cora ', sourceGuestId: 5, phone: ' 123 ', saveAsGuest: true }))
assertEqual([guest.vorname, guest.nachname, guest.fahrgastId, guest.telefonnummer, guest.alsStammgastSpeichern, guest.adresse],
  ['Cora', 'Cora', 5, '123', true, 'Testweg 1'], 'Angaben für den Stammgast')

const regular = stored(7, '', { sourceGuestId: 5 })
regular.stored!.fahrgastId = 5
const renamed = renamePassenger(regular, 'Anna Maria Tes')
assertEqual([renamed.name, renamed.sourceGuestId], ['Anna Maria Tes', null], 'anderer Name ist kein Stammgast')
assertEqual(renamePassenger(renamed, 'Anna Maria Test').sourceGuestId, 5, 'zurückgetippt')
assertEqual(renamePassenger(renamed, 'Anna Maria Test ').sourceGuestId, 5, 'Leerzeichen am Ende')
assertEqual(renamePassenger(added('', { sourceGuestId: 5 }), 'Neu').sourceGuestId, null, 'neuer Fahrgast umbenannt')

assertEqual(moveDay('2026-12-17', day, '2026-12-31'), '2027-01-01', 'Enddatum zieht mit')
assertEqual(moveDay(day, day, '2026-12-01'), '2026-12-01', 'Enddatum zieht zurück')
assertEqual(moveDay('2027-03-28T00:15:00', '2027-03-27', '2027-03-28'), '2027-03-29T00:15:00', 'Beginn der Sommerzeit')
// The date field is empty or far in the past while somebody types a date. The year can even get a digit too many.
assertEqual(moveDay('', day, '2026-12-17'), '', 'ohne Enddatum')
assertEqual(moveDay('2026-12-17', day, '20266-12-16'), '2026-12-17', 'Jahr mit fünf Ziffern')
assertEqual(moveDay('2026-12-17', '20266-12-16', day), day, 'Jahr berichtigt')
assertEqual(moveDay('2026-12-17', day, ''), '2026-12-17', 'Datum gelöscht')
assertEqual(moveDay('2026-12-17', '', '2027-01-04'), '2027-01-04', 'Datum nach dem Löschen eingegeben')
assertEqual(moveDay(moveDay('2026-12-17', day, '0002-12-16'), '0002-12-16', '2027-01-04'), '2027-01-05', 'Jahr wird getippt')
