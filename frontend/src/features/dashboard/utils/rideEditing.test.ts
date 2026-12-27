import type { CalendarRide, PassengerForm } from '../../../types/DashboardRide'
import { getRideDestination, moveDay, renamePassenger, toPassengerWriteDto } from './rideEditing.ts'
import { createEmptyPassenger, hasPassengerDraftContent } from './rideFormUtils.ts'

function assertEqual(actual: unknown, expected: unknown, label: string) {
  if (JSON.stringify(actual) !== JSON.stringify(expected)) {
    throw new Error(`${label}: expected ${JSON.stringify(expected)}, received ${JSON.stringify(actual)}`)
  }
}

const day = '2026-12-16'

function stored(id: number, time: string, changes: Partial<PassengerForm> = {}): PassengerForm {
  return {
    ...createEmptyPassenger(id),
    name: 'Anna Maria Test',
    pickupAddress: 'Testweg 1',
    destinationAddress: 'Rathaus',
    time,
    stored: { id, fahrgastId: null, vorname: 'Anna Maria', nachname: 'Test', name: 'Anna Maria Test' },
    ...changes,
  }
}

function added(time: string, changes: Partial<PassengerForm> = {}): PassengerForm {
  return { ...stored(1, time, changes), stored: undefined }
}

function ride(...passengers: PassengerForm[]) {
  return { date: new Date(2026, 11, 16), passengers, stored: { destination: 'Rathaus' } } as CalendarRide
}

const loaded = ride(stored(7, '09:00'), stored(8, '10:00'))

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
const withoutAddress = ride(deleted, toClinic)
assertEqual(getRideDestination([deleted, { ...toClinic, phone: '123' }], withoutAddress), 'Rathaus', 'nur die Telefonnummer geändert')
assertEqual(getRideDestination([deleted, { ...toClinic, destinationAddress: 'Bahnhof' }], withoutAddress), 'Bahnhof', 'ein Ziel geändert')
assertEqual(getRideDestination([toClinic], withoutAddress), 'Klinik', 'Fahrgast ohne Ziel entfernt')
assertEqual(getRideDestination([added('', { destinationAddress: 'Klinik' })], ride()), 'Klinik', 'Entwurf bekommt den ersten Fahrgast')

// The form always shows at least one row, in a theme ride with the destination of the ride.
const emptyRow = { name: '', pickupAddress: '', destinationAddress: 'Marktplatz' }
assertEqual(hasPassengerDraftContent(added('', emptyRow), 'theme'), false, 'leere Zeile einer Themenfahrt')
assertEqual(hasPassengerDraftContent(added('', { ...emptyRow, name: 'Anna' }), 'theme'), true, 'Fahrgast einer Themenfahrt')
for (const change of [{ phone: '1' }, { pickupAddress: 'Weg' }, { time: '09:00' }, { appointmentTime: '09:45' }, { endTime: '10:00' }, { hasReturnTrip: true }, { hatBegleitperson: true }, { hilfsmittel: 'Rollator' }]) {
  assertEqual(hasPassengerDraftContent(added('', { ...emptyRow, ...change }), 'theme'), true, 'nur ein Feld')
}
assertEqual(hasPassengerDraftContent(added('', emptyRow), 'standard'), true, 'nur das Ziel eingetragen')
assertEqual(hasPassengerDraftContent(added('', { ...emptyRow, destinationAddress: ' ' }), 'standard'), false, 'leere Zeile')

// The day of a time follows from the departure, as in the rest of the form.
const write = (passenger: PassengerForm, departure = '09:00') => toPassengerWriteDto(passenger, day, departure)
const doctor = stored(8, '09:30', {
  appointmentTime: '10:00',
  endTime: '09:55',
  hasReturnTrip: true,
  returnPickupAddress: ' Praxis ',
  returnDestinationAddress: 'Testweg 1',
  returnTime: '11:00',
  returnEndTime: '11:20',
})
assertEqual(write(doctor), {
  id: 8,
  fahrgastId: null,
  vorname: 'Anna Maria',
  nachname: 'Test',
  adresse: null,
  telefonnummer: null,
  festnetznummer: null,
  handynummer: null,
  hinweise: null,
  alsStammgastSpeichern: false,
  hatBegleitperson: false,
  hilfsmittel: null,
  abholadresse: 'Testweg 1',
  zieladresse: 'Rathaus',
  startzeit: `${day}T09:30:00`,
  terminzeit: `${day}T10:00:00`,
  endzeit: `${day}T09:55:00`,
  rueckfahrt: { abholadresse: 'Praxis', zieladresse: 'Testweg 1', startzeit: `${day}T11:00:00`, endzeit: `${day}T11:20:00` },
  reihenfolge: null,
  status: null,
}, 'unverändert')
// Without the way back the server removes the stored one.
assertEqual(write({ ...doctor, hasReturnTrip: false }).rueckfahrt, null, 'Rückfahrt entfernt')
const times = ({ startzeit, terminzeit, endzeit }: ReturnType<typeof write>) => [startzeit, terminzeit, endzeit]
assertEqual(times(write(added('00:15', { endTime: '00:40' }), '23:30')), ['2026-12-17T00:15:00', null, '2026-12-17T00:40:00'], 'nach Mitternacht')
assertEqual(times(write(stored(7, ''))), [null, null, null], 'ohne Zeiten')
const name = ({ id, vorname, nachname }: ReturnType<typeof write>) => [id, vorname, nachname]
assertEqual(name(write(stored(7, '', { name: 'Anna Maria Neu' }))), [7, 'Anna Maria', 'Neu'], 'Nachname berichtigt')
assertEqual(name(write(stored(7, '', { name: ' Anne  Marie Test ' }))), [7, 'Anne Marie', 'Test'], 'Vorname berichtigt')
assertEqual(name(write(stored(7, '', { name: 'Anna Mariana Neu' }))), [7, 'Anna', 'Mariana Neu'], 'anderer Name')
assertEqual(name(write(stored(7, '', { name: 'Berta Test' }))), [7, 'Berta', 'Test'], 'anderer Vorname')
assertEqual(name(write(stored(7, '', { name: 'Berta von der Test' }))), [7, 'Berta', 'von der Test'], 'Nachname ist nur das Ende des neuen')
// The missing name stays empty: the server asks for it, and a draft keeps what was typed.
assertEqual(name(write(stored(7, '', { name: 'Test' }))), [7, 'Test', ''], 'nur noch ein Name')
assertEqual(name(write(added('', { name: 'Max' }))), [null, 'Max', ''], 'neuer Fahrgast mit nur einem Namen')
// Saved with one name for both, before the form left the other one empty.
const twice = (typed: string) => name(write(stored(7, '', { name: typed, stored: { id: 7, fahrgastId: null, vorname: 'Max', nachname: 'Max', name: 'Max Max' } })))
assertEqual(['Max Max', 'Max', 'Max Muster'].map(twice), [[7, 'Max', 'Max'], [7, 'Max', ''], [7, 'Max', 'Muster']], 'doppelter Name unverändert und berichtigt')
assertEqual(name(write(added(''))), [null, 'Anna', 'Maria Test'], 'neuer Fahrgast')
const guest = write(added('', { name: ' Cora ', sourceGuestId: 5, phone: ' 123 ', saveAsGuest: true }))
assertEqual([guest.vorname, guest.nachname, guest.fahrgastId, guest.telefonnummer, guest.alsStammgastSpeichern, guest.adresse],
  ['Cora', '', 5, '123', true, 'Testweg 1'], 'Angaben für den Stammgast')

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
