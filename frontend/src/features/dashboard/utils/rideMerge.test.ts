import type { CalendarRide, PassengerForm } from '../../../types/DashboardRide'
import type { RentalFormState, RideFormState, RideFormType } from '../types/rideFormTypes'
import { renamePassenger } from './rideEditing.ts'
import { applyThemeDestinationToPassengers, changePassengerAddress, chooseFollowingDay, createEmptyPassenger, createInitialRideForms, getDepartureTime, getPassengerTimestamps, isRideEndOnFollowingDay } from './rideFormUtils.ts'
import { mergeRentalForms, mergeRideForms } from './rideMerge.ts'

function assertEqual(actual: unknown, expected: unknown, label: string) {
  if (JSON.stringify(actual) !== JSON.stringify(expected)) {
    throw new Error(`${label}: expected ${JSON.stringify(expected)}, received ${JSON.stringify(actual)}`)
  }
}

// F13: base is the form as it was opened, own what is in it now, current how it would open now.

function stored(id: number, name: string, changes: Partial<PassengerForm> = {}): PassengerForm {
  const [vorname, ...rest] = name.split(' ')
  return {
    ...createEmptyPassenger(id),
    name,
    phone: `+49 000 ${id}`,
    pickupAddress: `Testweg ${id}`,
    destinationAddress: 'Rathaus',
    time: '09:00',
    ...changes,
    stored: { id, fahrgastId: changes.sourceGuestId ?? null, vorname, nachname: rest.join(' '), name },
  }
}

function added(id: number, name: string, changes: Partial<PassengerForm> = {}): PassengerForm {
  return { ...createEmptyPassenger(id), name, pickupAddress: 'Neuweg 1', destinationAddress: 'Rathaus', time: '09:30', ...changes }
}

const back = { hasReturnTrip: true, returnPickupAddress: 'Praxis', returnDestinationAddress: 'Testweg 21', returnTime: '12:00', returnEndTime: '' }

function form(changes: Partial<RideFormState> = {}): RideFormState {
  return {
    ...createInitialRideForms().standard,
    date: '2026-12-16',
    departureTime: '08:45',
    fahrzeugId: 3,
    fahrerId: 7,
    driverName: 'Frieda Fahrer',
    endTime: '11:00',
    remarks: 'Rampe nötig',
    passengers: [stored(21, 'Anna Test'), stored(22, 'Bert Test')],
    loadedRide: { version: 'alt' } as CalendarRide,
    ...changes,
  }
}

const base = form()
const merge = (own: RideFormState, current: RideFormState, from = base, type: RideFormType = 'standard') => mergeRideForms(from, own, current, type)
const change = (id: number, changes: Partial<PassengerForm>, from = base): PassengerForm[] =>
  from.passengers.map(item => item.id === id ? { ...item, ...changes } : item)
const outcome = ({ hasOwnChanges, changedByBoth, removedPassengers }: ReturnType<typeof merge>) => [hasOwnChanges, changedByBoth, removedPassengers]
const names = ({ form: { passengers } }: ReturnType<typeof merge>) => passengers.map(item => item.name)

// Each field: the own value where it was changed here, otherwise the current one.
const both = merge(form({ remarks: 'Meine Bemerkung' }), form({ departureTime: '08:30', tour: 'Nord' }))
assertEqual([both.form.remarks, both.form.departureTime, both.form.tour], ['Meine Bemerkung', '08:30', 'Nord'], 'verschiedene Felder')
assertEqual(outcome(both), [true, [], []], 'verschiedene Felder: nichts doppelt geändert')
const same = merge(form({ remarks: 'Meine Bemerkung', departureTime: '08:50' }), form({ remarks: 'Andere Bemerkung', departureTime: '08:50' }))
assertEqual([same.form.remarks, same.changedByBoth], ['Meine Bemerkung', ['Bemerkungen: Andere Bemerkung']], 'dasselbe Feld wird mit dem anderen Wert genannt, gleiche Werte nicht')
assertEqual(merge(form({ remarks: 'Meine' }), form({ remarks: ' ' })).changedByBoth, ['Bemerkungen: leer'], 'inzwischen geleert')
assertEqual(merge(form({ remarks: '' }), form()).form.remarks, '', 'geleertes Feld bleibt leer')
assertEqual(outcome(merge(form(), form({ remarks: 'Andere Bemerkung' }))), [false, [], []], 'nichts Eigenes')

