import { createElement, type ComponentProps } from 'react'
import { renderToStaticMarkup } from 'react-dom/server'
import { createServer } from 'vite'
import type { BackendFahrtDto, BackendFahrtWriteDto } from '../../../services/dashboardState'
import type { BlockedPeriod } from '../../../types/BlockedPeriod'
import type { Fahrgast } from '../../../types/Fahrgast'
import type { Fahrzeug } from '../../../types/Fahrzeug'
import type { CalendarRide, RideHistoryEntry, RideStatus } from '../../../types/DashboardRide'
import type { Absence } from '../../../types/Absence'
import type { FahrerListItem } from '../../../types/FahrerListItem'
import type { Zieladresse } from '../../../types/Zieladresse'
import type { WriteOptions } from '../../../services/fahrtApi'
import type { RideChangeNotice as RideChange, RideOverlapWarning } from './useRideDialogState'

// Opens a ride in the form as the server sends it, changes it there and looks at what is sent back.
// Vite loads the modules, because node alone knows neither their imports nor import.meta.env.
const vite = await createServer({
  configFile: false,
  logLevel: 'error',
  appType: 'custom',
  define: { 'import.meta.env.VITE_API_BASE_URL': JSON.stringify('http://test.invalid') },
  optimizeDeps: { noDiscovery: true },
  server: { middlewareMode: true, ws: false, hmr: false, watch: null },
})
const load = (path: string) => vite.ssrLoadModule(`/src/${path}`)
const { useRideDialogState } = await load('features/dashboard/hooks/useRideDialogState.ts') as typeof import('./useRideDialogState')
const { useDashboardRideActions } = await load('features/dashboard/hooks/useDashboardRideActions.ts') as typeof import('./useDashboardRideActions')
const { useDashboardData } = await load('features/dashboard/hooks/useDashboardData.ts') as typeof import('./useDashboardData')
const { mapBackendRideToCalendarRide } = await load('services/dashboardState.ts') as typeof import('../../../services/dashboardState')
const { getFahrtVerlauf, NotFoundError, RideChangedError, RideOverlapError, updateFahrt } = await load('services/fahrtApi.ts') as typeof import('../../../services/fahrtApi')
const { MISSING_DEPARTURE_ERROR } = await load('features/dashboard/utils/rideFormUtils.ts') as typeof import('../utils/rideFormUtils')
const { RideDialog } = await load('features/dashboard/components/RideDialog.tsx') as typeof import('../components/RideDialog')
const { RideOverlapNotice } = await load('features/dashboard/components/ride-dialog/RideOverlapNotice.tsx') as typeof import('../components/ride-dialog/RideOverlapNotice')
const { DayDialog } = await load('features/dashboard/components/DayDialog.tsx') as typeof import('../components/DayDialog')
const { RideHistoryView } = await load('features/dashboard/components/RideLastChange.tsx') as typeof import('../components/RideLastChange')
const { RideChangeNotice, RideReloadedNotice } = await load('features/dashboard/components/ride-dialog/RideChangeNotice.tsx') as typeof import('../components/ride-dialog/RideChangeNotice')

// Without regard to the order of the fields.
const json = (value: unknown) => JSON.stringify(value, (_, item: unknown) =>
  item && typeof item === 'object' && !Array.isArray(item) ? Object.fromEntries(Object.entries(item).sort(([left], [right]) => left.localeCompare(right))) : item)

function assertEqual(actual: unknown, expected: unknown, label: string) {
  if (json(actual) !== json(expected)) {
    throw new Error(`${label}: expected ${json(expected)}, received ${json(actual)}`)
  }
}

type Dialog = ReturnType<typeof useRideDialogState>
type Step = (dialog: Dialog) => void
type Segment = NonNullable<NonNullable<BackendFahrtDto['teilnehmer']>[number]['teilstrecken']>[number]

const day = '2026-12-16T'
const next = '2026-12-17T'
const vehicles = [{ id: 3, kapazitaet: 8 }, { id: 4, kapazitaet: 2 }] as Fahrzeug[]
const guests = [{
  id: 5, vorname: 'Eva Marie', nachname: 'Stamm', adresse: 'Stammweg 5', telefonnummer: '+49 000 5', festnetznummer: '+49 000 55', handynummer: '+49 170 5', hinweise: 'Klingel defekt',
}] as Fahrgast[]
// Older entries can have the only name twice.
guests.push({ ...guests[0], id: 6, vorname: 'Cora', nachname: 'Cora' })
const drivers = [{ fahrerId: 1, benutzerId: 11, name: 'Falk Falsch' }, { fahrerId: 11, benutzerId: 1, name: 'Frieda Fahrer' }] as FahrerListItem[]
// Named like the places in the rides below. Their addresses must not get into a ride unless somebody chooses them.
const targetAddresses: Zieladresse[] = ['Rathaus', 'Praxis', 'Marktplatz'].map((bezeichnung, index) => ({
  id: index + 1, bezeichnung, adresse: `${bezeichnung} Neubau`, hinweise: null, initiativeId: 1, initiativeName: 'Testinitiative', version: '',
}))
const nothing = () => undefined

let canManageAsStaff = true
let blockedPeriods: BlockedPeriod[] = []
let answer: (request: string) => Response = () => new Response()
let sent: BackendFahrtWriteDto | null = null
let request = ''
let requests: string[] = []
globalThis.fetch = async (url, init) => {
  const { pathname, search } = new URL(String(url))
  request = `${init?.method ?? 'GET'} ${pathname}${search}`
  requests.push(request)
  sent = init?.body ? JSON.parse(String(init.body)) as BackendFahrtWriteDto : null
  return answer(request)
}

/** Each step is one action in the form. Then the ride is saved. */
async function save(ride: BackendFahrtDto | null, steps: Step[], status?: RideStatus, response?: (request: string, dialog: Dialog) => Response, options?: WriteOptions, pendingDelete: CalendarRide | null = null) {
  const messages: Array<string | null> = []
  // Another ride is in the calendar too, and has to stay there as it is.
  let calendar = [{ ...mapBackendRideToCalendarRide(otherRide) }, ...(ride ? [{ ...mapBackendRideToCalendarRide(ride), title: 'vor dem Speichern', version: 'aus dem Kalender' }] : [])]
  const result = { sent: null as BackendFahrtWriteDto | null, message: null as string | null, reloads: 0, isOpen: true, warning: null as RideOverlapWarning | null, notice: null as string | null, change: null as RideChange | null, pendingDelete, merged: [] as string[], deleted: [] as string[], assigned: [] as number[] }
  const start: Step = (dialog) => ride ? dialog.loadRideIntoDialog(mapBackendRideToCalendarRide(ride, [])) : dialog.openRideDialog('2026-12-16', 3)
  const waiting = [start, ...steps]
  let actions = {} as ReturnType<typeof useDashboardRideActions>
  let shown = {} as Dialog

  // React renders again after every step, because each one changes the state.
  const html = renderToStaticMarkup(createElement(function Form() {
    const dialog = useRideDialogState({
      initialDateValue: '2026-12-14', selectedInitiativeId: 1, canManageInitiatives: false, knownGuests: guests, fahrerListe: drivers, fahrzeugListe: vehicles,
    })
    shown = dialog
    actions = useDashboardRideActions({
      ...dialog, isRideCrudRestricted: false, calendarRides: calendar, setCalendarRides: (change) => { calendar = typeof change === 'function' ? change(calendar) : change }, selectedDate: new Date(2026, 11, 14), setSelectedDate: nothing,
      setCurrentMonth: nothing, selectedInitiativeId: 1, nextRideId: 99, setNextRideId: nothing, ridePendingDelete: pendingDelete, setRidePendingDelete: (value) => { result.pendingDelete = value as CalendarRide | null },
      setExpandedRideIds: nothing, ownDriverId: 11, currentCreatorDisplayName: '', fahrerListe: drivers, canManageAsStaff, canSelfRegisterAsDriver: true,
      setRideInEditId: nothing, setIsRideDialogOpen: (value) => { result.isOpen = Boolean(value) },
      setRideSaveError: (message) => { messages.push(message as string | null) }, reloadFahrten: async () => { result.reloads += 1 },
      setRideOverlapWarning: (warning) => { result.warning = warning as RideOverlapWarning | null },
      setRideNotice: (message) => { result.notice = message },
      setRideChangeNotice: (value) => { result.change = typeof value === 'function' ? value(result.change) : value },
      mergeCurrentRide: (current) => { result.merged.push(current.version); return dialog.mergeCurrentRide(current) },
      onRideDeleted: ({ id }, scope) => { result.deleted.push(`${id} ${scope}`) }, onSelfAssignmentSaved: (id) => { result.assigned.push(id) },
    })
    waiting.shift()?.(dialog)
    return createElement(RideDialog, {
      ...dialog, vehiclesState: 'loaded', isOpen: true, isRideCrudRestricted: false, dialogHeading: '', fahrerListe: drivers, hasDriverError: false, absences: [], hasAbsenceError: false, knownGuests: guests, hasGuestsError: false, targetAddresses, remarksPlaceholder: '', selectedRideVehicle: null, blockedPeriods,
      saveRide: actions.saveRide, loadCurrentState: actions.loadCurrentState,
    })
  }))
  assertEqual(waiting.length, 0, 'alle Schritte ausgeführt')

  sent = null
  requests = []
  answer = response ? (sentRequest) => response(sentRequest, shown) : () => new Response(JSON.stringify(ride ?? nightRide))
  await actions.saveRide(status, options)
  const saved = { request: requests[0] ?? '', sent: sent as BackendFahrtWriteDto | null }
  return {
    ...result, ...saved, html, canCheck: (item: CalendarRide) => actions.canManagePassengerChecks(item), message: messages.at(-1) ?? null, actions, now: () => ({ ...result, message: messages.at(-1) ?? null }),
    inCalendar: calendar.map(({ title }) => title), loadCurrentRide: actions.loadCurrentRide, calendar: () => calendar,
  }
}

type PassengerDetails = { telefonnummer?: string; festnetznummer?: string; handynummer?: string; hinweise?: string; hatBegleitperson?: boolean; hilfsmittel?: string }

function passenger(id: number, vorname: string, nachname: string, startzeit: string | null, changes: Partial<Segment> & PassengerDetails = {}, ...more: Partial<Segment>[]) {
  const { telefonnummer = `+49 000 ${id}`, festnetznummer = null, handynummer = null, hinweise = null, hatBegleitperson = false, hilfsmittel = null, ...segment } = changes
  const first: Segment = { id: id * 10, fahrtTeilnehmerId: id, abholadresse: `Testweg ${id}`, zieladresse: 'Rathaus', startzeit, endzeit: null, ...segment }
  return {
    id, fahrtId: 1, fahrgastId: segment.fahrgastId ?? null, vorname, nachname, adresse: 'Wohnung 1', telefonnummer, festnetznummer, handynummer, hinweise, istAbgehakt: false, istTemporaer: true,
    alsStammgastGespeichert: false, hatBegleitperson, hilfsmittel, teilstrecken: [first, ...more.map((item) => ({ ...first, ...item }))],
  }
}

function ride(changes: Partial<BackendFahrtDto>): BackendFahrtDto {
  return {
    id: 1, version: '3.0.7+', geaendertAm: null, geaendertVon: null, titel: 'Standardfahrt', datum: `${day}00:00:00`, datumBis: null, zielort: 'Rathaus', fahrttyp: 'standard', startzeit: `${day}09:00:00`, endzeit: `${day}11:00:00`,
    bemerkung: 'Rampe nötig', status: 'Offen', fahrerId: null, fahrzeugId: 3, teilnehmer: [], anzahlFahrgaeste: 0, fahrerEingetragen: false, nurUebersicht: false, ...changes,
  }
}

/** The same ride, as the server has to get it back when nothing was changed. */
function unchanged({ teilnehmer, ...ride }: BackendFahrtDto): BackendFahrtWriteDto {
  // A draft without departure is kept at midnight, and sent without one.
  const hasDeparture = ride.fahrttyp === 'rental' || ride.status !== 'Gespeichert' || !ride.startzeit.endsWith('T00:00:00')
  return {
    fahrt: {
      titel: ride.titel, datum: ride.datum.slice(0, 10), datumBis: ride.datumBis?.slice(0, 10) ?? null, zielort: ride.zielort, fahrttyp: ride.fahrttyp,
      ...(hasDeparture ? { startzeit: ride.startzeit } : {}),
      endzeit: ride.endzeit ?? null, bemerkung: ride.bemerkung ?? null, status: ride.status, fahrerId: ride.fahrerId ?? null, fahrzeugId: ride.fahrzeugId ?? null, initiativeId: 1, tour: ride.tour ?? null,
    },
    teilnehmer: (teilnehmer ?? []).map(({ id, fahrgastId, vorname, nachname, telefonnummer, festnetznummer, handynummer, hinweise, hatBegleitperson = false, hilfsmittel = null, teilstrecken }) => {
      const there = teilstrecken!.find(({ art }) => (art ?? 'Hinfahrt') === 'Hinfahrt')!
      const back = teilstrecken!.find(({ art }) => art === 'Rueckfahrt')
      return {
        id, fahrgastId: fahrgastId ?? null, vorname, nachname, adresse: null, telefonnummer: telefonnummer ?? null, festnetznummer: festnetznummer ?? null, handynummer: handynummer ?? null, hinweise: hinweise ?? null, alsStammgastSpeichern: false, hatBegleitperson, hilfsmittel,
        abholadresse: there.abholadresse, zieladresse: there.zieladresse, startzeit: there.startzeit ?? null, terminzeit: there.terminzeit ?? null, endzeit: there.endzeit ?? null,
        rueckfahrt: back ? { abholadresse: back.abholadresse, zieladresse: back.zieladresse, startzeit: back.startzeit ?? null, endzeit: back.endzeit ?? null } : null,
        reihenfolge: null, status: null,
      }
    }),
  }
}