// The answer to the own save was lost: everything is there already, apart from spaces.
const lost = merge(
  form({ remarks: ' Neu ', passengers: [...change(21, { phone: ' 123 ' }), added(23, ' Cora  Test ')] }),
  form({ remarks: 'Neu', passengers: [...change(21, { phone: '123' }), { ...stored(40, 'Cora Test'), pickupAddress: 'Neuweg 1', time: '09:30', phone: '' }] }),
)
assertEqual([outcome(lost), names(lost)], [[false, [], []], ['Anna Test', 'Bert Test', 'Cora Test']], 'verlorene Antwort: nichts übrig, niemand doppelt')
// A draft can have passengers with only one name.
const lostDraft = merge(form({ passengers: [added(23, 'Cora')] }), form({ passengers: [{ ...stored(40, 'Cora'), pickupAddress: 'Neuweg 1', time: '09:30', phone: '' }] }), form({ passengers: [] }))
assertEqual([outcome(lostDraft), names(lostDraft)], [[false, [], []], ['Cora']], 'verlorene Antwort: nur ein Name')
// Older rides have the only name twice.
const doubled = form({ passengers: [stored(21, 'Cora Cora')] })
const onceOnly = merge(form({ passengers: change(21, { name: 'Cora' }, doubled) }), form({ passengers: change(21, { phone: '456' }, doubled) }), doubled)
assertEqual([outcome(onceOnly), names(onceOnly), onceOnly.form.passengers[0].phone], [[true, [], []], ['Cora'], '456'], 'doppelten Namen berichtigt')
const single = form({ passengers: [stored(21, 'Max')] })
const surname = merge(form({ passengers: change(21, { name: 'Max Muster' }, single) }), form({ passengers: change(21, { phone: '456' }, single) }), single)
assertEqual([outcome(surname), names(surname), surname.form.passengers[0].phone], [[true, [], []], ['Max Muster'], '456'], 'Nachname ergänzt')
assertEqual(merge(form({ passengers: change(21, { name: 'Erika Max' }, single) }), form({ passengers: change(21, { phone: '456' }, single) }), single).form.passengers[0].phone, '456', 'Vorname ergänzt')
const other = merge(form({ passengers: change(21, { name: 'Moritz' }, single) }), form({ passengers: change(21, { phone: '456' }, single) }), single)
assertEqual([outcome(other), names(other), other.form.passengers[0].phone], [[true, ['Fahrgast Max: inzwischen geändert'], []], ['Moritz'], '+49 000 21'], 'jemand anderes mit nur einem Namen bekommt keine fremde Telefonnummer')

// F07: the order of the passengers. Whoever moves somebody puts all of them in order.
const [first, second] = base.passengers
const swapped = { passengers: [second, first], passengerOrder: 'changed' as const }
const later = stored(24, 'Emil Anders')
const orderOf = (merged: ReturnType<typeof merge>) => [names(merged), merged.form.passengerOrder, outcome(merged), merged.alreadyThere]
assertEqual(orderOf(merge(form(swapped), form({ remarks: 'Neu' }))), [['Bert Test', 'Anna Test'], 'changed', [true, [], []], []], 'hier verschoben')
assertEqual(orderOf(merge(form(), form({ passengers: [second, first], passengerOrder: 'fixed' }))), [['Bert Test', 'Anna Test'], 'fixed', [false, [], []], []], 'inzwischen verschoben')
assertEqual(orderOf(merge(form(swapped), form({ passengers: [second, first], passengerOrder: 'fixed' }))),
  [['Bert Test', 'Anna Test'], 'fixed', [false, [], []], ['Reihenfolge der Fahrgäste']], 'dieselbe Reihenfolge ist schon da')
assertEqual(orderOf(merge(form(swapped), form({ passengers: [first, later, second] }))), [['Bert Test', 'Anna Test', 'Emil Anders'], 'changed', [true, [], []], []], 'wer inzwischen dazukam, steht am Ende')
assertEqual(names(merge(form({ passengers: [added(23, 'Dora Neu'), second, first], passengerOrder: 'changed' }), form({ passengers: [first, later, second] }))),
  ['Dora Neu', 'Bert Test', 'Anna Test', 'Emil Anders'], 'neuer Fahrgast bleibt an seiner Stelle')
const third = stored(23, 'Cora Test')
const three = form({ passengers: [first, second, third] })
assertEqual(orderOf(merge(form({ passengers: [third, first, second], passengerOrder: 'changed' }), form({ passengers: [second, first, third], passengerOrder: 'fixed' }), three)),
  [['Cora Test', 'Anna Test', 'Bert Test'], 'changed', [true, ['Reihenfolge der Fahrgäste: Bert Test, Anna Test, Cora Test'], []], []], 'von beiden verschoben: eigene Reihenfolge')
assertEqual(orderOf(merge(form({ passengers: [third, first, second], passengerOrder: 'changed' }), form({ passengers: [first, third] }), three)),
  [['Cora Test', 'Anna Test'], 'changed', [true, [], []], []], 'inzwischen entfernt')
assertEqual(orderOf(merge(form({ passengers: [first, third, second], passengerOrder: 'changed' }), form({ passengers: [stored(21, 'Yvonne Anders'), second, third] }), three)),
  [['Yvonne Anders', 'Cora Test', 'Bert Test'], 'changed', [true, [], []], []], 'wer inzwischen den Platz von jemandem hat, behält ihn')
assertEqual(orderOf(merge(form(swapped), form({ passengers: [later, first, second], passengerOrder: 'fixed' }))),
  [['Bert Test', 'Anna Test', 'Emil Anders'], 'changed', [true, ['Reihenfolge der Fahrgäste: Emil Anders, Anna Test, Bert Test'], []], []], 'inzwischen jemand Neues nach vorn gesetzt')
assertEqual(orderOf(merge(form(swapped), form({ passengers: [first, second, later], passengerOrder: 'fixed' }))),
  [['Bert Test', 'Anna Test', 'Emil Anders'], 'changed', [true, [], []], []], 'inzwischen jemand Neues am Ende')

// What belongs together stays together.
const noDriver = merge(form({ fahrerId: null, driverName: '' }), form({ fahrerId: 8, driverName: 'Falk Fahrer' }))
assertEqual([noDriver.form.fahrerId, noDriver.form.driverName, noDriver.changedByBoth], [null, '', ['Fahrer: Falk Fahrer']], 'Fahrer mit Name: eigener')
const otherDriver = merge(form(), form({ fahrerId: 8, driverName: 'Falk Fahrer' }))
assertEqual([otherDriver.form.fahrerId, otherDriver.form.driverName], [8, 'Falk Fahrer'], 'Fahrer mit Name: neuer')
assertEqual(merge(form(), form({ driverName: 'Frieda F.' })).form.driverName, 'Frieda F.', 'gleicher Fahrer, Name aus der frischen Fahrt')
const nightEnd = merge(form({ endTime: '08:30', endOnFollowingDay: true }), form({ endTime: '12:00', endOnFollowingDay: false }))
assertEqual([nightEnd.form.endTime, nightEnd.form.endOnFollowingDay, nightEnd.changedByBoth], ['08:30', true, ['Endzeit: 12:00 Uhr']], 'Endzeit mit Folgetag: eigene')
const otherEnd = merge(form(), form({ endTime: '08:30', endOnFollowingDay: true }))
assertEqual([otherEnd.form.endTime, otherEnd.form.endOnFollowingDay], ['08:30', true], 'Endzeit mit Folgetag: neue')
// A time entered here stays on the day the planner saw, also if somebody else moved the departure.
const evening = form({ departureTime: '23:00', endTime: '23:30', passengers: [] })
const moved = merge({ ...evening, endTime: '01:00' }, { ...evening, departureTime: '11:00', endTime: '23:30' }, evening)
assertEqual([moved.form.departureTime, isRideEndOnFollowingDay(moved.form)], ['11:00', true], 'eigene Endzeit bleibt am Folgetag')

// Empty means the first pickup, so the same time entered is no change.
const following = form({ departureTime: '' })
assertEqual(outcome(merge(form({ departureTime: '09:00' }), following, following)), [false, [], []], 'Abfahrt gleich der ersten Abholung')
const movedPickup = merge(form({ passengers: change(21, { time: '08:45' }) }), form({ departureTime: '08:30' }))
assertEqual([movedPickup.form.departureTime, movedPickup.form.passengers[0].time, movedPickup.changedByBoth], ['08:30', '08:45', []], 'eigene Abholzeit ändert die Abfahrt nicht')

// Passengers, known by the id they are stored with.
const phones = merge(form({ passengers: change(21, { phone: '123' }) }), form({ passengers: change(21, { hinweise: 'Klingel defekt', phone: '456' }) }))
assertEqual([phones.form.passengers[0].phone, phones.form.passengers[0].hinweise, phones.changedByBoth], ['123', 'Klingel defekt', ['Telefon (Anna Test): 456']], 'Fahrgast je Feld')
assertEqual(phones.form.passengers.map(item => item.stored?.id), [21, 22], 'Fahrgäste behalten ihre Id')
const without21 = base.passengers.slice(1)
const removedHere = merge(form({ passengers: without21 }), form({ remarks: 'Neu' }))
assertEqual([names(removedHere), outcome(removedHere)], [['Bert Test'], [true, [], []]], 'selbst entfernt bleibt entfernt')
assertEqual(merge(form({ passengers: without21 }), form({ passengers: change(21, { phone: '456' }) })).changedByBoth, ['Fahrgast Anna Test: inzwischen geändert'], 'selbst entfernt, von anderen geändert')
// A check mark is lost with the passenger, so the planner has to know about it.
assertEqual(merge(form({ passengers: without21 }), form({ passengers: change(21, { istAbgehakt: true }) })).changedByBoth, ['Fahrgast Anna Test: inzwischen abgehakt'], 'selbst entfernt, inzwischen abgehakt')
assertEqual(outcome(merge(form(), form({ passengers: change(21, { istAbgehakt: true }) }))), [false, [], []], 'nur abgehakt')
const removedThere = merge(form({ passengers: change(21, { phone: '123' }) }), form({ passengers: without21 }))
assertEqual([names(removedThere), outcome(removedThere)], [['Bert Test'], [false, [], ['Anna Test']]], 'von anderen entfernt, obwohl selbst geändert')
assertEqual(outcome(merge(form(), form({ passengers: without21 }))), [false, [], []], 'von anderen entfernt, selbst nicht geändert')

// The local id of a new row can be the id somebody else's passenger got on the server.
const newRows = merge(
  form({ passengers: [...base.passengers, added(23, 'Dora Neu', { time: '00:30' })] }),
  form({ passengers: [...base.passengers, stored(23, 'Emil Anders'), stored(24, 'Frida Anders')] }),
)
assertEqual(names(newRows), ['Anna Test', 'Bert Test', 'Emil Anders', 'Frida Anders', 'Dora Neu'], 'eigener und fremde neue Fahrgäste')
assertEqual([new Set(newRows.form.passengers.map(item => item.id)).size, newRows.form.passengers[4].stored], [5, undefined], 'Ids fallen nicht zusammen')