type Expected = { fahrt?: Partial<BackendFahrtWriteDto['fahrt']>; teilnehmer?: Record<number, Partial<BackendFahrtWriteDto['teilnehmer'][number]> | null>; added?: Partial<BackendFahrtWriteDto['teilnehmer'][number]> }

/** Only what is expected here may differ from what the server had. */
async function check(label: string, from: BackendFahrtDto, steps: Step[], expected: Expected = {}, status?: RideStatus) {
  const result = await save(from, steps, status)
  const before = unchanged(from)
  const byId = (list: BackendFahrtWriteDto['teilnehmer']) => [...list].sort((left, right) => (left.id ?? 999) - (right.id ?? 999))
  const passengers = before.teilnehmer.filter(({ id }) => expected.teilnehmer?.[id!] !== null).map((item) => ({ ...item, ...expected.teilnehmer?.[item.id!] }))
  const added = {
    id: null, fahrgastId: null, vorname: '', nachname: '', adresse: null, telefonnummer: null, festnetznummer: null, handynummer: null, hinweise: null, alsStammgastSpeichern: false, hatBegleitperson: false, hilfsmittel: null, abholadresse: '', zieladresse: '',
    startzeit: null, terminzeit: null, endzeit: null, rueckfahrt: null, reihenfolge: null, status: null,
  }
  assertEqual(result.sent && { ...result.sent, teilnehmer: byId(result.sent.teilnehmer) }, {
    fahrt: { ...before.fahrt, ...expected.fahrt },
    teilnehmer: byId([...passengers, ...(expected.added ? [{ ...added, ...expected.added }] : [])]),
  }, label)
  assertEqual([result.request, result.message, result.isOpen, result.inCalendar], ['PUT /api/v1/rides/1?version=3.0.7%2B', null, false, ['andere Fahrt', from.titel]], `${label}: gespeichert und im Kalender`)
}

const otherRide = ride({ id: 2, titel: 'andere Fahrt' })

// After midnight, two first names, a regular passenger and a driver who are not in the lists any more, no pickup time, two segments.
const nightRide = ride({
  datumBis: `${next}00:00:00`, startzeit: `${day}23:15:00`, endzeit: `${next}01:00:00`, status: 'Zugewiesen', fahrerId: 55, fahrerEingetragen: true,
  teilnehmer: [
    passenger(21, 'Anna Maria', 'von der Test', `${day}23:30:00`, { zieladresse: 'Klinik', endzeit: `${day}23:40:00` }, { zieladresse: 'Zuhause', startzeit: `${day}23:50:00`, endzeit: `${next}00:05:00` }),
    { ...passenger(22, 'Bert', 'Test', `${next}00:15:00`, { fahrgastId: 77, endzeit: `${next}00:40:00` }), alsStammgastGespeichert: true },
    // F02: numbers and notes belong to the ride and come back unchanged, line breaks included.
    passenger(23, 'Cora', 'Test', null, { hatBegleitperson: true, hilfsmittel: 'Rollator', festnetznummer: '040 23 23', handynummer: '0171 23', hinweise: 'Klingel defekt\nbitte anrufen' }),
  ],
})
const themeRide = ride({ titel: 'Markt', fahrttyp: 'theme', zielort: 'Marktplatz', teilnehmer: [passenger(31, 'Anna', 'Test', `${day}09:00:00`, { zieladresse: 'Marktplatz' })] })
const rental = ride({ titel: 'Testverein', fahrttyp: 'rental', zielort: '', datumBis: '2026-12-18T00:00:00', startzeit: `${day}08:00:00`, endzeit: '2026-12-18T06:00:00', status: 'Vermietung' })
const draft = ride({ status: 'Gespeichert', startzeit: `${day}00:00:00`, endzeit: null, zielort: '', fahrzeugId: null, bemerkung: null })
const spring = ride({ fahrzeugId: 9, datum: '2027-03-28T00:00:00', startzeit: '2027-03-28T01:30:00', endzeit: '2027-03-28T03:30:00', teilnehmer: [passenger(41, 'Anna', 'Test', '2027-03-28T02:30:00')] })
const twoDays = ride({ datumBis: `${next}00:00:00`, startzeit: `${day}08:00:00`, endzeit: `${next}12:00:00`, teilnehmer: [passenger(51, 'Anna', 'Test', `${day}08:00:00`), passenger(52, 'Bert', 'Test', `${day}14:00:00`)] })
const tooLong = ride({ datumBis: `${next}00:00:00`, endzeit: `${next}11:00:00`, teilnehmer: [passenger(71, 'Anna', 'Test', `${day}09:00:00`, { endzeit: `${next}10:00:00` })] })
const earlyRide = ride({ startzeit: `${day}00:30:00`, endzeit: `${day}01:30:00`, teilnehmer: [passenger(61, 'Anna', 'Test', `${day}00:30:00`)] })
const incomplete = { ...draft, teilnehmer: [passenger(42, '', '', null, { abholadresse: 'Testweg 1', zieladresse: '' })] }
// An appointment and a way back, which the same passenger row keeps.
const doctorRide = ride({
  teilnehmer: [passenger(81, 'Anna', 'Test', `${day}09:15:00`, { zieladresse: 'Praxis', terminzeit: `${day}09:45:00`, art: 'Hinfahrt' },
    { id: 811, abholadresse: 'Praxis', zieladresse: 'Testweg 81', startzeit: `${day}10:30:00`, endzeit: `${day}10:50:00`, terminzeit: null, art: 'Rueckfahrt' })],
})

for (const [label, item] of Object.entries({ nightRide, themeRide, rental, spring, twoDays, doctorRide })) {
  await check(`unverändert: ${label}`, item, [])
}
await check('unverändert: leerer Entwurf', draft, [], {}, 'saved')
await check('unverändert: unvollständiger Entwurf', incomplete, [], {}, 'saved')
await check('unverändert: Vermietung ohne Uhrzeiten', { ...rental, startzeit: `${day}00:00:00`, endzeit: null, status: 'Gespeichert' }, [], {}, 'saved')
// Only a draft can go without departure.
const published = await save(incomplete, [])
assertEqual([published.sent, published.message, published.isOpen], [null, MISSING_DEPARTURE_ERROR, true], 'Entwurf ohne Abfahrt veröffentlicht')
await check('unvollständiger Fahrgast bleibt beim Veröffentlichen', incomplete, [(dialog) => dialog.updateRideField('departureTime', '09:00')], { fahrt: { status: 'Offen', startzeit: `${day}09:00:00` } })

const change = (id: number, field: 'name' | 'phone' | 'pickupAddress' | 'destinationAddress' | 'time' | 'appointmentTime' | 'endTime' | 'returnTime' | 'returnPickupAddress' | 'returnDestinationAddress' | 'hilfsmittel', value: string): Step => (dialog) => dialog.updatePassengerField(id, field, value)
const remove = (id: number): Step => (dialog) => dialog.removePassengerField(id)
const add = (changes: Partial<Record<Parameters<typeof change>[1], string>>): Step[] => [
  (dialog) => dialog.addPassengerField(),
  ...Object.entries(changes).map(([field, value]): Step => (dialog) => dialog.updatePassengerField(dialog.activeRideForm!.passengers.at(-1)!.id, field as 'name', value)),
]

// F07: the order of the passengers. Only somebody who moves a passenger puts all of them in order, otherwise the
// server keeps what it has.
const move = (id: number, to: number): Step => (dialog) => dialog.movePassenger(id, to)
const inOrder = (order: Record<number, number>, from: BackendFahrtDto): BackendFahrtDto =>
  ({ ...from, teilnehmer: from.teilnehmer!.map(item => ({ ...item, teilstrecken: item.teilstrecken!.map(segment => ({ ...segment, reihenfolge: order[item.id] ?? null })) })) })
const sorted = inOrder({ 51: 1, 52: 2 }, twoDays)
const idsOf = (from: BackendFahrtDto) => mapBackendRideToCalendarRide(from).passengers.map(({ id }) => id)
// The server has put them in order already, also those with the same pickup time.
const swappedRide = { ...twoDays, teilnehmer: [...twoDays.teilnehmer!].reverse() }
assertEqual([idsOf(twoDays), idsOf(swappedRide)], [[51, 52], [52, 51]], 'Reihenfolge vom Server')
await check('unverändert: festgelegte Reihenfolge', sorted, [])
assertEqual([twoDays, sorted].map(from => mapBackendRideToCalendarRide(from).stored?.hasFixedPassengerOrder), [false, true], 'festgelegte Reihenfolge erkannt')
await check('Fahrgast nach oben', twoDays, [move(52, 0)], { teilnehmer: { 51: { reihenfolge: 2 }, 52: { reihenfolge: 1 } } })
await check('Fahrgast nach unten', nightRide, [move(21, 2)], { teilnehmer: { 21: { reihenfolge: 3 }, 22: { reihenfolge: 1 }, 23: { reihenfolge: 2 } } })
await check('hin und zurück legt die gezeigte Reihenfolge fest', twoDays, [move(52, 0), move(52, 1)], { teilnehmer: { 51: { reihenfolge: 1 }, 52: { reihenfolge: 2 } } })
await check('auf denselben Platz ist nichts verschoben', twoDays, [move(52, 1), move(51, -1), move(99, 0)])
await check('neuer Fahrgast an erster Stelle', twoDays, [...add({ name: 'Dora Neu', time: '09:00', destinationAddress: 'Rathaus' }), move(53, 0)], {
  teilnehmer: { 51: { reihenfolge: 2 }, 52: { reihenfolge: 3 } },
  added: { vorname: 'Dora', nachname: 'Neu', startzeit: `${day}09:00:00`, zieladresse: 'Rathaus', reihenfolge: 1 },
})
// Whatever comes last counts: after a move another pickup time or somebody new brings back the order of the pickup times.
await check('Abholzeit nach dem Verschieben', twoDays, [move(52, 0), change(52, 'time', '14:30')], { teilnehmer: { 52: { startzeit: `${day}14:30:00` } } })
await check('neuer Fahrgast nach dem Verschieben', twoDays, [move(52, 0), ...add({ name: 'Dora Neu', time: '09:00', destinationAddress: 'Rathaus' })], {
  added: { vorname: 'Dora', nachname: 'Neu', startzeit: `${day}09:00:00`, zieladresse: 'Rathaus' },
})
await check('Folgetag der Abholung nach dem Verschieben', twoDays, [move(52, 0), (dialog) => dialog.setFollowingDay({ passengerId: 51, field: 'time' }, true)],
  { teilnehmer: { 51: { startzeit: `${next}08:00:00` } } })
await check('Verschieben nach einer neuen Abholzeit', twoDays, [change(52, 'time', '14:30'), move(52, 0)],
  { teilnehmer: { 51: { reihenfolge: 2 }, 52: { reihenfolge: 1, startzeit: `${day}14:30:00` } } })
await check('andere Angaben und dieselbe Abholzeit nach dem Verschieben', twoDays, [move(52, 0), change(52, 'time', '14:00'), change(52, 'phone', '+49 000 999')],
  { teilnehmer: { 51: { reihenfolge: 2 }, 52: { reihenfolge: 1, telefonnummer: '+49 000 999' } } })
const sortedNew = await save(null, [...add({ name: 'Dora Neu', time: '09:00' }), move(2, 0)])
assertEqual(sortedNew.sent?.teilnehmer.map(({ nachname, reihenfolge }) => [nachname, reihenfolge]), [['Neu', 1], ['', 2]], 'Reihenfolge einer neuen Fahrt')

// One passenger, and nobody else.
await check('Telefonnummer', nightRide, [change(22, 'phone', '+49 000 999')], { teilnehmer: { 22: { telefonnummer: '+49 000 999' } } })
await check('Abholadresse', nightRide, [change(21, 'pickupAddress', 'Neuweg 1')], { teilnehmer: { 21: { abholadresse: 'Neuweg 1' } } })
await check('Vorname', nightRide, [change(23, 'name', 'Carla Test')], { teilnehmer: { 23: { vorname: 'Carla' } } })
await check('Nachname bei zwei Vornamen', nightRide, [change(21, 'name', 'Anna Maria Test')], { teilnehmer: { 21: { nachname: 'Test' } } })
await check('anderer Name ist kein Stammgast mehr', nightRide, [change(22, 'name', 'Bernd Test')], { teilnehmer: { 22: { vorname: 'Bernd', fahrgastId: null } } })
await check('anderer Stammgast in der Zeile', nightRide, [(dialog) => dialog.autofillPassengerFromKnownGuest(22, 5)],
  { teilnehmer: { 22: { fahrgastId: 5, vorname: 'Eva', nachname: 'Marie Stamm', telefonnummer: '+49 000 5', festnetznummer: '+49 000 55', handynummer: '+49 170 5', hinweise: 'Klingel defekt', abholadresse: 'Stammweg 5' } } })