// Saved here without the answer arriving, then the phone number was corrected.
const twice = merge(
  form({ passengers: [...base.passengers, added(23, 'Dora Neu', { phone: '999' }), added(24, 'Dora Neu', { phone: '999' })] }),
  form({ passengers: [...base.passengers, { ...stored(50, 'Dora Neu'), pickupAddress: 'Neuweg 1', time: '09:30', phone: '111' }] }),
)
assertEqual(twice.form.passengers.map(item => [item.stored?.id ?? null, item.phone]), [[21, '+49 000 21'], [22, '+49 000 22'], [50, '999'], [null, '999']], 'nur einmal zugeordnet, eigene Nummer bleibt')
const otherTime = merge(form({ passengers: [...base.passengers, added(23, 'Dora Neu')] }), form({ passengers: [...base.passengers, stored(50, 'Dora Neu')] }))
assertEqual([names(otherTime), otherTime.addedTwice], [['Anna Test', 'Bert Test', 'Dora Neu', 'Dora Neu'], ['Dora Neu']], 'andere Abholung ist eine eigene Zeile und wird genannt')
assertEqual([twice.addedTwice, newRows.addedTwice], [['Dora Neu'], []], 'gleicher Name wird genannt')
// Father and son live at one address, and are two regular passengers.
const son = merge(
  form({ passengers: [...base.passengers, added(23, 'Hans Muster', { sourceGuestId: 7 })] }),
  form({ passengers: [...base.passengers, { ...stored(50, 'Hans Muster', { sourceGuestId: 8, time: '09:30' }), pickupAddress: 'Neuweg 1' }] }),
)
assertEqual([son.form.passengers.slice(2).map(item => [item.stored?.id ?? null, item.sourceGuestId]), outcome(son), son.addedTwice], [[[50, 8], [null, 7]], [true, [], []], []], 'zwei Stammgäste gleichen Namens')
// Without a name only somebody with the same details is the same person.
const unnamed = (id: number, changes: Partial<PassengerForm>) => added(id, '', { pickupAddress: '', destinationAddress: '', time: '', ...changes })
const drafts = (mine: Partial<PassengerForm>, theirs: Partial<PassengerForm>) => merge(
  form({ passengers: [...base.passengers, unnamed(23, mine)] }),
  form({ passengers: [...base.passengers, { ...unnamed(50, theirs), stored: { id: 50, fahrgastId: null, vorname: '', nachname: '', name: '' } }] }),
)
assertEqual(drafts({ phone: '111', hinweise: 'Klingel' }, { phone: '999', hilfsmittel: 'Rollator' }).form.passengers.slice(2).map(item => [item.phone, item.hinweise, item.hilfsmittel ?? '']), [['999', '', 'Rollator'], ['111', 'Klingel', '']], 'zwei ohne Namen')
assertEqual([drafts({ phone: '111' }, { phone: '111' }).form.passengers.length, drafts({ phone: '111' }, { phone: '999' }).addedTwice], [3, []], 'ohne Namen, schon gespeichert')

// Somebody else in the row (F13): the phone number and the notes of one person never end up with another.
const guest = (id: number, name: string, changes: Partial<PassengerForm> = {}) => ({ sourceGuestId: id, name, phone: '', hinweise: '', pickupAddress: `${name}-Weg`, ...changes })
const annaRide = form({ passengers: [stored(21, 'Anna Test', { sourceGuestId: 5, phone: '' }), stored(22, 'Cora Test')] })
const inAnnasRow = (changes: Partial<PassengerForm>) => form({ passengers: change(21, changes, annaRide) })
const withoutAnna = form({ passengers: annaRide.passengers.slice(1) })
const bert = inAnnasRow(guest(6, 'Bert Beispiel'))
const people = ({ form: { passengers } }: ReturnType<typeof merge>) => passengers.map(item => [item.stored?.id ?? null, item.name, item.sourceGuestId ?? null, item.phone, item.hinweise, item.hilfsmittel ?? '', item.pickupAddress, item.time])
const cora = [22, 'Cora Test', null, '+49 000 22', '', '', 'Testweg 22', '09:00']
const bertHere = [21, 'Bert Beispiel', 6, '', '', '', 'Bert Beispiel-Weg', '09:00']
const annaDetails = { phone: '111', hinweise: 'Dritter Stock', hilfsmittel: 'Rollstuhl', hatBegleitperson: true }
const replacedHere = merge(bert, inAnnasRow({ ...annaDetails, ...back }), annaRide)
assertEqual([people(replacedHere), outcome(replacedHere)], [[bertHere, cora], [true, ['Fahrgast Anna Test: inzwischen geändert'], []]], 'selbst ersetzt, von anderen ergänzt')
assertEqual([replacedHere.form.passengers[0].hatBegleitperson ?? false, replacedHere.form.passengers[0].hasReturnTrip ?? false], [false, false], 'selbst ersetzt: ohne Begleitperson und Rückfahrt der anderen')
const replacedAndLater = merge(bert, inAnnasRow({ time: '09:30' }), annaRide)
assertEqual([people(replacedAndLater), outcome(replacedAndLater)], [[[...bertHere.slice(0, 7), '09:30'], cora], [true, [], []]], 'selbst ersetzt: die neue Abholzeit gilt')
assertEqual(merge(bert, inAnnasRow({ istAbgehakt: true }), annaRide).changedByBoth, ['Fahrgast Anna Test: inzwischen abgehakt'], 'selbst ersetzt, inzwischen abgehakt')
const replacedThere = merge(inAnnasRow({ handynummer: '111', hinweise: 'Dritter Stock' }), bert, annaRide)
assertEqual([people(replacedThere), replacedThere.form.passengers[0].handynummer, outcome(replacedThere)], [[bertHere, cora], '', [false, [], ['Anna Test']]], 'von anderen ersetzt, selbst ergänzt')
assertEqual(outcome(merge(annaRide, bert, annaRide)), [false, [], []], 'von anderen ersetzt, selbst nicht geändert')
const replacedAndGone = merge(bert, withoutAnna, annaRide)
assertEqual([people(replacedAndGone), outcome(replacedAndGone)], [[cora, [null, ...bertHere.slice(1)]], [true, [], []]], 'selbst ersetzt, von anderen entfernt: bleibt als neuer Fahrgast')
const removedAndReplaced = merge(withoutAnna, bert, annaRide)
assertEqual([people(removedAndReplaced), outcome(removedAndReplaced)], [[bertHere, cora], [false, [], []]], 'selbst entfernt, von anderen ersetzt: der neue bleibt')
const carl = inAnnasRow(guest(7, 'Carl Anders'))
const twoReplacements = merge(bert, carl, annaRide)
assertEqual([twoReplacements.form.passengers.map(item => [item.stored?.id ?? null, item.name]), outcome(twoReplacements)], [[[21, 'Carl Anders'], [22, 'Cora Test'], [null, 'Bert Beispiel']], [true, [], []]], 'beide haben ersetzt: beide neuen bleiben')
const sameReplacement = merge(inAnnasRow(guest(6, 'Bert Beispiel', { phone: '222' })), inAnnasRow(guest(6, 'Bert Beispiel', { hilfsmittel: 'Rollator' })), annaRide)
assertEqual([people(sameReplacement), outcome(sameReplacement)], [[[21, 'Bert Beispiel', 6, '222', '', 'Rollator', 'Bert Beispiel-Weg', '09:00'], cora], [true, [], []]], 'beide haben durch denselben ersetzt')
assertEqual(outcome(merge(bert, bert, annaRide)), [false, [], []], 'ersetzt, Antwort verloren')
// A corrected name is still the same person.
const corrected = merge(inAnnasRow({ name: 'Anna Tester', sourceGuestId: null }), inAnnasRow({ phone: '111' }), annaRide)
assertEqual([corrected.form.passengers[0].name, corrected.form.passengers[0].phone, outcome(corrected)], ['Anna Tester', '111', [true, [], []]], 'nur umbenannt')