// The departure is a field of its own now.
await check('spätere Abholzeit', nightRide, [change(21, 'time', '23:35')], { teilnehmer: { 21: { startzeit: `${day}23:35:00` } } })
// The form shows no title for a regular ride. One that was given earlier stays.
await check('eigener Titel einer Standardfahrt', { ...nightRide, titel: 'Fahrt zum Markt' }, [(dialog) => dialog.updateRideField('remarks', 'Klingel links')], { fahrt: { bemerkung: 'Klingel links' } })
await check('Abfahrt', nightRide, [(dialog) => dialog.updateRideField('departureTime', '23:00')], { fahrt: { startzeit: `${day}23:00:00` } })
await check('spätere Abholzeit nach Mitternacht', nightRide, [change(22, 'time', '00:20')], { teilnehmer: { 22: { startzeit: `${next}00:20:00` } } })
await check('späterer Ausstieg', nightRide, [change(22, 'endTime', '00:45')], { teilnehmer: { 22: { endzeit: `${next}00:45:00` } } })
// The form shows the segment that it saves.
await check('Ausstieg bei zwei Teilstrecken', nightRide, [change(21, 'endTime', '23:45')], { teilnehmer: { 21: { endzeit: `${day}23:45:00` } } })
assertEqual(mapBackendRideToCalendarRide(nightRide).passengers[0].endTime, '23:40', 'Ausstieg der ersten Teilstrecke')
// Deleting a driver used to leave the status of the ride behind. Without a driver it is open, so that somebody can take it.
assertEqual([null, 11].map(fahrerId => mapBackendRideToCalendarRide({ ...nightRide, status: 'Zugewiesen', fahrerId, fahrerEingetragen: fahrerId !== null }).status), ['open', 'assigned'], 'zugewiesen nur mit Fahrer')
// The same for a driver who cannot drive any more, although the ride keeps them. Servers before that do not say so.
for (const [fahrttyp, taken] of [['standard', 'assigned'], ['Themenfahrt', 'theme']]) {
  const withDriver = { ...nightRide, fahrttyp, status: 'Zugewiesen', fahrerId: 11, fahrerEingetragen: true }
  assertEqual([true, false, undefined].map(fahrerNichtMehrVerfuegbar => {
    const ride = mapBackendRideToCalendarRide({ ...withDriver, fahrerNichtMehrVerfuegbar })
    return [ride.status, ride.hasDriver, ride.hasInactiveDriver, ride.fahrerId]
  }), [['open', false, true, 11], [taken, true, false, 11], [taken, true, false, 11]], `${fahrttyp}: Fahrer nicht mehr aktiv`)
}
assertEqual(mapBackendRideToCalendarRide({ ...rental, status: 'Zugewiesen' }).status, 'rental', 'Vermietung bleibt Vermietung')
await check('ohne Ausstieg', nightRide, [change(22, 'endTime', '')], { teilnehmer: { 22: { endzeit: null } } })
await check('Begleitperson', nightRide, [(dialog) => dialog.updatePassengerField(22, 'hatBegleitperson', true)], { teilnehmer: { 22: { hatBegleitperson: true } } })
await check('Hilfsmittel', nightRide, [change(23, 'hilfsmittel', ' ')], { teilnehmer: { 23: { hilfsmittel: null } } })
await check('neuer Fahrgast nach Mitternacht', nightRide, add({ name: 'Dora Neu', time: '00:30', endTime: '00:50' }), { added: { vorname: 'Dora', nachname: 'Neu', startzeit: `${next}00:30:00`, endzeit: `${next}00:50:00` } })
await check('nur noch jemand nach Mitternacht', nightRide, [remove(21), change(22, 'time', '00:20')], { teilnehmer: { 21: null, 22: { startzeit: `${next}00:20:00` } } })
// The server refuses this one, and nobody is picked up a day too early.
await check('Abholung erst nach dem Ende', nightRide, [change(22, 'time', '01:15')], { teilnehmer: { 22: { startzeit: `${next}01:15:00` } } })
await check('Fahrt über zwei Tage', twoDays, [change(51, 'time', '08:05')], { fahrt: { startzeit: `${day}08:05:00` }, teilnehmer: { 51: { startzeit: `${day}08:05:00` } } })
await check('neuer Fahrgast einer Fahrt über zwei Tage', twoDays, add({ name: 'Dora Neu', time: '08:30' }), { added: { vorname: 'Dora', nachname: 'Neu', startzeit: `${day}08:30:00` } })
// It departs before midnight now, so what is before that is on the next day.
await check('Fahrt beginnt jetzt vor Mitternacht', earlyRide, [change(61, 'time', '23:45'), ...add({ name: 'Dora Neu', time: '00:40' }), (dialog) => dialog.updateRideField('departureTime', '23:45')], {
  fahrt: { datumBis: '2026-12-17', startzeit: `${day}23:45:00`, endzeit: `${next}01:30:00` }, teilnehmer: { 61: { startzeit: `${day}23:45:00` } },
  added: { vorname: 'Dora', nachname: 'Neu', startzeit: `${next}00:40:00` },
})
// The ride was entered with a wrong end date. The drop-off keeps its day, which the server then refuses.
await check('Ende am selben Tag', tooLong, [(dialog) => dialog.setFollowingDay('rideEnd', false)], { fahrt: { datumBis: null, endzeit: `${day}11:00:00` } })
await check('alle entfernt', nightRide, [remove(21), remove(22), remove(23)], { fahrt: { status: 'Gespeichert' }, teilnehmer: { 21: null, 22: null, 23: null } }, 'saved')
// F02: a change in the ride counts for this ride only; spaces inside stay, the ends are cut off when sending.
await check('Hinweise und Handynummer nur für diese Fahrt', nightRide, [
  (dialog) => dialog.updatePassengerField(23, 'hinweise', ' nur heute: Rollator und Stock '),
  (dialog) => dialog.updatePassengerField(23, 'handynummer', ''),
], { teilnehmer: { 23: { hinweise: 'nur heute: Rollator und Stock', handynummer: null } } })
await check('als Stammgast speichern', nightRide, [(dialog) => dialog.updatePassengerSaveAsGuest(23, true)], { teilnehmer: { 23: { alsStammgastSpeichern: true, adresse: 'Testweg 23' } } })
// Nothing is made up for a missing name. A draft may go without it, but nobody becomes a regular passenger then.
await check('Entwurf mit nur einem Namen', draft, [change(1, 'name', 'Max')], { added: { vorname: 'Max', nachname: '' } }, 'saved')
const cora = ride({ teilnehmer: [passenger(24, 'Cora', 'Cora', `${day}09:00:00`)] })
await check('doppelter Name bleibt', cora, [change(24, 'phone', '+49 000 999')], { teilnehmer: { 24: { telefonnummer: '+49 000 999' } } })
await check('doppelter Name als Stammgast', cora, [(dialog) => dialog.updatePassengerSaveAsGuest(24, true)], { teilnehmer: { 24: { alsStammgastSpeichern: true, adresse: 'Testweg 24' } } })
await check('Stammgast mit doppeltem Namen', nightRide, [(dialog) => dialog.autofillPassengerFromKnownGuest(22, 6)],
  { teilnehmer: { 22: { fahrgastId: 6, vorname: 'Cora', nachname: 'Cora', telefonnummer: '+49 000 5', festnetznummer: '+49 000 55', handynummer: '+49 170 5', hinweise: 'Klingel defekt', abholadresse: 'Stammweg 5' } } })
for (const [name, status] of [['Max', undefined], ['Max', 'saved'], [' ', 'saved']] as const) {
  const nameless = await save(cora, [change(24, 'name', name), (dialog) => dialog.updatePassengerSaveAsGuest(24, true)], status)
  assertEqual([nameless.sent, nameless.message, nameless.isOpen], [null, 'Wer als Stammgast gespeichert wird, braucht Vorname und Nachname. Bitte ergänze den Namen.', true], `Stammgast ohne ganzen Namen: ${name}, ${status}`)
}
await check('erster Fahrgast entfernt', nightRide, [remove(21)], { teilnehmer: { 21: null } })
await check('einer entfernt, einer dazu', nightRide, [remove(22), ...add({ name: 'Dora Neu', pickupAddress: 'Neuweg 1', destinationAddress: 'Rathaus', time: '23:50' })],
  { teilnehmer: { 22: null }, added: { vorname: 'Dora', nachname: 'Neu', abholadresse: 'Neuweg 1', zieladresse: 'Rathaus', startzeit: `${day}23:50:00` } })
await check('neuer Fahrgast ohne Uhrzeit', nightRide, add({ name: 'Dora Neu' }), { added: { vorname: 'Dora', nachname: 'Neu' } })
await check('neuer Fahrgast einer Themenfahrt', themeRide, add({ name: 'Dora Neu' }), { added: { vorname: 'Dora', nachname: 'Neu', zieladresse: 'Marktplatz' } })
await check('Termin', doctorRide, [change(81, 'appointmentTime', '10:00')], { teilnehmer: { 81: { terminzeit: `${day}10:00:00` } } })
await check('Rückfahrt später', doctorRide, [change(81, 'returnTime', '11:00')],
  { teilnehmer: { 81: { rueckfahrt: { abholadresse: 'Praxis', zieladresse: 'Testweg 81', startzeit: `${day}11:00:00`, endzeit: `${day}10:50:00` } } } })
// F08: the way back goes along with the way there, but an address of its own is never replaced.
const typing = (id: number, field: Parameters<typeof change>[1], ...values: string[]) => values.map((value) => change(id, field, value))
const setWayBack = (id: number, hasReturnTrip: boolean): Step => (dialog) => dialog.updatePassengerField(id, 'hasReturnTrip', hasReturnTrip)
const chooseGuest = (id: number): Step => (dialog) => dialog.autofillPassengerFromKnownGuest(id, 5)
const wayBack = (abholadresse: string, zieladresse: string) => ({ abholadresse, zieladresse, startzeit: `${day}10:30:00`, endzeit: `${day}10:50:00` })
const guestFive = { fahrgastId: 5, vorname: 'Eva', nachname: 'Marie Stamm', telefonnummer: '+49 000 5', festnetznummer: '+49 000 55', handynummer: '+49 170 5', hinweise: 'Klingel defekt', abholadresse: 'Stammweg 5' }
await check('Rückfahrt zum anderen Stammgast', doctorRide, [chooseGuest(81)], { teilnehmer: { 81: { ...guestFive, rueckfahrt: wayBack('Praxis', 'Stammweg 5') } } })
await check('eigenes Ziel der Rückfahrt bei einem anderen Stammgast', doctorRide, [change(81, 'returnDestinationAddress', 'Apotheke'), chooseGuest(81)],
  { teilnehmer: { 81: { ...guestFive, rueckfahrt: wayBack('Praxis', 'Apotheke') } } })
await check('Rückfahrt nach dem Wechsel neu angekreuzt', doctorRide, [setWayBack(81, false), chooseGuest(81), setWayBack(81, true)], { teilnehmer: { 81: { ...guestFive, rueckfahrt: wayBack('Praxis', 'Stammweg 5') } } })
await check('eigenes Ziel der Rückfahrt nach dem Abwählen', doctorRide, [change(81, 'returnDestinationAddress', 'Apotheke'), setWayBack(81, false), setWayBack(81, true)],
  { teilnehmer: { 81: { rueckfahrt: wayBack('Praxis', 'Apotheke') } } })
await check('Rückfahrt mit neuen Adressen der Hinfahrt', doctorRide, [...typing(81, 'pickupAddress', 'Testweg 8', 'Testweg 82'), ...typing(81, 'destinationAddress', '', 'Klinik')],
  { fahrt: { zielort: 'Klinik' }, teilnehmer: { 81: { abholadresse: 'Testweg 82', zieladresse: 'Klinik', rueckfahrt: wayBack('Klinik', 'Testweg 82') } } })
// While somebody types, the address of the way there is the same as the own one of the way back for a moment.
await check('eigenes Ziel der Rückfahrt beim Tippen', doctorRide, [change(81, 'returnDestinationAddress', 'Testweg 8'), ...typing(81, 'pickupAddress', 'Testweg 8', 'Testweg 89')],
  { teilnehmer: { 81: { abholadresse: 'Testweg 89', rueckfahrt: wayBack('Praxis', 'Testweg 8') } } })
await check('Ziel der Rückfahrt von Hand wieder gleich', doctorRide,
  [change(81, 'returnDestinationAddress', 'Apotheke'), change(81, 'pickupAddress', 'Testweg 8'), change(81, 'returnDestinationAddress', 'Testweg 8'), change(81, 'pickupAddress', 'Testweg 89')],
  { teilnehmer: { 81: { abholadresse: 'Testweg 89', rueckfahrt: wayBack('Praxis', 'Testweg 89') } } })
await check('ohne Rückfahrt', nightRide, [change(21, 'pickupAddress', 'Neuweg 1'), setWayBack(21, true), setWayBack(21, false)], { teilnehmer: { 21: { abholadresse: 'Neuweg 1' } } })
const newWayBack = await save(null, [setWayBack(1, true), ...typing(1, 'pickupAddress', 'T', 'Testweg 1'), change(1, 'destinationAddress', 'Praxis'), change(1, 'time', '09:00')])
assertEqual(newWayBack.sent?.teilnehmer[0].rueckfahrt, { abholadresse: 'Praxis', zieladresse: 'Testweg 1', startzeit: null, endzeit: null }, 'Rückfahrt vor den Adressen angekreuzt')
const themeWithReturn = (from: string) => ride({
  titel: 'Markt', fahrttyp: 'theme', zielort: 'Marktplatz',
  teilnehmer: [passenger(31, 'Anna', 'Test', `${day}09:00:00`, { zieladresse: 'Marktplatz' }, { id: 311, abholadresse: from, zieladresse: 'Testweg 31', startzeit: `${day}10:30:00`, endzeit: `${day}10:50:00`, art: 'Rueckfahrt' })],
})
const castle = ['Markt', 'S', 'Schloss'].map((value): Step => (dialog) => dialog.updateRideField('themeDestination', value))
for (const [from, to] of [['Marktplatz', 'Schloss'], ['Markt', 'Markt'], ['Apotheke', 'Apotheke']]) {
  await check(`Rückfahrt einer Themenfahrt ab ${from}`, themeWithReturn(from), castle, { fahrt: { zielort: 'Schloss' }, teilnehmer: { 31: { zieladresse: 'Schloss', rueckfahrt: wayBack(to, 'Testweg 31') } } })
}
// F03: any address can be typed, also one that is close to a saved target address.
for (const typed of ['Eigener Weg 7, 00000 Testort', 'Rathaus (Hintereingang)', 'rathaus neubau']) {
  await check(`freie Zieladresse: ${typed}`, nightRide, [change(22, 'destinationAddress', typed)], { teilnehmer: { 22: { zieladresse: typed } } })
  await check(`freie Adressen der Rückfahrt: ${typed}`, doctorRide, [change(81, 'returnPickupAddress', typed), change(81, 'returnDestinationAddress', `${typed} 2`)],
    { teilnehmer: { 81: { rueckfahrt: { abholadresse: typed, zieladresse: `${typed} 2`, startzeit: `${day}10:30:00`, endzeit: `${day}10:50:00` } } } })
  await check(`freies Ziel einer Themenfahrt: ${typed}`, themeRide, [(dialog) => dialog.updateRideField('themeDestination', typed)], { fahrt: { zielort: typed }, teilnehmer: { 31: { zieladresse: typed } } })
}
// A ride shows the address it was saved with, whatever has become of the target address since.
for (const [item, places] of [[nightRide, ['Klinik', 'Rathaus']], [doctorRide, ['Praxis', 'Testweg 81']], [themeRide, ['Marktplatz']]] as const) {
  const { html } = await save(item, [])
  assertEqual([...places.map((place) => html.includes(`value="${place}"`)), html.includes('Neubau')], [...places.map(() => true), false], `gespeicherte Adressen bleiben: ${places.join(', ')}`)
}
await check('Rückfahrt entfernt', doctorRide, [(dialog) => dialog.updatePassengerField(81, 'hasReturnTrip', false)], { teilnehmer: { 81: { rueckfahrt: null } } })

// The ride, and the passengers only as far as they depend on it.
await check('Datum', nightRide, [(dialog) => dialog.updateRideField('date', '2026-12-30')], {
  fahrt: { datum: '2026-12-30', datumBis: '2026-12-31', startzeit: '2026-12-30T23:15:00', endzeit: '2026-12-31T01:00:00' },
  teilnehmer: { 21: { startzeit: '2026-12-30T23:30:00', endzeit: '2026-12-30T23:40:00' }, 22: { startzeit: '2026-12-31T00:15:00', endzeit: '2026-12-31T00:40:00' } },
})
await check('Beginn einer Vermietung', rental, [(dialog) => dialog.setRentalDateFrom(''), (dialog) => dialog.setRentalDateFrom('2026-12-30')], {
  fahrt: { datum: '2026-12-30', datumBis: '2027-01-01', startzeit: '2026-12-30T08:00:00', endzeit: '2027-01-01T06:00:00' },
})
// A rental keeps its end, unless it would start after that. Then it keeps its length.
const rentalPeriods: Array<[string, Step[], string, string]> = [
  ['früherer Beginn', [(dialog) => dialog.setRentalDateFrom('2026-12-15')], '2026-12-15', '2026-12-18'],
  ['späterer Beginn', [(dialog) => dialog.setRentalDateFrom('2026-12-17')], '2026-12-17', '2026-12-18'],
  ['anderes Ende', [(dialog) => dialog.setRentalDateTo('2026-12-22'), (dialog) => dialog.setRentalDateFrom('2026-12-20')], '2026-12-20', '2026-12-22'],
  ['anderes Ende, danach verschoben', [(dialog) => dialog.setRentalDateTo('2026-12-17'), (dialog) => dialog.setRentalDateFrom('2026-12-21')], '2026-12-21', '2026-12-22'],
  ['verschoben und zurück', [(dialog) => dialog.setRentalDateFrom('2026-12-30'), (dialog) => dialog.setRentalDateFrom('2026-12-16')], '2026-12-16', '2026-12-18'],
  ['dreimal geändert', [(dialog) => dialog.setRentalDateFrom('2026-12-17'), (dialog) => dialog.setRentalDateTo('2026-12-20'), (dialog) => dialog.setRentalDateFrom('2026-12-21')], '2026-12-21', '2026-12-24'],
  ['Ende vor dem Beginn, danach berichtigt', [(dialog) => dialog.setRentalDateTo('2026-12-10'), (dialog) => dialog.setRentalDateFrom('2026-12-12')], '2026-12-12', '2026-12-12'],
  ['Beginn wird getippt', ['0002-12-16', '20261-12-16', '2026-12-17'].map((value): Step => (dialog) => dialog.setRentalDateFrom(value)), '2026-12-17', '2026-12-18'],
]
for (const [label, steps, from, to] of rentalPeriods) {
  await check(`Vermietung, ${label}`, rental, steps, { fahrt: { datum: from, datumBis: to, startzeit: `${from}T08:00:00`, endzeit: `${to}T06:00:00` } })
}
const newRental = await save(null, [
  (dialog) => dialog.loadRideIntoDialog(mapBackendRideToCalendarRide(rental, [])),
  (dialog) => dialog.openRideDialog('2026-12-05', 3),
  (dialog) => dialog.setRideType('rental'),
  (dialog) => dialog.setRentalDateFrom('2026-12-08'),
])
assertEqual([newRental.sent?.fahrt.fahrttyp, newRental.sent?.fahrt.datum, newRental.sent?.fahrt.datumBis], ['rental', '2026-12-08', '2026-12-08'], 'neue Vermietung nach einer anderen')
const rideAfterRental = await save(null, [
  (dialog) => dialog.loadRideIntoDialog(mapBackendRideToCalendarRide(rental, [])),
  (dialog) => dialog.openRideDialog('2026-12-05', 3),
  (dialog) => dialog.updatePassengerField(1, 'name', 'Dora Neu'),
  (dialog) => dialog.updatePassengerField(1, 'time', '10:00'),
])
assertEqual([rideAfterRental.sent?.fahrt.fahrttyp, rideAfterRental.sent?.fahrt.datum], ['standard', '2026-12-05'], 'a new ride after a rental is an ordinary one')
// Only the time until which the vehicle is needed: it is away from the start of the first day.
const untilNoon = await save(null, [
  (dialog) => dialog.openRideDialog('2026-12-08', 3),
  (dialog) => dialog.setRideType('rental'),
  (dialog) => dialog.setRentalDateFrom('2026-12-08'),
  (dialog) => dialog.setRentalTimeTo('12:00'),
])
assertEqual([untilNoon.sent?.fahrt.startzeit, untilNoon.sent?.fahrt.endzeit], ['2026-12-08T00:00:00', '2026-12-08T12:00:00'], 'neue Vermietung nur mit „Uhrzeit bis“')
// Until midnight of the same day is the whole day.
const untilMidnight = await save(null, [
  (dialog) => dialog.openRideDialog('2026-12-08', 3),
  (dialog) => dialog.setRideType('rental'),
  (dialog) => dialog.setRentalTimeTo('00:00'),
])
assertEqual([untilMidnight.sent?.fahrt.startzeit, untilMidnight.sent?.fahrt.endzeit], ['2026-12-08T00:00:00', null], 'neue Vermietung bis Mitternacht')
await check('Vermietung ohne „Uhrzeit von“', rental, [(dialog) => dialog.setRentalTimeFrom('')], { fahrt: { startzeit: `${day}00:00:00` } })
// The field is also empty while its date does not exist, like 31 November.
for (const clear of [(dialog: Dialog) => dialog.setRentalDateFrom(''), (dialog: Dialog) => dialog.setRentalDateTo('')]) {
  const incompleteRental = await save(rental, [clear])
  assertEqual([incompleteRental.sent, incompleteRental.message, incompleteRental.isOpen], [null, 'Bitte ein gültiges Datum von und bis auswählen.', true], 'Vermietung ohne Datum')
}
// The days are not swapped: which of the two is wrong, only the planner knows.
for (const [from, steps] of [
  [null, [(dialog) => dialog.openRideDialog('2027-01-10', 3), (dialog) => dialog.setRideType('rental'), (dialog) => dialog.setRentalDateTo('2027-01-08')]],
  [rental, [(dialog) => dialog.setRentalDateTo('2026-12-15')]],
] as Array<[BackendFahrtDto | null, Step[]]>) {
  const endsTooEarly = await save(from, steps)
  assertEqual([endsTooEarly.sent, endsTooEarly.message, endsTooEarly.isOpen], [null, '„Datum bis“ darf nicht vor „Datum von“ liegen.', true], `${from ? 'geänderte' : 'neue'} Vermietung mit Ende vor dem Beginn`)
}
await check('Bemerkung', nightRide, [(dialog) => dialog.updateRideField('remarks', 'Neu')], { fahrt: { bemerkung: 'Neu' } })
await check('zu kleines Fahrzeug', nightRide, [(dialog) => dialog.autofillFahrzeug(4)], { fahrt: { fahrzeugId: 4 } })
// "Fahrzeug auswählen" is a choice as well: a draft may go without a vehicle.
await check('Fahrzeug abgewählt', nightRide, [(dialog) => dialog.autofillFahrzeug(0)], { fahrt: { fahrzeugId: null, status: 'Gespeichert' } }, 'saved')
await check('Fahrzeug einer Vermietung abgewählt', rental, [(dialog) => dialog.autofillFahrzeug(0)], { fahrt: { fahrzeugId: null, status: 'Gespeichert' } }, 'saved')
await check('unbekanntes Fahrzeug', nightRide, [(dialog) => dialog.autofillFahrzeug(99)])
await check('Fahrer entfernt', nightRide, [(dialog) => dialog.updateRideField('driverName', '')], { fahrt: { fahrerId: null, status: 'Offen' } })
await check('anderer Fahrer', nightRide, [(dialog) => dialog.autofillFahrer(11)], { fahrt: { fahrerId: 11 } })
await check('Ziel einer Themenfahrt', themeRide, [(dialog) => dialog.updateRideField('themeDestination', 'Schloss')], { fahrt: { zielort: 'Schloss' }, teilnehmer: { 31: { zieladresse: 'Schloss' } } })
// The departure was the pickup of the passenger.
await check('Ziel einer Themenfahrt ohne Fahrgäste', themeRide, [remove(31), (dialog) => dialog.updateRideField('themeDestination', 'Schloss')], { fahrt: { zielort: 'Schloss', status: 'Gespeichert', startzeit: undefined }, teilnehmer: { 31: null } }, 'saved')

// A new ride has nothing from the one that was open before.
const createRide = [
  (dialog: Dialog) => dialog.loadRideIntoDialog(mapBackendRideToCalendarRide(nightRide, [])),
  (dialog: Dialog) => dialog.openRideDialog('2026-12-20', 3),
  (dialog: Dialog) => dialog.updatePassengerField(1, 'name', 'Dora Neu'),
  (dialog: Dialog) => dialog.updatePassengerField(1, 'time', '23:30'),
  (dialog: Dialog) => dialog.autofillFahrer(11),
]
const created = await save(null, createRide)
assertEqual([created.request, created.sent], ['POST /api/v1/rides', {
  fahrt: {
    titel: 'Standardfahrt', datum: '2026-12-20', datumBis: null, zielort: '', fahrttyp: 'standard', startzeit: '2026-12-20T23:30:00', endzeit: null,
    bemerkung: null, status: 'Zugewiesen', fahrerId: 11, fahrzeugId: 3, initiativeId: 1, tour: null,
  },
  teilnehmer: [{
    id: null, fahrgastId: null, vorname: 'Dora', nachname: 'Neu', adresse: null, telefonnummer: null, festnetznummer: null, handynummer: null, hinweise: null, alsStammgastSpeichern: false, hatBegleitperson: false, hilfsmittel: null, abholadresse: '', zieladresse: '',
    startzeit: '2026-12-20T23:30:00', terminzeit: null, endzeit: null, rueckfahrt: null, reihenfolge: null, status: null,
  }],
}], 'neue Fahrt')
assertEqual(created.inCalendar, ['andere Fahrt', 'Standardfahrt'], 'neue Fahrt im Kalender')