// Checked again, "Als Stammgast speichern" would create the same person twice.
const saveAsGuest = merge(form({ passengers: change(21, { saveAsGuest: true }) }), form({ passengers: change(21, { sourceGuestId: 99 }) }))
assertEqual([saveAsGuest.form.passengers[0].sourceGuestId, saveAsGuest.form.passengers[0].saveAsGuest, outcome(saveAsGuest)], [99, false, [false, [], []]], 'schon Stammgast')
const regular = form({ passengers: [stored(21, 'Anna Test', { sourceGuestId: 5 })] })
// Deleted for data protection meanwhile. The number stays, but nothing of what was entered here may come back.
const deleted = form({ passengers: [stored(21, 'Gelöschter Fahrgast', { sourceGuestId: 5, phone: '', pickupAddress: '' })] })
const deletedMeanwhile = merge(form({ passengers: change(21, { phone: '111', hinweise: 'Insulin um 10 Uhr' }, regular) }), deleted, regular)
assertEqual([deletedMeanwhile.form.passengers, outcome(deletedMeanwhile)], [deleted.passengers, [false, [], ['Anna Test']]], 'gelöschter Stammgast')
const replacedDeleted = merge(form({ passengers: change(21, { name: 'Otto Neu', sourceGuestId: null }, regular) }), deleted, regular)
assertEqual([names(replacedDeleted), replacedDeleted.removedPassengers], [['Otto Neu'], []], 'gelöschter Stammgast, hier durch jemand anderen ersetzt')
const removedDeleted = merge(form({ passengers: [] }), deleted, regular)
assertEqual([names(removedDeleted), removedDeleted.hasOwnChanges], [[], true], 'gelöschter Stammgast, hier entfernt')
assertEqual(outcome(merge(form({ passengers: change(21, { phone: '111' }, deleted) }), deleted, deleted)), [true, [], []], 'schon vorher gelöschter Stammgast')
const renamedAndSaved = merge(
  { ...regular, passengers: [{ ...renamePassenger(regular.passengers[0], 'Anne Test'), saveAsGuest: true }] },
  form({ passengers: [stored(21, 'Anne Test', { sourceGuestId: 99 })] }), regular,
)
assertEqual([renamedAndSaved.form.passengers[0].sourceGuestId, renamedAndSaved.form.passengers[0].saveAsGuest, outcome(renamedAndSaved)], [99, false, [false, [], []]], 'umbenannt und schon Stammgast')
const renamed = merge({ ...regular, passengers: [renamePassenger(regular.passengers[0], 'Anne Test')] }, regular, regular)
assertEqual([renamed.form.passengers[0].name, renamed.form.passengers[0].sourceGuestId], ['Anne Test', null], 'umbenannt ist kein Stammgast mehr')

// A new row after midnight stays there.
const night = form({ departureTime: '23:15', endTime: '', passengers: [stored(21, 'Anna Test', { time: '23:30' })] })
const nightPassenger = merge(
  { ...night, passengers: [...night.passengers, added(22, 'Dora Neu', { time: '00:30' })] },
  { ...night, departureTime: '11:00', passengers: [stored(21, 'Anna Test', { time: '11:15' })] }, night,
)
assertEqual(getPassengerTimestamps(nightPassenger.form.passengers[1], '2026-12-16', '11:00').pickup, '2026-12-17T00:30:00', 'neuer Fahrgast bleibt am Folgetag')
const chosen = chooseFollowingDay(base, { passengerId: 21, field: 'endTime' }, true)
const chosenDay = merge({ ...chosen, passengers: chosen.passengers.map(item => item.id === 21 ? { ...item, endTime: '09:20', followingDay: { endTime: true } } : item) }, form({ remarks: 'Neu' }))
assertEqual([chosenDay.form.passengers[0].endTime, chosenDay.form.passengers[0].followingDay], ['09:20', { endTime: true }], 'Ausstieg mit gewähltem Folgetag')
// Only the times changed here keep their day. The others are where the ride has them by now.
const days = (merged: ReturnType<typeof merge>) => {
  const { pickup, dropOff, returnPickup } = getPassengerTimestamps(merged.form.passengers[0], merged.form.date, getDepartureTime(merged.form))
  return [pickup, dropOff, returnPickup]
}
const noon = form({ passengers: change(21, back) })
const nextDay = chooseFollowingDay(noon, { passengerId: 21, field: 'returnTime' }, true)
assertEqual(days(merge({ ...noon, passengers: change(21, { hinweise: 'Klingel' }, noon) }, nextDay, noon)), ['2026-12-16T09:00:00', null, '2026-12-17T12:00:00'], 'Folgetag von anderen bleibt')
const lateRide = form({ departureTime: '23:15', endTime: '', passengers: [stored(21, 'Anna Test', { time: '23:30', endTime: '00:45' })] })
const afterMidnight = form({ date: '2026-12-17', departureTime: '00:05', endTime: '', passengers: [stored(21, 'Anna Test', { time: '00:15', endTime: '00:45' })] })
assertEqual(days(merge({ ...lateRide, passengers: change(21, { phone: '123' }, lateRide) }, afterMidnight, lateRide)), ['2026-12-17T00:15:00', '2026-12-17T00:45:00', null], 'Fahrt von anderen hinter Mitternacht verlegt')
assertEqual(days(merge({ ...lateRide, passengers: change(21, { endTime: '00:50' }, lateRide) }, afterMidnight, lateRide)), ['2026-12-17T00:15:00', '2026-12-17T00:50:00', null], 'Fahrt von anderen hinter Mitternacht verlegt, eigener Ausstieg')