// Another type starts with an empty form. Saving that would delete the passengers of the ride.
assertEqual(created.html.includes('Vermietung'), true, 'neue Fahrt: Fahrtart wählbar')
assertEqual((await save(nightRide, [])).html.includes('Vermietung'), false, 'beim Bearbeiten: Fahrtart nicht wählbar')

const rideOfSomebodyElse = mapBackendRideToCalendarRide({ ...nightRide, nurUebersicht: true })
assertEqual((await save(nightRide, [])).canCheck(rideOfSomebodyElse), true, 'Disposition hakt überall ab')
canManageAsStaff = false
assertEqual((await save(nightRide, [])).canCheck(rideOfSomebodyElse), false, 'Fahrer hakt nur bei eigenen Fahrten ab')
canManageAsStaff = true

// A refusal keeps the form with everything that was entered, and says why.
const refusals: Array<[string, () => Response, string]> = [
  ['Grund vom Server', () => new Response('"Derselbe Stammgast kann nur einmal mitfahren."', { status: 400 }), 'Derselbe Stammgast kann nur einmal mitfahren.'],
  // F20: an error of the server may go away by itself, the message says so.
  ['Fehler im Server', () => new Response('{"title":"Error","status":500}', { status: 500 }), 'Die Fahrt konnte nicht gespeichert werden. Bitte versuche es in ein paar Minuten noch einmal.'],
  ['Fehlerseite', () => new Response('<html></html>', { status: 502 }), 'Die Fahrt konnte nicht gespeichert werden. Bitte versuche es in ein paar Minuten noch einmal.'],
  ['keine Verbindung', () => { throw new TypeError('fetch failed') }, 'Keine Verbindung zum Server. Bitte prüfe die Internetverbindung und versuche es noch einmal.'],
]
for (const [label, response, message] of refusals) {
  const refused = await save(nightRide, [change(22, 'phone', '+49 000 999')], undefined, response)
  assertEqual([refused.message, refused.isOpen, refused.reloads], [message, true, 1], label)
  const refusedRental = await save(rental, [], undefined, response)
  assertEqual([refusedRental.message, refusedRental.isOpen], [message, true], `Vermietung, ${label}`)
  const refusedNew = await save(null, add({ name: 'Dora Neu', time: '10:00' }), undefined, response)
  assertEqual([refusedNew.message, refusedNew.isOpen], [message, true], `neue Fahrt, ${label}`)
}

// F09: the tour of the vehicle, series and overlaps.
await check('Tour', nightRide, [(dialog) => dialog.updateRideField('tour', ' Vormittag ')], { fahrt: { tour: 'Vormittag' } })
await check('Tour entfernt', { ...nightRide, tour: 'Vormittag' }, [(dialog) => dialog.updateRideField('tour', ' ')], { fahrt: { tour: null } })

type SeriesWrite = BackendFahrtWriteDto & { regel?: unknown; einzelnGeaenderteEinbeziehen?: boolean }
const seriesAnswer = () => new Response(JSON.stringify({ id: 7, initiativeId: 1, regel: { regel: 'Woechentlich', intervall: 1, anzahl: 3 }, fahrten: [], unveraendert: 0 }))
const newSeries = await save(null, [...createRide, (dialog) => dialog.updateRideSeries({ series: { repeat: 'weekly', count: '3' } })], undefined, seriesAnswer)
assertEqual([newSeries.request, (newSeries.sent as SeriesWrite).regel, newSeries.sent?.fahrt.datum, newSeries.isOpen, newSeries.reloads, newSeries.inCalendar],
  ['POST /api/v1/ride-series', { regel: 'Woechentlich', intervall: 1, wochentage: null, ende: null, anzahl: 3 }, '2026-12-20', false, 1, ['andere Fahrt']], 'neue Serie')
assertEqual(['Serie erstellen', '3 Termine:', '20.12.2026, 27.12.2026, 03.01.2027'].map((text) => newSeries.html.includes(text)), [true, true, true], 'neue Serie: Vorschau der Termine')
const twoDaysAWeek = await save(null, [...createRide, (dialog) => dialog.updateRideSeries({ series: { repeat: 'weekly', weekdays: [7, 3], endMode: 'until', until: '2026-12-31' } })], undefined, seriesAnswer)
assertEqual((twoDaysAWeek.sent as SeriesWrite).regel, { regel: 'Woechentlich', intervall: 1, wochentage: [3, 7], ende: '2026-12-31', anzahl: null }, 'Serie an zwei Wochentagen bis zu einem Datum')
const tooMany = await save(null, [...createRide, (dialog) => dialog.updateRideSeries({ series: { repeat: 'daily', count: '400' } })], undefined, seriesAnswer)
assertEqual([tooMany.sent, tooMany.message, tooMany.isOpen], [null, 'Eine Serie kann höchstens 366 Termine haben.', true], 'zu viele Termine')

const seriesRide = ride({ serieId: 7, serie: { regel: 'Woechentlich', intervall: 1, wochentage: null, ende: null, anzahl: 4 }, teilnehmer: [passenger(91, 'Anna', 'Test', `${day}09:00:00`)] })
await check('Termin einer Serie einzeln', seriesRide, [(dialog) => dialog.updateRideField('remarks', 'Neu')], { fahrt: { bemerkung: 'Neu' } })
const following = await save(seriesRide, [
  (dialog) => dialog.updateRideField('date', '2026-12-30'),
  (dialog) => dialog.updateRideSeries({ seriesScope: 'following', includeChangedDates: true }),
  (dialog) => dialog.updateRideField('remarks', 'Neu'),
], undefined, seriesAnswer)
assertEqual([following.request, following.sent?.fahrt.datum, following.sent?.fahrt.bemerkung, (following.sent as SeriesWrite).einzelnGeaenderteEinbeziehen, following.isOpen, following.reloads],
  ['PUT /api/v1/rides/1/series?version=3.0.7%2B', '2026-12-16', 'Neu', true, false, 1], 'ab diesem Termin: Datum bleibt')
assertEqual(['Ab diesem Termin übernehmen', 'Auch einzeln geänderte Termine anpassen'].map((text) => following.html.includes(text)), [true, true], 'ab diesem Termin: Auswahl im Dialog')
assertEqual(following.notice, null, 'ab diesem Termin: alle Termine geändert, kein Hinweis')
const leftOut = await save(seriesRide, [(dialog) => dialog.updateRideSeries({ seriesScope: 'following' }), (dialog) => dialog.updateRideField('remarks', 'Neu')], undefined,
  () => new Response(JSON.stringify({ id: 7, initiativeId: 1, regel: { regel: 'Woechentlich', intervall: 1, anzahl: 4 }, fahrten: [], unveraendert: 3, fahrerBehalten: 0 })))
assertEqual([leftOut.isOpen, leftOut.notice], [false, 'Die Serie wurde gespeichert. 3 Termine blieben unverändert, weil sie einzeln geändert, abgeschlossen oder abgehakt sind.'],
  'ab diesem Termin: ausgelassene Termine werden gemeldet')

// The form starts from the ride as the server has it now: a driver may have entered themselves meanwhile.
const withDriver = { ...seriesRide, fahrerId: 11, fahrerEingetragen: true, status: 'Zugewiesen' }
answer = () => new Response(JSON.stringify(withDriver))
const current = await leftOut.loadCurrentRide(mapBackendRideToCalendarRide(seriesRide, drivers))
assertEqual([request, current.fahrerId, current.driverName], ['GET /api/v1/rides/1', 11, 'Frieda Fahrer'], 'Fahrt wird zum Bearbeiten frisch geladen')
answer = () => { throw new TypeError('Failed to fetch') }
assertEqual((await leftOut.loadCurrentRide(mapBackendRideToCalendarRide(seriesRide, drivers))).fahrerId, null, 'ohne Verbindung öffnet die Fahrt wie im Kalender')

const overlapAnswer = () => new Response(JSON.stringify({
  title: 'Mögliche Überschneidung', status: 409, detail: 'Das ausgewählte Fahrzeug ist in diesem Zeitraum bereits belegt.',
  ueberschneidungen: [{ art: 'Fahrzeug', hinweis: 'Das Fahrzeug fährt von 09:00 bis 11:00 Uhr eine andere Fahrt.', fahrtId: 2, startzeit: `${day}09:00:00`, ende: `${day}11:00:00`, termin: null }],
}), { status: 409, headers: { 'Content-Type': 'application/problem+json' } })
const overlap = await save(nightRide, [change(22, 'phone', '+49 000 999')], undefined, overlapAnswer)
assertEqual([overlap.message, overlap.isOpen, overlap.reloads, overlap.warning?.message, overlap.warning?.overlaps.map(({ fahrtId }) => fahrtId)],
  [null, true, 0, 'Das ausgewählte Fahrzeug ist in diesem Zeitraum bereits belegt.', [2]], 'Überschneidung ist ein Hinweis')
const overlapOfDraft = await save(draft, [], 'saved', overlapAnswer)
assertEqual(overlapOfDraft.warning?.status, 'saved', 'Hinweis merkt sich den Entwurf')
const newOverlap = await save(null, createRide, undefined, overlapAnswer)
assertEqual([newOverlap.message, newOverlap.isOpen, newOverlap.warning?.overlaps.length], [null, true, 1], 'neue Fahrt: Überschneidung ist ein Hinweis')
const confirmed = await save(nightRide, [change(22, 'phone', '+49 000 999')], undefined, undefined, { confirmOverlaps: true })
assertEqual([confirmed.request, confirmed.isOpen], ['PUT /api/v1/rides/1?version=3.0.7%2B&confirmOverlaps=true', false], 'Überschneidung bestätigt')
const confirmedSeries = await save(null, [...createRide, (dialog) => dialog.updateRideSeries({ series: { repeat: 'daily', count: '2' } })], undefined, seriesAnswer, { confirmOverlaps: true })
assertEqual(confirmedSeries.request, 'POST /api/v1/ride-series?confirmOverlaps=true', 'Überschneidung einer Serie bestätigt')

const notice = renderToStaticMarkup(createElement(RideOverlapNotice, {
  isSaving: false, onConfirm: nothing,
  warning: { message: 'Der ausgewählte Fahrer ist in diesem Zeitraum bereits eingeplant.', overlaps: [{ art: 'Fahrer', hinweis: 'Der Fahrer ist von 09:00 bis 10:00 Uhr eingeplant.', fahrtId: 2, startzeit: '2026-12-23T09:00:00', ende: '2026-12-23T10:00:00', termin: '2026-12-23T00:00:00' }] },
}))
assertEqual(['Termin am 23.12.2026: Der Fahrer ist von 09:00 bis 10:00 Uhr eingeplant.', 'Trotzdem speichern'].map((text) => notice.includes(text)), [true, true], 'Hinweis nennt den Termin')
// Only the list scrolls; the button stays below it, also with many overlaps on a phone held sideways, where
// the list takes a fifth of the height at most, and upright on a phone, where it takes a little less.
assertEqual([notice.indexOf('<ul class="mt-2 max-h-[min(12rem,15dvh)]') >= 0, notice.includes('sm:max-h-[min(12rem,20dvh)]'), notice.indexOf('</ul>') < notice.indexOf('Trotzdem speichern'), notice.match(/overflow-y-auto/g)?.length],
  [true, true, true, 1], 'Hinweis: nur die Liste scrollt')