// The way back is there or not, with its places and times.
const withBack = form({ passengers: change(21, back) })
const returnOf = ({ form: { passengers: [item] } }: ReturnType<typeof merge>) => [item.hasReturnTrip, item.returnPickupAddress ?? '', item.returnTime ?? '']
const laterBack = merge(form({ passengers: change(21, { returnTime: '12:30' }, withBack) }), form({ passengers: change(21, { returnPickupAddress: 'Klinik' }, withBack) }), withBack)
assertEqual([returnOf(laterBack), laterBack.changedByBoth], [[true, 'Klinik', '12:30'], []], 'Rückfahrt je Feld')
const goneBack = merge(form({ passengers: change(21, { returnTime: '12:30' }, withBack) }), base, withBack)
assertEqual([returnOf(goneBack), goneBack.changedByBoth], [[true, 'Praxis', '12:30'], ['Rückfahrt (Anna Test): nein']], 'Rückfahrt selbst geändert, von anderen entfernt')
const offHere = merge(form({ passengers: change(21, { hasReturnTrip: false }, withBack) }), form({ passengers: change(21, { returnTime: '13:00' }, withBack) }), withBack)
assertEqual([offHere.form.passengers[0].hasReturnTrip, offHere.changedByBoth], [false, ['Rückfahrt (Anna Test): 13:00 Uhr von Praxis nach Testweg 21']], 'Rückfahrt selbst entfernt, von anderen geändert')
// Turned on and off again leaves what was typed in the row; it is no change.
const tried = merge(form({ passengers: change(21, { ...back, hasReturnTrip: false }) }), form({ passengers: change(21, { ...back, returnPickupAddress: 'Klinik' }) }))
assertEqual([returnOf(tried), outcome(tried)], [[true, 'Klinik', '12:00'], [false, [], []]], 'Rückfahrt nur ausprobiert')

// An address of the way back that only goes along with the way there is not changed here. It goes along with what comes out.
const along = { hasReturnTrip: true, returnPickupAddress: 'Rathaus', returnDestinationAddress: 'Testweg 21', returnTime: '12:00', returnEndTime: '' }
const withAlong = form({ passengers: change(21, along) })
const move = (from: RideFormState, address: string, key: 'pickupAddress' | 'destinationAddress' = 'pickupAddress') =>
  form({ passengers: from.passengers.map(item => item.id === 21 ? changePassengerAddress(item, key, address) : item) })