// While saving, the button keeps the focus: it is marked, not disabled.
const savingNotice = renderToStaticMarkup(createElement(RideOverlapNotice, {
  isSaving: true, onConfirm: nothing,
  warning: { message: 'Der ausgewählte Fahrer ist in diesem Zeitraum bereits eingeplant.', overlaps: [] },
}))
assertEqual([savingNotice.includes('aria-disabled="true"'), /\sdisabled=""/.test(savingNotice), /\sdisabled=""|aria-disabled="/.test(notice)],
  [true, false, false], 'Hinweis: beim Speichern nur aria-disabled')
// F18: a driver who takes a ride can also leave it. The form has its own button for that.
const driverNotice = renderToStaticMarkup(createElement(RideOverlapNotice, {
  isSaving: false, onConfirm: nothing, onCancel: nothing, confirmLabel: 'Trotzdem anmelden', hint: 'Du bist noch nicht angemeldet.', warning: { message: 'Du bist in diesem Zeitraum abwesend.', overlaps: [] },
}))
assertEqual([driverNotice, notice].map((html) => ['Trotzdem anmelden', 'Du bist noch nicht angemeldet.', 'Abbrechen', 'Trotzdem speichern', 'Gespeichert wird erst'].map((text) => html.includes(text))),
  [[true, true, true, false, false], [false, false, false, true, true]], 'Hinweis für Fahrer')

// F13: somebody else saved the ride while it was open in the form.
const settled = () => new Promise((resolve) => setTimeout(resolve, 0))
const problem = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/problem+json' } })
const changedMessage = 'Diese Fahrt wurde inzwischen geändert. Bitte prüfe den aktuellen Stand und versuche es dann noch einmal.'
const deletedMessage = 'Diese Fahrt wurde inzwischen gelöscht.'
const changedAnswer = (vonDir = false) => problem(409, { title: 'Fahrt inzwischen geändert', detail: changedMessage, inzwischenGeaendert: true, vonDir })
const history: RideHistoryEntry[] = [{ zeitpunkt: '2026-12-15T09:05:00Z', person: 'Dora Dispo', art: 'Geaendert', aenderungen: [{ feld: 'Abfahrt', alt: '09:00', neu: '09:30', fahrgast: null }, { feld: 'Telefon', alt: null, neu: null, fahrgast: 'Anna Test' }] }]
const isWrite = (sentRequest: string) => !sentRequest.startsWith('GET ')
const conflictAnswer = (sentRequest: string) => isWrite(sentRequest) ? changedAnswer() : new Response(JSON.stringify(history))
const describe = (notice: RideChange | null) => notice && [notice.kind, notice.ride.version, 'message' in notice ? notice.message : null, 'changes' in notice ? notice.changes.length : null]

// The version is an unknown text, and an empty one is sent as well, so that the server can refuse it.
const refusal = async (response: () => Response, base = 'a+b/ü 1') => {
  answer = response
  return updateFahrt(1, base, unchanged(rental), { confirmOverlaps: true }).then(() => null, (error: unknown) => error)
}
const byMyself = await refusal(() => changedAnswer(true))
assertEqual([request, byMyself instanceof RideChangedError && [byMyself.message, byMyself.byYourself]], ['PUT /api/v1/rides/1?version=a%2Bb%2F%C3%BC+1&confirmOverlaps=true', [changedMessage, true]], 'Stand in der Adresse, selbst geändert')
const byOthers = await refusal(() => changedAnswer(), '')
assertEqual([request, byOthers instanceof RideChangedError && byOthers.byYourself], ['PUT /api/v1/rides/1?version=&confirmOverlaps=true', false], 'leerer Stand, von anderen geändert')
assertEqual([await refusal(() => problem(404, 'Fahrt wurde nicht gefunden.')) instanceof NotFoundError, await refusal(() => problem(409, { detail: 'Etwas anderes.' })) instanceof RideChangedError], [true, false], 'andere Ablehnungen')
// Safari before 17 does not know the size of the parameters.
const size = Object.getOwnPropertyDescriptor(URLSearchParams.prototype, 'size')!
delete (URLSearchParams.prototype as { size?: number }).size
await refusal(() => changedAnswer())
Object.defineProperty(URLSearchParams.prototype, 'size', size)
assertEqual(request, 'PUT /api/v1/rides/1?version=a%2Bb%2F%C3%BC+1&confirmOverlaps=true', 'Stand in der Adresse bei älteren Browsern')
answer = () => new Response('[]')
await getFahrtVerlauf(1)
assertEqual(request, 'GET /api/v1/rides/1/history', 'ganzer Verlauf')

const standardRide = ride({ teilnehmer: [passenger(21, 'Anna', 'Test', `${day}09:00:00`), passenger(22, 'Bert', 'Test', `${day}09:15:00`)] })
for (const [label, from, steps, url] of [
  ['Fahrt', standardRide, [], '/api/v1/rides/1'],
  ['Themenfahrt', themeRide, [], '/api/v1/rides/1'],
  ['Vermietung', rental, [], '/api/v1/rides/1'],
  ['Serie', seriesRide, [(dialog: Dialog) => dialog.updateRideSeries({ seriesScope: 'following' })], '/api/v1/rides/1/series'],
] as Array<[string, BackendFahrtDto, Step[], string]>) {
  const conflict = await save(from, steps, undefined, conflictAnswer)
  // The calendar has a newer state by now. A second try still names the one of the form, so nothing is overwritten.
  await conflict.actions.saveRide()
  await settled()
  const { change: conflictNotice, isOpen, message, reloads } = conflict.now()
  assertEqual([describe(conflictNotice), isOpen, message, reloads], [['conflict', '3.0.7+', changedMessage, 1], true, null, 2], `Konflikt, ${label}: Hinweis, Formular bleibt offen`)
  assertEqual(requests, Array(2).fill([`PUT ${url}?version=3.0.7%2B`, 'GET /api/v1/rides/1/history?since=3.0.7%2B']).flat(), `Konflikt, ${label}: Stand des Formulars`)
}
const withoutHistory = await save(standardRide, [], undefined, (sentRequest) => isWrite(sentRequest) ? changedAnswer(true) : new Response('', { status: 500 }))
await settled()
assertEqual([describe(withoutHistory.now().change), withoutHistory.now().message], [['conflict', '3.0.7+', changedMessage, 0], null], 'Konflikt ohne Verlauf: Hinweis ohne Liste')
const withoutVersion = await save(standardRide, [], undefined, () => problem(428, { detail: 'Bitte lade die Seite neu und versuche es noch einmal.' }))
assertEqual([withoutVersion.message, withoutVersion.change], ['Bitte lade die Seite neu und versuche es noch einmal.', null], 'Stand fehlt: normale Meldung')

// The answer comes after the form was closed, and another one may be open: that one is left alone.
const closedMeanwhile = async (from: BackendFahrtDto | null, response: (sentRequest: string) => Response, steps: Step[] = []) => {
  const late = await save(from, steps, undefined, (sentRequest, dialog) => {
    if (isWrite(sentRequest)) dialog.openRideDialog('2026-12-20', 3)
    return response(sentRequest)
  })
  await settled()
  return [late.isOpen, late.message, late.warning, late.change]
}
for (const [label, from] of Object.entries({ standardRide, rental, neu: null })) {
  assertEqual(await closedMeanwhile(from, () => new Response(JSON.stringify(from ?? standardRide)), from ? [] : createRide), [true, null, null, null], `späte Antwort, ${label}: anderes Formular bleibt offen`)
  for (const [refusedBy, response] of [['Konflikt', conflictAnswer], ['Überschneidung', overlapAnswer], ['Ablehnung', () => problem(400, 'Geht nicht.')]] as const) {
    assertEqual(await closedMeanwhile(from, response, from ? [] : createRide), [true, null, null, null], `späte Antwort, ${label}, ${refusedBy}: keine Meldung im anderen Formular`)
  }
}
assertEqual((await closedMeanwhile(seriesRide, seriesAnswer, [(dialog) => dialog.updateRideSeries({ seriesScope: 'following' })]))[0], true, 'späte Antwort, Serie: anderes Formular bleibt offen')

// The own changes on top of the current ride. Then the normal button saves it, with the version of now.
const changedRide: BackendFahrtDto = { ...standardRide, version: '4.0.7', startzeit: `${day}08:30:00`, bemerkung: 'Von Dora', teilnehmer: [passenger(21, 'Anna', 'Test', `${day}09:00:00`, { hinweise: 'Klingel defekt' }), passenger(23, 'Emil', 'Anders', `${day}09:20:00`)] }
const loadCurrent = (current: BackendFahrtDto): Step => (dialog) => { dialog.mergeCurrentRide(mapBackendRideToCalendarRide(current, drivers)) }
const mergedRide = await save(standardRide, [change(21, 'phone', '999'), change(22, 'phone', '888'), ...add({ name: 'Dora Neu', time: '09:30' }), loadCurrent(changedRide)])
assertEqual([mergedRide.request, mergedRide.sent?.fahrt.startzeit, mergedRide.sent?.fahrt.bemerkung], ['PUT /api/v1/rides/1?version=4.0.7', `${day}08:30:00`, 'Von Dora'], 'Zusammenführen: neuer Stand')
assertEqual(mergedRide.sent?.teilnehmer.map(({ id, vorname, telefonnummer, hinweise }) => [id, vorname, telefonnummer, hinweise]),
  [[21, 'Anna', '999', 'Klingel defekt'], [23, 'Emil', '+49 000 23', null], [null, 'Dora', null, null]], 'Zusammenführen: Fahrgäste')
// The server compares the form with the date of today, so an unchanged field has to come from there.
const mergedSeries = await save(seriesRide, [
  (dialog) => dialog.updateRideSeries({ seriesScope: 'following' }), (dialog) => dialog.updateRideField('remarks', 'Neu'), loadCurrent({ ...seriesRide, version: '4.0.8', datum: `${next}00:00:00`, startzeit: `${next}08:00:00`, endzeit: null }),
], undefined, seriesAnswer)
assertEqual([mergedSeries.request, mergedSeries.sent?.fahrt.datum, mergedSeries.sent?.fahrt.startzeit, mergedSeries.sent?.fahrt.endzeit, mergedSeries.sent?.fahrt.bemerkung],
  ['PUT /api/v1/rides/1/series?version=4.0.8', '2026-12-17', `${next}08:00:00`, null, 'Neu'], 'Zusammenführen: ab diesem Termin')
const mergedRental = await save(rental, [(dialog) => dialog.setRentalName('Mein Verein'), loadCurrent({ ...rental, version: '4.0.7', datumBis: '2026-12-20T00:00:00', endzeit: '2026-12-20T07:00:00', bemerkung: 'Von Dora' }), (dialog) => dialog.setRentalDateFrom('2026-12-19')])
assertEqual([mergedRental.request, mergedRental.sent?.fahrt.titel, mergedRental.sent?.fahrt.datumBis, mergedRental.sent?.fahrt.endzeit, mergedRental.sent?.fahrt.bemerkung],
  ['PUT /api/v1/rides/1?version=4.0.7', 'Mein Verein', '2026-12-20', '2026-12-20T07:00:00', 'Von Dora'], 'Zusammenführen: Vermietung')
assertEqual((await save(null, [(dialog) => dialog.loadRideIntoDialog(mapBackendRideToCalendarRide(standardRide)), (dialog) => dialog.openRideDialog('2026-12-20', 3), (dialog) => { loadCurrent(changedRide)(dialog); change(1, 'time', '10:00')(dialog) }])).request, 'POST /api/v1/rides', 'neue Fahrt hat keinen Stand')

/** Saves, is refused, and presses "Aktuellen Stand laden". */
async function reload(from: BackendFahrtDto, steps: Step[], current: () => Response, status?: RideStatus) {
  const refused = await save(from, steps, status, conflictAnswer)
  await settled()
  requests = []
  answer = current
  await refused.actions.loadCurrentState()
  await settled()
  return { ...refused.now(), requests, calendar: refused.calendar().map(({ version }) => version) }
}
const json200 = (body: unknown) => () => new Response(JSON.stringify(body))
const reloaded = await reload(standardRide, [(dialog) => dialog.updateRideField('remarks', 'Meine'), change(22, 'phone', '888')], json200(changedRide))
assertEqual([reloaded.requests, reloaded.merged, reloaded.calendar, reloaded.warning, reloaded.isOpen], [['GET /api/v1/rides/1'], ['4.0.7'], ['3.0.7+', '4.0.7'], null, true], 'aktueller Stand geladen, nichts gespeichert')
assertEqual(reloaded.change && 'hasOwnChanges' in reloaded.change && [reloaded.change.kind, reloaded.change.ride.version, reloaded.change.hasOwnChanges, reloaded.change.changedByBoth, reloaded.change.removedPassengers, reloaded.change.message],
  ['reloaded', '4.0.7', true, ['Bemerkungen: Von Dora'], ['Bert Test'], null], 'Hinweis nach dem Laden')
// The refusal was about another date of the series. This one is as it was, so what the server said still counts.
const otherDate = await reload(seriesRide, [(dialog) => dialog.updateRideSeries({ seriesScope: 'following' }), (dialog) => dialog.updateRideField('remarks', 'Neu')], json200({ ...seriesRide, version: '3.1.7' }))
assertEqual(otherDate.change?.kind === 'reloaded' && [otherDate.change.message, otherDate.change.hasOwnChanges], [changedMessage, true], 'anderer Termin der Serie geändert')
const leftOver = async (from: BackendFahrtDto, status?: RideStatus) => {
  const { change: left } = await reload(from, [], json200({ ...from, version: '4.0.7' }), status)
  return left?.kind === 'reloaded' && left.hasOwnChanges
}
// Publishing a draft, or the other way round, is something of one's own without a change in the form.
assertEqual([await leftOver(standardRide), await leftOver(standardRide, 'saved'), await leftOver({ ...standardRide, status: 'Gespeichert' }), await leftOver({ ...standardRide, status: 'Gespeichert' }, 'saved')],
  [false, true, true, false], 'nichts Eigenes übrig, außer Entwurf oder Veröffentlichung')
const gone = await reload(standardRide, [], () => problem(404, 'Fahrt wurde nicht gefunden.'))
assertEqual([describe(gone.change), gone.isOpen, gone.reloads, gone.merged, gone.deleted], [['deleted', '3.0.7+', null, null], true, 2, [], ['1 single']], 'beim Laden gelöscht')
const offline = await reload(standardRide, [], () => { throw new TypeError('Failed to fetch') })
assertEqual([describe(offline.change), offline.change?.kind === 'conflict' && offline.change.error], [['conflict', '3.0.7+', changedMessage, 1], 'Keine Verbindung zum Server. Bitte prüfe die Internetverbindung und versuche es noch einmal.'], 'ohne Verbindung bleibt der Hinweis')

// The server also misses a vehicle or a passenger with 404.
const deletedMeanwhile = await save(standardRide, [], undefined, () => problem(404, 'Fahrt wurde nicht gefunden.'))
assertEqual([describe(deletedMeanwhile.change), deletedMeanwhile.message, deletedMeanwhile.isOpen, deletedMeanwhile.reloads, deletedMeanwhile.deleted], [['deleted', '3.0.7+', null, null], null, true, 1, ['1 single']], 'beim Speichern gelöscht')
const withoutVehicle = await save(standardRide, [], undefined, (sentRequest) => isWrite(sentRequest) ? problem(404, 'Fahrzeug wurde nicht gefunden.') : new Response(JSON.stringify(standardRide)))
assertEqual([withoutVehicle.change, withoutVehicle.message, withoutVehicle.reloads, withoutVehicle.deleted], [null, 'Fahrzeug wurde nicht gefunden.', 1, []], 'nur das Fahrzeug fehlt')
answer = () => problem(404, 'Fahrt wurde nicht gefunden.')
const failure = (action: () => Promise<unknown>) => action().then(() => null, (error: Error) => error.message)
assertEqual([await failure(() => withoutVehicle.loadCurrentRide(mapBackendRideToCalendarRide(standardRide))), withoutVehicle.now().reloads, withoutVehicle.now().deleted], [deletedMessage, 2, ['1 single']], 'gelöschte Fahrt lässt sich nicht bearbeiten')

// Deleting: the version of the question, and the calendar as it is afterwards.
async function remains(scope: 'single' | 'following' | 'all', response: (sentRequest: string) => Response) {
  const asked = { ...mapBackendRideToCalendarRide(standardRide), version: '3.0.7 Rückfrage' }
  const deletion = await save(standardRide, [], undefined, () => problem(400, 'nicht gespeichert'), undefined, asked)
  requests = []
  answer = response
  const message = await failure(() => deletion.actions.confirmDeleteRide(scope))
  const { reloads, pendingDelete, deleted } = deletion.now()
  return [requests, message, reloads - deletion.reloads, pendingDelete === null, deletion.calendar().length, deleted.join()]
}
const version = 'version=3.0.7+R%C3%BCckfrage'
const deletedAnswer = json200({ geloescht: 2, behalten: 0 })
assertEqual(await remains('single', deletedAnswer), [[`DELETE /api/v1/rides/1?${version}`], null, 1, true, 1, '1 single'], 'einzeln gelöscht und neu geladen')
assertEqual(await remains('following', deletedAnswer), [[`DELETE /api/v1/rides/1/series?${version}`], null, 1, true, 2, '1 following'], 'ab diesem Termin gelöscht')
assertEqual(await remains('all', deletedAnswer), [[`DELETE /api/v1/rides/1/series?${version}&all=true`], null, 1, true, 2, '1 all'], 'ganze Serie gelöscht')
for (const scope of ['single', 'all'] as const) {
  assertEqual((await remains(scope, () => changedAnswer())).slice(1), [changedMessage, 1, true, 2, ''], `Löschen (${scope}): inzwischen geändert`)
  assertEqual((await remains(scope, () => problem(404, 'Fahrt wurde nicht gefunden.'))).slice(1), [deletedMessage, 1, true, 2, '1 single'], `Löschen (${scope}): schon gelöscht`)
  assertEqual((await remains(scope, () => problem(400, 'Geht nicht.'))).slice(1), ['Geht nicht.', 1, false, 2, ''], `Löschen (${scope}): abgelehnt, Rückfrage bleibt`)
}

// Drivers enter themselves and take themselves out for the ride they see.
const { actions: driverActions, now: driverNow } = withoutVehicle
const shownRide = { ...mapBackendRideToCalendarRide(standardRide, drivers), version: '5' }
requests = []
answer = json200({})
await driverActions.toggleDriverSelfAssignment(shownRide)
await driverActions.toggleDriverSelfAssignment({ ...shownRide, status: 'assigned', fahrerId: 11, driverName: 'Frieda Fahrer', hasDriver: true })
assertEqual(requests, ['POST /api/v1/rides/1/self-registration?version=5', 'DELETE /api/v1/rides/1/self-registration?version=5'], 'Übernehmen und Austragen mit Stand')
// F18: planned elsewhere or absent at that time, the driver is asked first. Only the answer to that is sent as confirmed.
requests = []
answer = (sentRequest) => sentRequest.includes('confirmOverlaps=true') ? new Response('{}')
  : problem(409, { title: 'Mögliche Überschneidung', detail: 'Du bist in diesem Zeitraum bereits eingeplant.', ueberschneidungen: [{ art: 'Fahrer', hinweis: 'Du bist schon eingeplant.', fahrtId: 2, startzeit: `${day}09:00:00`, ende: `${day}10:00:00` }] })
const askedDriver = await driverActions.toggleDriverSelfAssignment(shownRide).then(() => null, (error: unknown) => error)
assertEqual(askedDriver instanceof RideOverlapError && [askedDriver.message, askedDriver.overlaps.length], ['Du bist in diesem Zeitraum bereits eingeplant.', 1], 'Übernehmen: Rückfrage bei Überschneidung')
await driverActions.toggleDriverSelfAssignment(shownRide, { confirmOverlaps: true })
assertEqual(requests, ['POST /api/v1/rides/1/self-registration?version=5', 'POST /api/v1/rides/1/self-registration?version=5&confirmOverlaps=true'], 'Übernehmen: trotzdem')
answer = () => problem(409, { detail: 'Diese Fahrt hat schon jemand anderes übernommen.', inzwischenGeaendert: true, vonDir: false })
const reloadsBefore = driverNow().reloads
assertEqual([await failure(() => driverActions.toggleDriverSelfAssignment(shownRide)), driverNow().reloads - reloadsBefore], ['Diese Fahrt hat schon jemand anderes übernommen.', 1], 'schon von jemand anderem übernommen')
// Taken, given back and taken after the question. What was refused does not count.
assertEqual([driverNow().assigned, driverNow().deleted], [[1, 1, 1], ['1 single']], 'Übernehmen: gespeichert')
answer = () => problem(404, 'Fahrt wurde nicht gefunden.')
assertEqual([await failure(() => driverActions.toggleDriverSelfAssignment(shownRide)), driverNow().assigned.length, driverNow().deleted], ['Fahrt wurde nicht gefunden.', 3, ['1 single', '1 single']], 'Übernehmen: inzwischen gelöscht')

/** Ticks Anna off. The ride has changed meanwhile, so the server refuses the first try, or all of them. */
async function tick(current: BackendFahrtDto | null, checked = true, refusesAll = false) {
  requests = []
  answer = (sentRequest) => {
    if (sentRequest.startsWith('GET ')) return current ? new Response(JSON.stringify(current)) : problem(404, 'Fahrt wurde nicht gefunden.')
    return refusesAll || sentRequest.includes('version=5') ? changedAnswer() : new Response('{}')
  }
  return [await failure(() => driverActions.togglePassengerCompleted(shownRide, 21, checked)), requests.map((item) => item.replace('/api/v1/', ''))]
}
const first = 'PATCH participants/21/completion?version=5'
const again = 'PATCH participants/21/completion?version=6'
const loads = 'GET rides/1'
const anna = (changes: object = {}): BackendFahrtDto => ({ ...standardRide, version: '6', bemerkung: 'Neu', teilnehmer: [{ ...passenger(21, 'Anna', 'Test', `${day}09:00:00`), ...changes }] })
assertEqual(await tick(anna()), [null, [first, loads, again]], 'Abhaken trotz geänderter Bemerkung')
assertEqual(await tick(anna(), true, true), [changedMessage, [first, loads, again]], 'Abhaken: nur einmal wiederholt')
assertEqual(await tick(anna({ vorname: 'Emil' })), [changedMessage, [first, loads]], 'Abhaken: jemand anderes in der Zeile')
assertEqual(await tick(anna({ istAbgehakt: true })), [changedMessage, [first, loads]], 'Abhaken: schon abgehakt')
assertEqual(await tick(anna({ istAbgehakt: true }), false), [null, [first, loads, again]], 'Haken entfernen')
assertEqual(await tick({ ...standardRide, version: '6', teilnehmer: [] }), [changedMessage, [first, loads]], 'Abhaken: nicht mehr in der Fahrt')
assertEqual(await tick(null), [changedMessage, [first, loads]], 'Abhaken: Fahrt lässt sich nicht laden')

// The notice below the form.
const showChange = (changeNotice: Record<string, unknown>, isLoading = false) => renderToStaticMarkup(createElement(RideChangeNotice, {
  isBusy: isLoading, isLoading, onLoadCurrent: nothing, notice: { ride: shownRide, ...changeNotice } as unknown as ComponentProps<typeof RideChangeNotice>['notice'],
}))
const contains = (html: string, texts: string[]) => texts.filter((text) => !html.includes(text))
const conflictHtml = showChange({ kind: 'conflict', message: changedMessage, changes: history })
assertEqual(contains(conflictHtml, ['role="alert"', changedMessage, 'am 15.12.2026 um 10:05 Uhr von Dora Dispo', 'Abfahrt: 09:30 (vorher 09:00)', 'Anna Test: Telefon geändert', 'Aktuellen Stand laden', 'Deine Eingaben bleiben erhalten.']), [], 'Konflikthinweis')
assertEqual([conflictHtml.includes('Trotzdem'), conflictHtml.match(/<button/g)?.length, conflictHtml.includes('aria-busy')], [false, 1, false], 'Konflikthinweis: nur ein Knopf')
const conflictWithoutList = showChange({ kind: 'conflict', message: changedMessage, changes: [], error: 'Keine Verbindung.' })
assertEqual([conflictWithoutList.includes('<ul'), conflictWithoutList.includes('Keine Verbindung.')], [false, true], 'Konflikthinweis ohne Liste')
const loadingHtml = showChange({ kind: 'conflict', message: changedMessage, changes: [] }, true)
assertEqual([contains(loadingHtml, ['aria-disabled="true"', 'aria-busy="true"', 'Lädt …']), loadingHtml.includes('Aktuellen Stand laden')], [[], false], 'Konflikthinweis: beim Laden')
assertEqual([contains(showChange({ kind: 'deleted' }), [deletedMessage]), showChange({ kind: 'deleted' }).includes('<button')], [[], false], 'Hinweis: gelöscht')

// The notice above the entries, once the current state is loaded.
const own = { hasOwnChanges: true, message: null as string | null, changedByBoth: ['Bemerkungen: Rollstuhl nötig', 'Telefon (Anna Test): 456'], removedPassengers: ['Bert Test'], addedTwice: ['Dora Neu'], alreadyThere: ['Fahrer'], formKey: null }
const showReloaded = (changes: Partial<typeof own> = {}, followingDates = false) => renderToStaticMarkup(createElement(RideReloadedNotice, {
  isLoading: false, followingDates, notice: { kind: 'reloaded', ride: shownRide, ...own, ...changes },
}))
const noLists = { changedByBoth: [], removedPassengers: [], addedTwice: [], alreadyThere: [] }
const reloadedHtml = showReloaded()
assertEqual(contains(reloadedHtml, ['role="alert"', 'Der aktuelle Stand ist geladen.', 'Deine Eingaben sind noch da.', 'speichere noch einmal', 'Bemerkungen: Rollstuhl nötig', 'Telefon (Anna Test): 456', 'Bert Test', 'zweimal in der Fahrt: Dora Neu']), [], 'Hinweis: Stand geladen')
assertEqual([reloadedHtml.includes('<button'), reloadedHtml.includes('Fahrer'), reloadedHtml.includes('folgenden Termine')], [false, false, false], 'Hinweis: einzelne Fahrt')
const nothingLeft = showReloaded({ ...noLists, hasOwnChanges: false })
assertEqual([contains(nothingLeft, ['Deine Änderungen sind schon gespeichert.']), nothingLeft.includes('noch einmal'), nothingLeft.includes('folgenden Termine'), nothingLeft.includes('<ul')], [[], false, false, false], 'Hinweis: nichts Eigenes übrig')
assertEqual(contains(showReloaded({ ...noLists, hasOwnChanges: false }, true), ['an diesem Termin', 'folgenden Termine']), [], 'Hinweis: nichts Eigenes übrig in einer Serie')
const otherDateMessage = 'Die Termine am 28.12.2026 und 30.12.2026 wurden inzwischen geändert.'
const askedToCheck = 'Bitte prüfe den aktuellen Stand und versuche es dann noch einmal.'
assertEqual(showReloaded({ message: `${otherDateMessage} ${askedToCheck}` }, true).includes(askedToCheck), false, 'Hinweis: die Bitte steht nur einmal da')
assertEqual(contains(showReloaded({ message: `${otherDateMessage} ${askedToCheck}` }, true), ['Deine Eingaben sind noch da.', otherDateMessage, 'auch für die folgenden Termine', 'Was dort geändert wurde, siehst du im Kalender.', 'nicht auf die folgenden Termine übertragen: Fahrer']), [], 'Hinweis: in einer Serie')

// "Schon gespeichert" is only true until somebody types again.
const alreadySaved: Step = (dialog) => {
  const current = mapBackendRideToCalendarRide({ ...standardRide, version: '4.0.7' }, drivers)
  dialog.setRideChangeNotice({ kind: 'reloaded', ride: current, message: null, ...dialog.mergeCurrentRide(current)! })
}
const savedText = ['Deine Änderungen sind schon gespeichert.', 'Deine Eingaben sind noch da.']
assertEqual(contains((await save(standardRide, [alreadySaved])).html, savedText), [savedText[1]], 'schon gespeichert')
assertEqual(contains((await save(standardRide, [alreadySaved, (dialog) => dialog.updateRideField('remarks', 'Noch etwas')])).html, savedText), [savedText[0]], 'schon gespeichert, danach weiter getippt')
const savedRental: Step = (dialog) => {
  const current = mapBackendRideToCalendarRide({ ...rental, version: '4.0.7' }, drivers)
  dialog.setRideChangeNotice({ kind: 'reloaded', ride: current, message: null, ...dialog.mergeCurrentRide(current)! })
}
assertEqual(contains((await save(rental, [savedRental])).html, savedText), [savedText[1]], 'Vermietung schon gespeichert')
assertEqual(contains((await save(rental, [savedRental, (dialog) => dialog.setRentalName('Anderer Verein')])).html, savedText), [savedText[0]], 'Vermietung schon gespeichert, danach weiter getippt')

// A refusal stands next to the buttons, where it is seen and read out.
const refusedHtml = (await save(standardRide, [(dialog) => dialog.setRideSaveError('Keine Verbindung.')])).html
assertEqual(/<footer[^>]*>.*<div role="alert"[^>]*>Keine Verbindung\.<\/div>.*Abbrechen/s.test(refusedHtml), true, 'Meldung steht bei den Knöpfen')

// A ride that has just been saved is newer than the answer of a reload still on its way. That one is asked for again.
let data = {} as ReturnType<typeof useDashboardData>
renderToStaticMarkup(createElement(function Data() {
  data = useDashboardData({ selectedInitiativeId: 1, visiblePeriod: { from: '2026-12-14', to: '2026-12-20' }, canManageInitiatives: false, canManagePassengers: true, canViewRides: true, canViewDrivers: true })
  return null
}))
requests = []
answer = json200([])
data.setCalendarRides((rides) => rides)
assertEqual(requests.length, 0, 'ohne laufendes Neuladen wird nichts geladen')
const running = data.reloadFahrten()
data.setCalendarRides((rides) => rides)
await running
await settled()
assertEqual(requests, Array(2).fill('GET /api/v1/rides?from=2026-12-14&to=2026-12-20&initiativeId=1'), 'laufendes Neuladen wird wiederholt, nur für die sichtbaren Tage')

// The day: who changed a ride last and its history are only for planning. Drivers see neither.
const later = async () => undefined
function day16(item: CalendarRide, view: Partial<ComponentProps<typeof DayDialog>> = {}) {
  return renderToStaticMarkup(createElement(DayDialog, {
    dialogHeading: '', selectedDayRides: [item], hasDriverDayView: true, dayRole: 'dispo', setDayRole: nothing, isFahrer: false, isRideCrudRestricted: false, ridePendingDelete: null, expandedRideIds: [],
    collapsedDriverRideIds: [], ownDriverId: null, fahrzeugListe: [], absences: [], absencesOfDay: [], hasAbsenceError: false, blockedPeriods, dayBlocks: [], closeDayDialog: nothing, openRideDialogForSelection: nothing, openEditRideDialog: nothing, requestDeleteRide: later, cancelDeleteRide: nothing,
    confirmDeleteRide: async () => null, exportRide: later, toggleRideExpanded: nothing, toggleDriverRideCollapsed: nothing, toggleDriverSelfAssignment: nothing, onRefusedAfterClosing: nothing, canToggleDriverAssignment: () => false, isAssignedByDisposition: false, canManagePassengerChecks: () => false,
    togglePassengerCompleted: nothing, ...view,
  }))
}
requests = []
const lastChange = { geaendertAm: '2026-12-15T09:05:00Z', geaendertVon: 'Dora Dispo' }
const lastChangeText = 'Zuletzt geändert am 15.12.2026 um 10:05 Uhr von Dora Dispo'
for (const [label, item] of Object.entries({ standardRide, themeRide, rental })) {
  const changedItem = mapBackendRideToCalendarRide({ ...item, ...lastChange })
  assertEqual([changedItem.version, changedItem.changedAt, changedItem.changedByName], ['3.0.7+', lastChange.geaendertAm, 'Dora Dispo'], `${label}: Stand und letzte Änderung`)
  for (const dayRole of ['dispo', 'fahrer'] as const) {
    assertEqual(contains(day16(changedItem, { dayRole }), [lastChangeText, `aria-label="Verlauf anzeigen: ${changedItem.title}"`, 'aria-expanded="false"']), [], `${label}, ${dayRole}: letzte Änderung`)
    const forDrivers = day16(changedItem, { dayRole, isRideCrudRestricted: true })
    assertEqual([forDrivers.includes('Zuletzt geändert'), forDrivers.includes('Verlauf')], [false, false], `${label}, ${dayRole}: nicht für Fahrer`)
  }
}
assertEqual(contains(day16(mapBackendRideToCalendarRide({ ...standardRide, ...lastChange, geaendertVon: null })), ['um 10:05 Uhr von einem gelöschten Konto']), [], 'letzte Änderung: gelöschtes Konto')
const neverChanged = day16(mapBackendRideToCalendarRide(standardRide))
assertEqual([neverChanged.includes('Zuletzt geändert'), neverChanged.includes('Verlauf anzeigen'), requests], [false, true, []], 'nie geändert, Verlauf noch nicht geladen')
const checkedOff = mapBackendRideToCalendarRide({ ...standardRide, teilnehmer: [{ ...passenger(21, 'Anna', 'Test', null), istAbgehakt: true }] })
assertEqual([day16(checkedOff, { ridePendingDelete: checkedOff }), day16(checkedOff, { ridePendingDelete: mapBackendRideToCalendarRide(standardRide) })].map((html) => html.includes('ist schon 1 Fahrgast abgehakt')), [true, false], 'Rückfrage nennt abgehakte Fahrgäste')

// F04: a ride whose driver is absent is marked in both views. A driver reads it about the own absence.
const drivenRide = mapBackendRideToCalendarRide({ ...standardRide, status: 'Zugewiesen', fahrerId: 11, fahrerEingetragen: true, geplantesEnde: `${day}11:00:00` }, drivers)
const sick: Absence[] = [{ id: 1, fahrerId: 11, von: `${day}10:30:00`, bis: `${next}00:00:00`, art: 'Krank', version: 'Stand 1' }]
for (const dayRole of ['dispo', 'fahrer'] as const) {
  assertEqual(contains(day16(drivenRide, { dayRole, absences: sick }), ['Fahrer abwesend:', 'Frieda Fahrer, Krank, Mi., 16.12.2026, ab 10:30 Uhr']), [], `${dayRole}: Fahrer abwesend`)
  assertEqual(day16(drivenRide, { dayRole, absences: [{ ...sick[0], fahrerId: 1 }] }).includes('abwesend'), false, `${dayRole}: ein anderer Fahrer ist abwesend`)
  const own = day16(drivenRide, { dayRole, absences: sick, isFahrer: true, isRideCrudRestricted: true })
  assertEqual([own.includes('Du bist abwesend:'), own.includes('Fahrer abwesend')], [true, false], `${dayRole}: eigene Abwesenheit`)
}
// The day names the absent drivers, also without a ride.
for (const selectedDayRides of [[drivenRide], []]) {
  assertEqual(contains(day16(drivenRide, { selectedDayRides, absencesOfDay: [{ ...sick[0], name: 'Frieda Fahrer' }] }), ['Abwesend</p>', 'Frieda Fahrer: Krank, Mi., 16.12.2026, ab 10:30 Uhr']), [], `${selectedDayRides.length} Fahrten: Abwesende des Tages`)
}
assertEqual(day16(drivenRide, { hasAbsenceError: true }).includes('Die Abwesenheiten der Fahrer konnten nicht geladen werden.'), true, 'Abwesenheiten nicht geladen')

// F18: where the disposition assigns the rides, drivers read that instead of finding a button. Only at rides they could take
// or give back otherwise, and not in the view for planning.
const assignedHint = 'Die Fahrten teilt in deiner Initiative die Disposition ein.'
const openRide = mapBackendRideToCalendarRide(standardRide)
for (const [view, shown] of [
  [{ dayRole: 'fahrer', isAssignedByDisposition: true }, true],
  [{ dayRole: 'fahrer', isAssignedByDisposition: false }, false],
  [{ dayRole: 'dispo', isAssignedByDisposition: true }, false],
] as const) {
  assertEqual(day16(openRide, view).includes(assignedHint), shown, `Hinweis zur Disposition: ${JSON.stringify(view)}`)
}
assertEqual([day16(drivenRide, { dayRole: 'fahrer', isAssignedByDisposition: true, ownDriverId: 11 }), day16(drivenRide, { dayRole: 'fahrer', isAssignedByDisposition: true, ownDriverId: 1 })]
  .map((html) => html.includes(assignedHint)), [true, false], 'Hinweis zur Disposition: nur bei der eigenen Fahrt')

// F19: a blocked vehicle is marked in the form and at the rides planned with it, only while it is blocked.
const optionsOf = (html: string) => [...html.matchAll(/<option value="[34]"[^>]*>([^<]*)</g)].map(([, text]) => text.split(' – ')[3] ?? '')
const blockedText = 'Das Fahrzeug ist gesperrt:'
const plannedRide = { ...standardRide, geplantesEnde: `${day}11:00:00` }
for (const [von, bis, marks, isMarked] of [
  ['2026-12-16T00:00:00', '2026-12-17T00:00:00', ['gesperrt', ''], true],
  ['2026-12-16T10:00:00', '2026-12-16T12:00:00', ['zeitweise gesperrt', ''], true],
  ['2026-12-16T11:00:00', '2026-12-16T12:00:00', ['', ''], false],
] as const) {
  blockedPeriods = [{ id: 1, fahrzeugId: 3, von, bis, grund: 'Werkstatt' }]
  const { html } = await save(standardRide, [])
  assertEqual([optionsOf(html), html.includes(blockedText), html.includes('(Werkstatt)')], [marks, isMarked, isMarked], `Auswahl, gesperrt ab ${von}`)
  assertEqual(day16(mapBackendRideToCalendarRide(plannedRide)).includes('Fahrzeug gesperrt'), isMarked, `Tagesplan, gesperrt ab ${von}`)
}
blockedPeriods = [{ id: 1, fahrzeugId: 3, von: '2026-12-16T10:00:00', bis: '2026-12-16T12:00:00', grund: null }]
const newRide = await save(null, [(dialog) => dialog.setRideType('standard')])
assertEqual([optionsOf(newRide.html)[0], newRide.html.includes(blockedText)], ['zeitweise gesperrt', true], 'Auswahl: ohne Abfahrt zählt der ganze Tag')
assertEqual(optionsOf((await save(rental, [])).html)[0] !== '', true, 'Auswahl der Vermietung')
const badges = [plannedRide, { ...plannedRide, status: 'Abgeschlossen', fahrerId: 11 }, { ...plannedRide, fahrzeugId: 4 }].map((item) => day16(mapBackendRideToCalendarRide(item)).includes('Fahrzeug gesperrt'))
assertEqual(badges, [true, false, false], 'Tagesplan: nicht bei einer gefahrenen Fahrt oder einem anderen Fahrzeug')
blockedPeriods = []

const showHistory = (entries: RideHistoryEntry[] | null, error: string | null = null) => renderToStaticMarkup(createElement(RideHistoryView, { entries, error, onRetry: nothing }))
const retention = 'Ältere Einträge werden nach Ablauf der Aufbewahrungsfrist gelöscht.'
assertEqual([showHistory(null).includes('Verlauf wird geladen'), showHistory(null).includes(retention)], [true, false], 'Verlauf lädt')
assertEqual(contains(showHistory(null, 'Keine Verbindung.'), ['role="alert"', 'Keine Verbindung.', 'Noch einmal versuchen']), [], 'Verlauf: Fehler')
assertEqual(contains(showHistory([]), ['Keine Einträge vorhanden.', retention]), [], 'Verlauf: leer')
assertEqual(contains(showHistory(history), ['Geändert am 15.12.2026 um 10:05 Uhr von Dora Dispo', 'Abfahrt: 09:30 (vorher 09:00)', retention]), [], 'Verlauf ohne Anlegen')
const complete = showHistory([...history, { zeitpunkt: '2026-12-01T08:00:00Z', person: null, art: 'Angelegt', aenderungen: [] }])
assertEqual([contains(complete, ['Angelegt am 01.12.2026 um 09:00 Uhr von einem gelöschten Konto']), complete.includes(retention)], [[], false], 'Verlauf vollständig')

await vite.close()