const ways = (own: RideFormState, current: RideFormState, from = withAlong) => {
  const { form: { passengers: [item] }, changedByBoth } = merge(own, current, from)
  return [item.pickupAddress, item.destinationAddress, item.hasReturnTrip ? `${item.returnPickupAddress} bis ${item.returnDestinationAddress}` : 'ohne', changedByBoth]
}
const atNeuweg = move(withAlong, 'Neuweg 9')
assertEqual(ways(atNeuweg, withAlong), ['Neuweg 9', 'Rathaus', 'Rathaus bis Neuweg 9', []], 'Rückfahrt zieht mit')
assertEqual(ways(atNeuweg, form({ passengers: change(21, { hasReturnTrip: false }, withAlong) })), ['Neuweg 9', 'Rathaus', 'ohne', []], 'von anderen entfernte Rückfahrt bleibt entfernt')
assertEqual(ways(atNeuweg, form({ passengers: change(21, { returnDestinationAddress: 'Apotheke' }, withAlong) })), ['Neuweg 9', 'Rathaus', 'Rathaus bis Apotheke', []], 'von anderen gewähltes Ziel der Rückfahrt bleibt')
assertEqual(ways(atNeuweg, move(withAlong, 'Klinik', 'destinationAddress')), ['Neuweg 9', 'Klinik', 'Klinik bis Neuweg 9', []], 'Rückfahrt zieht mit beiden mit')
assertEqual(ways(atNeuweg, move(withAlong, 'Bahnhof')), ['Neuweg 9', 'Rathaus', 'Rathaus bis Neuweg 9', ['Abholort (Anna Test): Bahnhof']], 'beide ändern den Abholort')
assertEqual(ways(form({ passengers: change(21, { returnDestinationAddress: 'Apotheke' }, withAlong) }), move(withAlong, 'Bahnhof')), ['Bahnhof', 'Rathaus', 'Rathaus bis Apotheke', []], 'hier gewähltes Ziel der Rückfahrt bleibt')
// The other person has moved the pickup to where the way back leads anyway.
const toHome = form({ passengers: change(21, { ...along, returnDestinationAddress: 'Zuhause' }) })
assertEqual(ways(move(toHome, 'Bahnhof'), form({ passengers: change(21, { pickupAddress: 'Zuhause' }, toHome) }), toHome), ['Bahnhof', 'Rathaus', 'Rathaus bis Zuhause', ['Abholort (Anna Test): Zuhause']], 'eigenes Ziel der Rückfahrt bleibt, auch wenn es kurz der Abholort war')
// Put back to the pickup by one person while another one moves the pickup: it stays where it was put.
const backHome = form({ passengers: change(21, { returnDestinationAddress: 'Testweg 21' }, toHome) })
assertEqual(ways(backHome, move(toHome, 'Bahnhof'), toHome), ['Bahnhof', 'Rathaus', 'Rathaus bis Testweg 21', []], 'hier zurückgestelltes Ziel der Rückfahrt')
assertEqual(ways(move(toHome, 'Bahnhof'), backHome, toHome), ['Bahnhof', 'Rathaus', 'Rathaus bis Testweg 21', []], 'von anderen zurückgestelltes Ziel der Rückfahrt')
// Changed twice by others before it is saved here: what was only taken over the first time is not a change of one's own.
const fromPharmacy = form({ passengers: change(21, { ...along, returnPickupAddress: 'Apotheke' }) })
const firstTime = merge({ ...fromPharmacy, remarks: 'Neu' }, move(fromPharmacy, 'Apotheke', 'destinationAddress'), fromPharmacy)
const reopened = form({ passengers: change(21, { destinationAddress: 'Apotheke' }, fromPharmacy) })
assertEqual(ways(firstTime.form, move(reopened, 'Klinik', 'destinationAddress'), firstTime.base), ['Testweg 21', 'Klinik', 'Klinik bis Testweg 21', []], 'zweimal von anderen geändert')
assertEqual(outcome(merge({ ...firstTime.form, remarks: reopened.remarks }, reopened, firstTime.base)), [false, [], []], 'zweimal geladen, nichts Eigenes')
const withSpace = form({ passengers: change(21, { returnDestinationAddress: 'Testweg 21 ' }, withAlong) })
assertEqual([ways(withSpace, move(withAlong, 'Bahnhof')), merge(withSpace, withAlong, withAlong).hasOwnChanges], [['Bahnhof', 'Rathaus', 'Rathaus bis Bahnhof', []], false], 'ein Leerzeichen am Ende ist keine eigene Adresse')
assertEqual(ways(withAlong, move(base, 'Bahnhof'), base), ['Bahnhof', 'Rathaus', 'Rathaus bis Bahnhof', []], 'neue Rückfahrt zum neuen Abholort')

// The form of a ride without passengers shows an empty row, which is nobody.
const empty = form({ passengers: [createEmptyPassenger(1)] })
assertEqual(names(merge(empty, base, empty)), ['Anna Test', 'Bert Test'], 'leere Zeile verschwindet neben Fahrgästen')
assertEqual([names(merge(empty, empty, empty)), merge(empty, empty, empty).hasOwnChanges], [[''], false], 'leere Zeile bleibt ohne Fahrgäste')
assertEqual(names(merge(form({ passengers: [added(1, 'Dora Neu')] }), empty, empty)), ['Dora Neu'], 'ausgefüllte leere Zeile bleibt')

// A theme ride has one destination for everybody.
const theme = form({ themeTitle: 'Markt', themeDestination: 'Marktplatz', passengers: [stored(21, 'Anna Test', { destinationAddress: 'Marktplatz' })] })
const toCastle = (from: RideFormState) => ({ ...from, themeDestination: 'Schloss', passengers: from.passengers.map(item => ({ ...item, destinationAddress: 'Schloss' })) })
const withNew = { ...theme, passengers: [...theme.passengers, added(22, 'Dora Neu', { destinationAddress: 'Marktplatz' })] }
const destinations = ({ form: { themeDestination, passengers } }: ReturnType<typeof merge>) => [themeDestination, ...passengers.map(item => item.destinationAddress)]
const withOther = { ...theme, passengers: [...theme.passengers, stored(22, 'Emil Anders', { destinationAddress: 'Marktplatz' })] }
assertEqual(destinations(merge(toCastle(theme), withOther, theme, 'theme')), ['Schloss', 'Schloss', 'Schloss'], 'eigenes Themenziel gilt für alle')
// So does the place where the way back starts, unless it was chosen here.
const fromMarket = { hasReturnTrip: true, returnPickupAddress: 'Marktplatz', returnDestinationAddress: 'Testweg 21' }
const themeBack = { ...theme, passengers: change(21, fromMarket, theme) }
const alsoBack = { ...themeBack, passengers: [...themeBack.passengers, stored(22, 'Emil Anders', { ...fromMarket, destinationAddress: 'Marktplatz' })] }
const starts = (own: RideFormState) => merge(own, alsoBack, themeBack, 'theme').form.passengers.map(item => item.returnPickupAddress)
assertEqual(starts({ ...toCastle(themeBack), passengers: change(21, { returnPickupAddress: 'Schloss' }, toCastle(themeBack)) }), ['Schloss', 'Schloss'], 'Rückfahrten ab dem eigenen Themenziel')
assertEqual(starts(toCastle(themeBack)), ['Marktplatz', 'Schloss'], 'hier gewählter Abholort der Rückfahrt bleibt')
const drivenToCastle = { ...themeBack, themeDestination: 'Schloss', passengers: applyThemeDestinationToPassengers(themeBack.passengers, 'Schloss') }
const startsNow = (passengers: PassengerForm[]) => merge(drivenToCastle, { ...themeBack, passengers }, themeBack, 'theme')
assertEqual(startsNow([]).removedPassengers, [], 'mitgezogene Rückfahrt: der entfernte Fahrgast war hier nicht geändert')
assertEqual(startsNow(change(21, { returnPickupAddress: 'Bahnhof' }, themeBack)).form.passengers[0].returnPickupAddress, 'Bahnhof', 'von anderen gewählter Abholort der Rückfahrt bleibt beim neuen Themenziel')
assertEqual(startsNow([stored(21, 'Emil Anders', { ...fromMarket, destinationAddress: 'Marktplatz' })]).form.passengers[0].returnPickupAddress, 'Schloss', 'auch wer den Platz bekommen hat, fährt ab dem neuen Themenziel zurück')
const newWithBack = { ...theme, passengers: [...theme.passengers, added(22, 'Dora Neu', { ...fromMarket, destinationAddress: 'Marktplatz' })] }
assertEqual(merge(newWithBack, toCastle(theme), theme, 'theme').form.passengers[1].returnPickupAddress, 'Schloss', 'eigener neuer Fahrgast fährt ab dem neuen Themenziel zurück')
const newDestination = merge(withNew, toCastle(theme), theme, 'theme')
assertEqual([destinations(newDestination), newDestination.changedByBoth], [['Schloss', 'Schloss', 'Schloss'], []], 'neues Themenziel gilt auch für eigene neue Fahrgäste')
assertEqual(merge(toCastle(theme), { ...theme, passengers: [] }, theme, 'theme').removedPassengers, [], 'ein anderes Themenziel ändert den Fahrgast nicht')
assertEqual(outcome(merge({ ...theme, themeTitle: ' ' }, { ...theme, themeTitle: 'Themenfahrt' }, theme, 'theme')), [false, [], []], 'geleerter Titel ist als "Themenfahrt" gespeichert')

// "Diesen und alle folgenden": the choice stays, and the ride to compare with is the current one.
const series = merge(form({ remarks: 'Neu', seriesScope: 'following', includeChangedDates: true }), form({ date: '2026-12-17', loadedRide: { version: 'neu' } as CalendarRide }))
assertEqual([series.form.seriesScope, series.form.includeChangedDates, series.form.date, series.form.loadedRide?.version], ['following', true, '2026-12-17', 'neu'], 'Serie')
// What this date already has is no change for the server, so the following dates do not get it.
const alreadyHere = merge(
  form({ fahrerId: 8, driverName: 'Falk Fahrer', remarks: 'Neu', seriesScope: 'following', passengers: [...change(21, { phone: '123' }).slice(0, 1), added(23, 'Dora Neu')] }),
  form({ fahrerId: 8, driverName: 'Falk Fahrer', passengers: [...change(21, { phone: '123' }).slice(0, 1), { ...stored(50, 'Dora Neu'), pickupAddress: 'Neuweg 1', time: '09:30', phone: '' }] }),
)
assertEqual([alreadyHere.hasOwnChanges, alreadyHere.changedByBoth, alreadyHere.alreadyThere], [true, [], ['Fahrer', 'Fahrgast Bert Test entfernt', 'Telefon (Anna Test)', 'Fahrgast Dora Neu']], 'Serie: steht an diesem Termin schon')
assertEqual([both.alreadyThere, replacedAndGone.alreadyThere], [[], ['Fahrgast Anna Test entfernt']], 'steht noch nicht da')

// A rental, on its own fields.
const rental: RentalFormState = { name: 'Testverein', dateFrom: '2026-12-16', dateTo: '2026-12-18', timeFrom: '08:00', timeTo: '18:00', vehicleId: 3, remarks: '' }
const rentals = mergeRentalForms(rental, { ...rental, dateTo: '2026-12-19', remarks: 'Meine' }, { ...rental, timeFrom: '09:00', vehicleId: 4, remarks: 'Andere' })
assertEqual(rentals, {
  form: { name: 'Testverein', dateFrom: '2026-12-16', dateTo: '2026-12-19', timeFrom: '09:00', timeTo: '18:00', vehicleId: 4, remarks: 'Meine' },
  hasOwnChanges: true, changedByBoth: ['Bemerkungen: Andere'], removedPassengers: [], addedTwice: [], alreadyThere: [],
}, 'Vermietung')
assertEqual(mergeRentalForms(rental, { ...rental, name: '', timeFrom: '' }, { ...rental, name: 'Vermietung', timeFrom: '00:00' }).hasOwnChanges, false, 'Vermietung: schon gespeichert')

// The start and the end of a rental are one period. Taken from both sides it could end before it starts.
const periods = mergeRentalForms(rental, { ...rental, dateFrom: '2026-12-18' }, { ...rental, dateTo: '2026-12-17' })
assertEqual([periods.form.dateFrom, periods.form.dateTo, periods.changedByBoth], ['2026-12-18', '2026-12-18', ['Zeitraum: 16.12.2026 bis 17.12.2026']], 'Vermietung: Zeitraum')
const vehicles = [{ id: 5, kennzeichen: 'XX-BB 105', bezeichnung: 'Bürgerbus 5' }]
assertEqual(mergeRentalForms(rental, { ...rental, vehicleId: 4 }, { ...rental, vehicleId: 5 }, vehicles).changedByBoth, ['Fahrzeug: XX-BB 105 – Bürgerbus 5'], 'Fahrzeug mit Namen')
assertEqual(mergeRideForms(base, form({ fahrzeugId: 4 }), form({ fahrzeugId: 6 }), 'standard', vehicles).changedByBoth, ['Fahrzeug: anderes Fahrzeug'], 'Fahrzeug nicht in der Liste')
