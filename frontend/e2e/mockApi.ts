import type { Page, Route } from '@playwright/test'
import type { DutyTime, DutyTimeInput } from '../src/types/DutyTime'

// Synthetic data for the mobile views; no real person or initiative.

export const driver = {
  id: 3,
  username: 'fahrer.test',
  email: 'fahrer@example.invalid',
  activeRole: 'fahrer',
  vorname: 'Erika',
  nachname: 'Beispiel',
  strasse: 'Musterweg 1',
  postleitzahl: '12345',
  ort: 'Musterstadt',
  telefonnummer: '0123 456789',
  bemerkung: null,
  fuehrerscheinklasse: 'B',
  letzteG25: '2026-03-01',
  naechsteG25: '2029-03-01',
  aktiv: true,
  roles: ['fahrer'],
  initiative: { id: 1, name: 'Testinitiative' },
  fahrer: { id: 7, bemerkung: null, aktiv: true },
  accountStatus: 'active',
}

export const password = 'Test-Passwort-1'

// As the backend answers a wrong e-mail address or password.
export const loginRejected = 'Anmeldung nicht möglich. Bitte prüfe E-Mail-Adresse und Passwort.'

// Today in the time zone of the app, as the calendar opens on it.
export function today() {
  return new Intl.DateTimeFormat('sv-SE', { timeZone: 'Europe/Berlin' }).format(new Date())
}

function passenger(
  id: number,
  rideId: number,
  vorname: string,
  nachname: string,
  date: string,
  pickup: string,
  extra: { rueckfahrt?: string; hilfsmittel?: string; begleitperson?: boolean; handynummer?: string; festnetznummer?: string; hinweise?: string } = {},
) {
  const teilstrecken = [{
    id: id * 10,
    fahrtTeilnehmerId: id,
    abholadresse: 'Lange Dorfstraße 123a, 12345 Musterstadt-Oberdorf',
    zieladresse: 'Gemeinschaftspraxis am Marktplatz, Bahnhofstraße 45, 12345 Musterstadt',
    startzeit: `${date}T${pickup}:00`,
    terminzeit: null,
    endzeit: null,
    reihenfolge: null as number | null,
    art: 'Hinfahrt',
  }]
  if (extra.rueckfahrt) {
    teilstrecken.push({
      id: id * 10 + 1,
      fahrtTeilnehmerId: id,
      abholadresse: 'Gemeinschaftspraxis am Marktplatz, Bahnhofstraße 45, 12345 Musterstadt',
      zieladresse: 'Lange Dorfstraße 123a, 12345 Musterstadt-Oberdorf',
      startzeit: `${date}T${extra.rueckfahrt}:00`,
      terminzeit: null,
      endzeit: null,
      reihenfolge: null,
      art: 'Rueckfahrt',
    })
  }
  return {
    id,
    fahrtId: rideId,
    fahrgastId: null,
    vorname,
    nachname,
    adresse: null,
    telefonnummer: '0170 1234567',
    // F02: further numbers and notes of the passenger, kept with the ride.
    festnetznummer: extra.festnetznummer ?? null,
    handynummer: extra.handynummer ?? null,
    hinweise: extra.hinweise ?? null,
    istAbgehakt: false,
    abgehaktAm: null,
    istTemporaer: true,
    alsStammgastGespeichert: false,
    hatBegleitperson: extra.begleitperson ?? false,
    hilfsmittel: extra.hilfsmittel ?? null,
    teilstrecken,
  }
}

type Passenger = ReturnType<typeof passenger>

export type Ride = {
  id: number
  // F13: what the client has seen, sent back with every change. Here "changes of the ride"."check marks".
  version: string
  geaendertAm: string | null
  geaendertVon: string | null
  titel: string
  datum: string
  datumBis: string | null
  zielort: string
  fahrttyp: string
  startzeit: string
  endzeit: string | null
  geplantesEnde: string
  bemerkung: string | null
  status: string
  angelegtVonUserName: string
  fahrerId: number | null
  fahrzeugId: number
  teilnehmer: Passenger[]
  belegung: unknown
  anzahlFahrgaeste: number
  fahrerEingetragen: boolean
  fahrerNichtMehrVerfuegbar: boolean
  nurUebersicht: boolean
  tour: string | null
  serieId: number | null
  serieEinzelnGeaendert: boolean
  serie: unknown
}

// A time of the day a number of minutes later, "09:30" plus 45 is "10:15".
function later(time: string, minutes: number) {
  const total = Number(time.slice(0, 2)) * 60 + Number(time.slice(3, 5)) + minutes
  return `${String(Math.floor(total / 60)).padStart(2, '0')}:${String(total % 60).padStart(2, '0')}`
}

// Without an end of its own a ride takes the usual hour, as the server plans it.
export function ride(id: number, date: string, start: string, overrides: Partial<Ride> = {}, minutes = 60): Ride {
  return {
    id,
    version: '1.0',
    geaendertAm: null,
    geaendertVon: null,
    titel: 'Einkaufsfahrt',
    datum: `${date}T00:00:00`,
    datumBis: null,
    zielort: 'Musterstadt',
    fahrttyp: 'Standard',
    startzeit: `${date}T${start}:00`,
    endzeit: null,
    geplantesEnde: `${date}T${later(start, minutes)}:00`,
    bemerkung: null,
    status: 'Offen',
    angelegtVonUserName: 'Disposition Test',
    fahrerId: null,
    fahrzeugId: 1,
    teilnehmer: [],
    belegung: null,
    anzahlFahrgaeste: 0,
    fahrerEingetragen: false,
    fahrerNichtMehrVerfuegbar: false,
    nurUebersicht: true,
    tour: null,
    serieId: null,
    serieEinzelnGeaendert: false,
    serie: null,
    ...overrides,
  }
}

export function buildRides(date = today()) {
  const ownPassengers = [
    passenger(101, 1, 'Anna', 'Testperson', date, '09:00', {
      rueckfahrt: '11:30',
      hilfsmittel: 'Rollator',
      handynummer: '0151 2345678',
      festnetznummer: '(01234) 56 78-90',
      hinweise: 'Klingel defekt, bitte vorher anrufen. Wartet bei Regen im Hausflur neben den Briefkästen.',
    }),
    passenger(102, 1, 'Bernd', 'Beispielmann-Mustermann', date, '09:15', { begleitperson: true }),
  ]
  return [
    ride(1, date, '08:45', {
      titel: 'Arztfahrt und Einkauf mit Rückfahrt',
      status: 'Zugewiesen',
      fahrerId: 7,
      fahrerEingetragen: true,
      nurUebersicht: false,
      bemerkung: 'Bitte an der Haustür klingeln, Aufzug im Hinterhof.',
      teilnehmer: ownPassengers,
      anzahlFahrgaeste: 2,
      tour: 'Nord',
      belegung: {
        kapazitaet: 8,
        maximaleBelegung: 3,
        abschnitte: [
          { startzeit: `${date}T08:45:00`, endzeit: `${date}T09:15:00`, belegt: 1, frei: 7 },
          { startzeit: `${date}T09:15:00`, endzeit: `${date}T12:00:00`, belegt: 3, frei: 5 },
        ],
      },
    }),
    ride(2, date, '14:00', { titel: 'Themenfahrt zum Weihnachtsmarkt mit Kaffee und Kuchen im Gemeindehaus', anzahlFahrgaeste: 5 }),
    ride(3, date, '16:30', { titel: 'Fahrt zur Tagespflege', anzahlFahrgaeste: 1 }),
    // Short rides, four of them at the same time: the day view has to keep time and title readable.
    ride(4, date, '12:00', { anzahlFahrgaeste: 2 }, 60),
    ride(5, date, '12:00', { anzahlFahrgaeste: 1 }, 30),
    ride(6, date, '12:15', { anzahlFahrgaeste: 3 }, 60),
    ride(7, date, '12:30', { anzahlFahrgaeste: 1 }, 30),
  ]
}

const vehicles = [{
  id: 1,
  kennzeichen: 'XX-BB 101',
  bezeichnung: 'Bürgerbus 1',
  kapazitaet: 8,
  kilometerstand: 12345,
  betriebsaufnahme: '2024-01-01',
  bemerkung: null,
  status: 'Aktiv',
  aktiv: true,
  initiativeId: 1,
  initiativeName: 'Testinitiative',
  letzteWartung: null,
  naechsteWartung: null,
  offeneSchaeden: 0,
}]

const drivers = [{
  fahrerId: 7,
  benutzerId: 3,
  name: 'Erika Beispiel',
  email: driver.email,
  telefonnummer: driver.telefonnummer,
  fahrzeug: null,
  status: 'Aktiv',
  aktiv: true,
  bemerkung: null as string | null,
  nachname: 'Beispiel',
  fahrerSeit: '2020-01-01',
  dienstzeiten: [] as DutyTime[],
}]
// F04: somebody new and somebody who does not drive any more, whom only the disposition gets and only on request.
export const furtherDrivers: typeof drivers = [
  { ...drivers[0], fahrerId: 8, benutzerId: 4, name: 'Max Albrecht', nachname: 'Albrecht', telefonnummer: '0123 987654', fahrerSeit: dayFromToday(-30),
    dienstzeiten: [1, 2, 3, 4, 5].map(wochentag => ({ id: 800 + wochentag, wochentag, von: '08:00:00', bis: '12:00:00' })) },
  { ...drivers[0], fahrerId: 9, benutzerId: 5, name: 'Ina Zander', nachname: 'Zander', status: 'Inaktiv', aktiv: false, bemerkung: 'Hat aufgehört', fahrerSeit: '2019-01-01' },
]

// F16: guests ask for the vehicle, the disposition decides.
export function rentalRequest(id: number, day: string, overrides: Record<string, unknown> = {}) {
  return {
    id,
    initiativeId: 1,
    initiative: 'Testinitiative',
    fahrzeugId: 1 as number | null,
    fahrzeug: 'Bürgerbus 1 (XX-BB 101)' as string | null,
    von: `${day}T09:00:00`,
    bis: `${day}T17:00:00`,
    zweck: 'Vereinsausflug',
    personenzahl: 6,
    mieter: 'Sportverein Musterstadt',
    ansprechperson: 'Erika Beispiel' as string | null,
    telefon: '0170 1234567',
    email: 'gast@example.invalid' as string | null,
    bemerkung: null as string | null,
    status: 'Offen',
    antwort: null as string | null,
    angelegtAm: `${today()}T06:00:00Z`,
    bearbeitetAm: null as string | null,
    bearbeitetVon: null as string | null,
    fahrtId: null as number | null,
    ...overrides,
  }
}

type RentalRequest = ReturnType<typeof rentalRequest>

// F04: when the driver cannot drive. A whole day ends at midnight of the next one.
export type Absence = { id: number; fahrerId: number; von: string; bis: string; art: string }

// F03: addresses the disposition uses again and again.
export const initiatives = [{ id: 1, name: 'Testinitiative' }, { id: 2, name: 'Nachbarinitiative Oberdorf' }]
  .map(entry => ({ ...entry, beschreibung: null, angelegtAm: '2026-01-01T00:00:00Z', geaendertAm: null }))

// F17: whoever a broadcast can reach. The last one belongs to another initiative.
export const broadcastRecipients = [
  { id: 3, name: 'Erika Beispiel', initiativeId: 1, roles: ['Fahrer'] },
  { id: 4, name: 'Max Muster', initiativeId: 1, roles: ['Disponent', 'Fahrer'] },
  { id: 5, name: 'Sportverein Musterstadt', initiativeId: 1, roles: ['Gast'] },
  { id: 6, name: 'Nadia Nachbarin', initiativeId: 2, roles: ['Fahrer'] },
].map(entry => ({ ...entry, initiativeName: initiatives.find(({ id }) => id === entry.initiativeId)!.name }))

export function broadcast(id: number, subject: string, statuses: string[], recipientGroup = 'Alle aktiven Nutzer (Testinitiative)') {
  return {
    id: `00000000-0000-0000-0000-${String(id).padStart(12, '0')}`, type: 'GeneralInfo', subject, message: 'Ab Januar gelten neue Zeiten.', recipientGroup, status: 'Pending',
    createdByUserId: 3, createdByName: 'Disposition Test' as string | null, createdAt: '2026-12-01T08:00:00Z', sentAt: null,
    recipients: statuses.map((status, index) => ({
      id: `r${index}`, userId: index, email: 'e***@example.invalid', displayName: broadcastRecipients[index].name, status,
      errorMessage: status === 'Failed' ? 'E-Mail konnte nicht versendet werden.' : null, sentAt: null, createdAt: '2026-12-01T08:00:00Z',
    })),
  }
}

export function targetAddress(id: number, bezeichnung: string, overrides: Record<string, unknown> = {}) {
  return {
    id,
    bezeichnung,
    adresse: 'Bahnhofstraße 45, 12345 Musterstadt',
    hinweise: null as string | null,
    initiativeId: 1,
    initiativeName: 'Testinitiative',
    ...overrides,
  }
}

type TargetAddress = ReturnType<typeof targetAddress>

// A day of the calendar a number of days from today.
export function dayFromToday(days: number) {
  const [year, month, day] = today().split('-').map(Number)
  return new Date(Date.UTC(year, month - 1, day + days)).toISOString().slice(0, 10)
}

// role 'disponent' plans the rides: the day plan shows editing and deleting. role 'gast' only sees the calendar
// and the own rental requests. role 'admin' looks after all initiatives.
type MockOptions = { signedIn?: boolean; notices?: unknown[]; role?: 'fahrer' | 'disponent' | 'gast' | 'admin' }

type BlockedPeriod = { id: number; fahrzeugId: number; von: string; bis: string; grund: string | null }

type Change = { feld: string; alt: string | null; neu: string | null; fahrgast: string | null }

export type MockApi = {
  unhandled: string[]
  // F13: somebody else changes a ride, or deletes it, while the page is open.
  changeRide: (id: number, changes: Partial<Ride>, aenderungen: Change[]) => void
  deleteRide: (id: number) => void
  // F16: when the vehicle is needed, and what guests have asked for, newest first.
  occupancy: { fahrzeugId: number; von: string; bis: string }[]
  // F19: when the vehicle is not available.
  blockedPeriods: BlockedPeriod[]
  rentalRequests: RentalRequest[]
  // F04: the drivers, only one unless a test adds others, and their absences.
  drivers: typeof drivers
  absences: Absence[]
  // F18: whether the drivers of the initiative take open rides themselves.
  driversMayTakeRides: boolean
  // F03: what the server sends, for the disposition only the addresses of its own initiative.
  targetAddresses: TargetAddress[]
  // F17: what was sent, newest first.
  broadcasts: ReturnType<typeof broadcast>[]
}

export const colleague = 'Vera Vertretung'

// Answers all requests to /api/ like the backend would for a driver; anything not covered is
// answered with 404 and listed in unhandled, so that a test can fail on it.
export async function mockApi(page: Page, { signedIn = false, notices = [], role = 'fahrer' }: MockOptions = {}): Promise<MockApi> {
  let session = signedIn
  const rides = buildRides()
  const profile = { ...driver, fahrer: { ...driver.fahrer, aktiv: role !== 'gast' }, activeRole: role, roles: [role] }
  // F13: a change has to name the version it is based on. Here that is the entry itself.
  const versionOf = (entry: object) => JSON.stringify(entry)
  const withVersion = <T extends object>(entry: T) => ({ ...entry, version: versionOf(entry) })
  const refuseOldVersion = (route: Route, version: unknown, entry: object, changed = 'Diese Angaben wurden inzwischen geändert.') => typeof version !== 'string' || !version
    ? json(route, { title: 'Stand der Angaben fehlt', detail: 'Bitte lade die Seite neu und versuche es noch einmal.' }, 428)
    : version === versionOf(entry) ? null : json(route, { title: 'Angaben inzwischen geändert', detail: changed, inzwischenGeaendert: true }, 409)
  // The disposition changes only a part of the profile, which has a version of its own.
  const driverPart = () => {
    const { telefonnummer, strasse, postleitzahl, ort, bemerkung, fahrer } = profile
    return { telefonnummer, strasse, postleitzahl, ort, bemerkung, remarkOfDriver: fahrer.bemerkung ?? bemerkung }
  }
  const currentProfile = () => ({ ...withVersion(profile), fahrer: { ...profile.fahrer, version: versionOf(driverPart()) } })
  // F12: the mails this role can choose. Guests have no profile.
  const mails = (role === 'fahrer' ? ['NeueFahrten', 'EigeneAnmeldungen', 'Aenderungen', 'KurzfristigeAenderungen', 'Absagen']
    : ['FahrerGesucht', 'UebernommeneFahrten', 'Mietanfragen']).map(art => ({ art, ausgewaehlt: true }))
  let dailyOverview = { um: null as string | null }
  // F13: the changes of the rides, newest first, each with the count of changes it led to.
  const history = rides.map(({ id }) => ({
    rideId: id, count: 1, entry: { zeitpunkt: `${today()}T05:00:00Z`, person: 'Disposition Test' as string | null, art: 'Angelegt', aenderungen: [] as Change[] },
  }))
  const countOf = (version: string) => Number(version.split('.')[0])
  const countChange = (target: Ride, person: string, aenderungen: Change[]) => {
    const [changes, checkMarks] = target.version.split('.').map(Number)
    const zeitpunkt = `${today()}T06:00:00Z`
    Object.assign(target, { version: `${changes + 1}.${checkMarks}`, geaendertAm: zeitpunkt, geaendertVon: person })
    history.unshift({ rideId: target.id, count: changes + 1, entry: { zeitpunkt, person, art: 'Geaendert', aenderungen } })
  }
  const deleteRide = (id: number) => { rides.splice(rides.findIndex(entry => entry.id === id), 1) }
  const state: MockApi = {
    unhandled: [],
    changeRide: (id, changes, aenderungen) => {
      const target = rides.find(entry => entry.id === id)!
      Object.assign(target, changes)
      countChange(target, colleague, aenderungen)
    },
    deleteRide,
    occupancy: [],
    blockedPeriods: [],
    rentalRequests: [],
    drivers: drivers.map(entry => ({ ...entry, dienstzeiten: [...entry.dienstzeiten] })),
    absences: [],
    driversMayTakeRides: true,
    targetAddresses: [],
    broadcasts: [],
  }

  const json = (route: Route, body: unknown, status = 200) =>
    route.fulfill({ status, contentType: 'application/json', body: JSON.stringify(body) })

  await page.route(url => url.pathname.startsWith('/api/'), async route => {
    const request = route.request()
    const { pathname, searchParams } = new URL(request.url())
    const method = request.method()
    const key = `${method} ${pathname}`

    if (key === 'POST /api/v1/auth/refresh') {
      return session ? json(route, { token: 'test-token' }) : json(route, { message: 'Nicht angemeldet.' }, 401)
    }
    if (key === 'POST /api/v1/auth/login') {
      const body = request.postDataJSON() as { email: string; password: string }
      if (body.email !== driver.email || body.password !== password) {
        return route.fulfill({ status: 401, contentType: 'text/plain; charset=utf-8', body: loginRejected })
      }
      session = true
      return json(route, { success: true, message: '', user: driver, token: 'test-token' })
    }
    if (key === 'POST /api/v1/auth/logout') {
      session = false
      return route.fulfill({ status: 204 })
    }
    if (key === 'GET /api/v1/public/footer') {
      return json(route, { links: [
        { label: 'Impressum', url: '/pages/impressum', isExternal: false, openInNewTab: false, sortOrder: 1 },
        { label: 'Datenschutz', url: '/pages/datenschutz', isExternal: false, openInNewTab: false, sortOrder: 2 },
      ] })
    }
    if (!session) return json(route, { message: 'Nicht angemeldet.' }, 401)

    if (key === 'GET /api/v1/users/me') return json(route, currentProfile())
    if (pathname === '/api/v1/users/me/mail-settings') {
      const { arten = {}, tagesuebersicht } = (request.postDataJSON() ?? {}) as { arten?: Record<string, boolean>; tagesuebersicht?: { um: string | null } }
      for (const mail of mails) mail.ausgewaehlt = arten[mail.art] ?? mail.ausgewaehlt
      dailyOverview = tagesuebersicht ?? dailyOverview
      return json(route, { arten: mails, tagesuebersicht: dailyOverview })
    }
    if (key === `PUT /api/v1/users/${driver.id}`) {
      const { fahrer, version, ...fields } = request.postDataJSON() as { fahrer: { bemerkung: string | null } | null; version?: string }
      const refusal = refuseOldVersion(route, version, profile)
      if (refusal) return refusal
      Object.assign(profile, fields)
      if (fahrer) Object.assign(profile.fahrer, fahrer)
      return json(route, currentProfile())
    }
    if (key === 'GET /api/v1/notifications/active') return json(route, notices)
    if (key === 'GET /api/v1/app-settings') return json(route, { defaultRideDurationMinutes: 60, showDashboardNotifications: true })
    if (/^GET \/api\/v1\/initiatives\/\d+\/settings$/.test(key) && role !== 'gast') return json(route, { fahrerDuerfenUebernehmen: state.driversMayTakeRides })
    if (key === 'PUT /api/v1/initiatives/1/settings' && (role === 'disponent' || role === 'admin')) {
      state.driversMayTakeRides = (request.postDataJSON() as { fahrerDuerfenUebernehmen: boolean }).fahrerDuerfenUebernehmen
      return json(route, { fahrerDuerfenUebernehmen: state.driversMayTakeRides })
    }
    // F10: only what lies in the days asked for, both included.
    const from = searchParams.get('from') ?? ''
    const to = searchParams.get('to') ?? ''
    if (key === 'GET /api/v1/rides') {
      if (!from || !to) return json(route, 'Bitte einen Zeitraum mit from und to angeben (JJJJ-MM-TT).', 400)
      return json(route, rides.filter(entry => entry.datum.slice(0, 10) <= to && (entry.datumBis ?? entry.datum).slice(0, 10) >= from))
    }
    const isAdmin = role === 'admin'
    const isPlanning = isAdmin || role === 'disponent'
    // Drivers see only themselves there, guests nobody.
    if (key === 'GET /api/v1/drivers' && role !== 'gast') {
      const withInactive = isPlanning && searchParams.get('includeInactive') === 'true'
      return json(route, state.drivers.filter(({ aktiv, benutzerId }) => (isPlanning || benutzerId === driver.id) && (aktiv || withInactive)))
    }
    if (key === `GET /api/v1/users/${driver.id}`) return json(route, currentProfile())
    if (key === 'PUT /api/v1/drivers/7' && isPlanning) {
      const { version, ...sent } = request.postDataJSON() as { telefonnummer: string; bemerkung: string; version?: string }
      const refusal = refuseOldVersion(route, version, driverPart())
      if (refusal) return refusal
      if (/[^\d\s+()/-]/.test(sent.telefonnummer)) {
        return json(route, 'Die Telefonnummer darf nur Ziffern, Leerzeichen und die Zeichen + ( ) / - enthalten.', 400)
      }
      Object.assign(profile, sent)
      Object.assign(profile.fahrer, { bemerkung: sent.bemerkung })
      Object.assign(state.drivers[0], { telefonnummer: sent.telefonnummer, bemerkung: sent.bemerkung })
      return json(route, state.drivers[0])
    }
    if (key === 'GET /api/v1/vehicles') return json(route, vehicles)
    if (key === 'GET /api/v1/passengers' && (isAdmin || role === 'disponent')) return json(route, [])
    if (key === 'GET /api/v1/vehicles/occupancy') {
      if (!from) return json(route, 'Bitte einen Zeitraum mit from und to angeben (JJJJ-MM-TT).', 400)
      return json(route, state.occupancy.filter(entry => (!to || entry.von.slice(0, 10) <= to) && entry.bis > `${from}T00:00:00`))
    }

    // F19: only planning sees the reason, guests see nothing. Blocking a vehicle names its rides first.
    if (key === 'GET /api/v1/blocked-periods' && role !== 'gast') {
      return json(route, state.blockedPeriods.map(block => ({ ...block, grund: role === 'fahrer' ? null : block.grund })))
    }
    const blockedPeriod = pathname.match(/^\/api\/v1\/(?:vehicles\/(\d+)\/)?blocked-periods(?:\/(\d+))?$/)
    if (blockedPeriod && method !== 'GET' && (role === 'disponent' || role === 'admin')) {
      const [vehicleId, id] = blockedPeriod.slice(1).map(Number)
      const target = state.blockedPeriods.find(entry => entry.id === id)
      if (id && !target) return json(route, 'Sperrzeit wurde nicht gefunden.', 404)
      if (method === 'DELETE') {
        state.blockedPeriods = state.blockedPeriods.filter(entry => entry !== target)
        return route.fulfill({ status: 204 })
      }
      const sent = request.postDataJSON() as { von: string; bis: string; grund: string }
      const planned = rides.filter(({ startzeit, geplantesEnde }) => startzeit < sent.bis && geplantesEnde > sent.von)
      const isSamePeriod = target?.von === sent.von && target.bis === sent.bis
      if (planned.length > 0 && !isSamePeriod && searchParams.get('confirmOverlaps') !== 'true') {
        return json(route, {
          title: 'Mögliche Überschneidung',
          detail: 'In diesem Zeitraum ist das Fahrzeug schon eingeplant.',
          ueberschneidungen: planned.map(({ id: rideId, titel, startzeit, geplantesEnde }) => ({
            art: 'Fahrzeug', hinweis: `Fahrt „${titel}“ am ${startzeit.slice(0, 10).split('-').reverse().join('.')} von ${startzeit.slice(11, 16)} bis ${geplantesEnde.slice(11, 16)} Uhr`, fahrtId: rideId, startzeit, ende: geplantesEnde, termin: null,
          })),
        }, 409)
      }
      if (target) return json(route, Object.assign(target, sent))
      const added = { id: 900 + state.blockedPeriods.length, fahrzeugId: vehicleId, ...sent }
      state.blockedPeriods.push(added)
      return json(route, added, 201)
    }

    if (key === 'GET /api/v1/rental-requests' && role === 'disponent') return json(route, state.rentalRequests)
    if (key === 'GET /api/v1/rental-requests/mine' && role === 'gast') return json(route, state.rentalRequests)
    if (key === 'POST /api/v1/rental-requests' && role === 'gast') {
      const sent = request.postDataJSON() as Record<string, unknown> & { von: string }
      const added = rentalRequest(500 + state.rentalRequests.length, sent.von.slice(0, 10), sent)
      state.rentalRequests.unshift(added)
      return json(route, added, 201)
    }
    const decision = pathname.match(/^\/api\/v1\/rental-requests\/(\d+)\/(accept|reject)$/)
    if (decision && method === 'POST' && role === 'disponent') {
      const target = state.rentalRequests.find(entry => entry.id === Number(decision[1]))
      if (!target) return json(route, 'Mietanfrage wurde nicht gefunden.', 404)
      if (target.status !== 'Offen') {
        return json(route, `Diese Mietanfrage wurde inzwischen schon ${target.status === 'Abgelehnt' ? 'abgelehnt' : 'angenommen'}.`, 409)
      }
      const isAccepted = decision[2] === 'accept'
      const { antwort, ...plan } = request.postDataJSON() as { antwort: string; fahrzeugId?: number; von?: string; bis?: string }
      const planned = { ...target, ...plan }
      const taken = state.occupancy.find(({ von, bis }) => von < planned.bis && bis > planned.von)
      if (isAccepted && taken && searchParams.get('confirmOverlaps') !== 'true') {
        return json(route, {
          title: 'Mögliche Überschneidung',
          detail: 'Das ausgewählte Fahrzeug ist in diesem Zeitraum bereits belegt.',
          ueberschneidungen: [{ art: 'Fahrzeug', hinweis: 'Das Fahrzeug fährt in dieser Zeit eine andere Fahrt.', fahrtId: 1, startzeit: taken.von, ende: taken.bis, termin: null }],
        }, 409)
      }
      Object.assign(target, isAccepted ? plan : {}, {
        status: isAccepted ? 'Angenommen' : 'Abgelehnt',
        antwort: antwort || null,
        bearbeitetAm: `${today()}T07:00:00Z`,
        bearbeitetVon: 'Disposition Test',
        fahrtId: isAccepted ? 700 + target.id : null,
      })
      return json(route, target)
    }

    if (role !== 'gast') {
      const inOrder = () => state.absences.sort((a, b) => a.von.localeCompare(b.von))
      const single = pathname.match(/^\/api\/v1\/absences\/(\d+)$/)
      if (key === 'GET /api/v1/absences') return json(route, inOrder().map(withVersion))
      if (single && !state.absences.some(({ id }) => id === Number(single[1]))) return json(route, 'Diese Abwesenheit gibt es nicht mehr.', 404)
      if (single && method === 'DELETE') {
        state.absences = state.absences.filter(({ id }) => id !== Number(single[1]))
        return route.fulfill({ status: 204 })
      }
      if (single && method === 'PUT' || key === 'POST /api/v1/drivers/7/absences') {
        const { version, ...sent } = request.postDataJSON() as Omit<Absence, 'id' | 'fahrerId'> & { version?: string }
        const id = single ? Number(single[1]) : 900 + state.absences.length
        const refusal = single && refuseOldVersion(route, version, state.absences.find(entry => entry.id === id)!, 'Diese Abwesenheit wurde inzwischen geändert.')
        if (refusal) return refusal
        if (state.absences.some(entry => entry.id !== id && entry.von < sent.bis && entry.bis > sent.von)) {
          return json(route, 'In dieser Zeit ist schon eine Abwesenheit eingetragen.', 409)
        }
        const saved = { id, fahrerId: 7, ...sent }
        state.absences = [...state.absences.filter(entry => entry.id !== id), saved]
        return json(route, withVersion(saved))
      }
    }

    // Only the duty times of driver 7 can be changed here.
    const dutyTimes = state.drivers[0].dienstzeiten
    if (key === 'GET /api/v1/drivers/7/duty-times' && role !== 'gast') return json(route, dutyTimes)
    if (key === 'POST /api/v1/drivers/7/duty-times' && role !== 'gast') {
      const { wochentage, von, bis } = request.postDataJSON() as DutyTimeInput
      if (dutyTimes.some(entry => wochentage.includes(entry.wochentag) && entry.von < `${bis}:00` && entry.bis > `${von}:00`)) {
        return json(route, 'Zu dieser Zeit ist schon eine Dienstzeit eingetragen.', 409)
      }
      dutyTimes.push(...wochentage.map((wochentag, index) => ({ id: 950 + dutyTimes.length + index, wochentag, von: `${von}:00`, bis: `${bis}:00` })))
      return json(route, dutyTimes.sort((a, b) => a.wochentag - b.wochentag || a.von.localeCompare(b.von)))
    }
    if (method === 'DELETE' && pathname.startsWith('/api/v1/duty-times/') && role !== 'gast') {
      const index = dutyTimes.findIndex(({ id }) => pathname.endsWith(`/${id}`))
      if (index < 0) return json(route, 'Diese Dienstzeit gibt es nicht mehr.', 404)
      dutyTimes.splice(index, 1)
      return route.fulfill({ status: 204 })
    }

    if (key === 'GET /api/v1/admin/initiatives' && isAdmin) return json(route, initiatives)
    const addressId = pathname.match(/^\/api\/v1\/target-addresses(?:\/(\d+))?$/)?.[1]
    if (pathname.startsWith('/api/v1/target-addresses') && (isAdmin || role === 'disponent')) {
      if (method === 'GET') return json(route, state.targetAddresses.map(withVersion))
      const target = state.targetAddresses.find(entry => entry.id === Number(addressId))
      if (addressId && !target) return json(route, 'Diese Zieladresse gibt es nicht mehr.', 404)
      if (method === 'DELETE') {
        state.targetAddresses = state.targetAddresses.filter(entry => entry !== target)
        return route.fulfill({ status: 204 })
      }
      const { version, ...sent } = request.postDataJSON() as { bezeichnung?: string; adresse?: string; initiativeId?: number; version?: string }
      if (!sent.bezeichnung?.trim()) return json(route, 'Bitte gib eine Bezeichnung an.', 400)
      if (!sent.adresse?.trim()) return json(route, 'Bitte gib eine Adresse an.', 400)
      const initiative = initiatives.find(({ id }) => id === (isAdmin ? sent.initiativeId : 1))
      if (!initiative) return json(route, 'Bitte wähle eine Initiative aus.', 400)
      const refusal = target && refuseOldVersion(route, version, target, 'Diese Zieladresse wurde inzwischen geändert.')
      if (refusal) return refusal
      const saved = { ...sent, initiativeId: initiative.id, initiativeName: initiative.name }
      if (target) return json(route, withVersion(Object.assign(target, saved)))
      const added = targetAddress(600 + state.targetAddresses.length, sent.bezeichnung, saved)
      state.targetAddresses.push(added)
      return json(route, withVersion(added))
    }

    if (pathname.startsWith('/api/v1/admin/broadcast-emails') && (isAdmin || role === 'disponent')) {
      const reachable = broadcastRecipients.filter(({ initiativeId }) => isAdmin || initiativeId === 1)
      if (pathname.endsWith('/recipients')) return json(route, reachable)
      const opened = state.broadcasts.find(({ id }) => pathname.endsWith(`/${id}`))
      if (opened) return json(route, opened)
      if (method === 'GET') {
        const items = state.broadcasts.map(({ recipients, ...item }) => ({
          ...item, recipientCount: recipients.length, sentCount: recipients.filter(({ status }) => status === 'Sent').length, failedCount: recipients.filter(({ status }) => status === 'Failed').length,
        }))
        return json(route, { items, page: 1, pageSize: 25, totalCount: items.length })
      }
      const { subject, everybody, roles, userIds } = request.postDataJSON() as { subject: string; everybody?: boolean; roles?: string[]; userIds?: number[] }
      const reached = reachable.filter(person => everybody || roles?.some(name => person.roles.includes(name)) || userIds?.includes(person.id))
      state.broadcasts.unshift(broadcast(800 + state.broadcasts.length, subject, reached.map(() => 'Pending')))
      return json(route, { notificationId: state.broadcasts[0].id, recipientCount: reached.length, status: 'Pending' })
    }

    // F13: a change names the state of the ride it is based on, and is refused when there is a newer one.
    const refuseMissingVersion = () => searchParams.get('version') ? null
      : json(route, { title: 'Stand der Fahrt fehlt', detail: 'Bitte lade die Seite neu und versuche es noch einmal.' }, 428)
    const changedMeanwhile = (detail: string) => json(route, { title: 'Fahrt inzwischen geändert', detail, inzwischenGeaendert: true, vonDir: false }, 409)
    const refuseOutdated = (target: Ride) => refuseMissingVersion() ?? (countOf(searchParams.get('version')!) === countOf(target.version) ? null
      : changedMeanwhile('Diese Fahrt wurde inzwischen geändert. Bitte prüfe den aktuellen Stand und versuche es dann noch einmal.'))

    // "Bearbeiten" and "Löschen" load the ride again first. Drivers do so when a tick is refused.
    const single = pathname.match(/^\/api\/v1\/rides\/(\d+)$/)
    if (single && (method === 'GET' || (role === 'disponent' && ['PUT', 'DELETE'].includes(method)))) {
      const target = rides.find(entry => entry.id === Number(single[1]))
      if (!target) return json(route, 'Fahrt wurde nicht gefunden.', 404)
      if (method === 'GET') return json(route, target)

      const refused = refuseOutdated(target)
      if (refused) return refused
      if (method === 'DELETE') {
        deleteRide(target.id)
        return json(route, 'Fahrt wurde gelöscht.')
      }

      // The passengers stay as they are, apart from the number to call and their order (F07).
      const { fahrt, teilnehmer } = request.postDataJSON() as { fahrt: Partial<Ride>; teilnehmer: Array<{ id: number | null; telefonnummer: string; reihenfolge: number | null }> }
      Object.assign(target, { ...fahrt, datum: `${fahrt.datum}T00:00:00`, fahrerEingetragen: Boolean(fahrt.fahrerId) })
      for (const item of target.teilnehmer) {
        const changed = teilnehmer.find(({ id }) => id === item.id)
        Object.assign(item, { telefonnummer: changed?.telefonnummer })
        for (const segment of item.teilstrecken) segment.reihenfolge = changed?.reihenfolge ?? segment.reihenfolge
      }
      const placeOf = (item: Passenger) => item.teilstrecken[0].reihenfolge ?? Infinity
      target.teilnehmer.sort((left, right) => placeOf(left) < placeOf(right) ? -1 : placeOf(left) > placeOf(right) ? 1 : 0)
      countChange(target, 'Disposition Test', [{ feld: 'Bemerkungen', alt: null, neu: null, fahrgast: null }])
      return json(route, target)
    }

    // F11: a ride, or all own ones of a driver, as a file for the calendar.
    const calendarFile = pathname.match(/^\/api\/v1\/rides\/(\d+|mine)\/calendar$/)
    if (calendarFile && method === 'GET' && (calendarFile[1] === 'mine' ? role === 'fahrer' : role !== 'gast')) {
      const exported = rides.filter(entry => calendarFile[1] === 'mine' ? entry.fahrerId === 7 : entry.id === Number(calendarFile[1]))
      if (exported.length === 0) return calendarFile[1] === 'mine' ? route.fulfill({ status: 204 }) : json(route, 'Fahrt wurde nicht gefunden.', 404)
      if (role === 'fahrer' && exported[0].fahrerId !== 7) return json(route, 'Du bist für diese Fahrt nicht als Fahrer eingetragen.', 403)
      const events = exported.map(({ id }) => `BEGIN:VEVENT\r\nUID:fahrt-${id}@example.invalid\r\nEND:VEVENT\r\n`)
      return route.fulfill({ contentType: 'text/calendar; charset=utf-8', body: `BEGIN:VCALENDAR\r\n${events.join('')}END:VCALENDAR\r\n` })
    }

    const changes = pathname.match(/^\/api\/v1\/rides\/(\d+)\/history$/)
    if (changes && method === 'GET' && role === 'disponent') {
      const since = countOf(searchParams.get('since') ?? '0')
      return json(route, history.filter(({ rideId, count }) => rideId === Number(changes[1]) && count > since).map(({ entry }) => entry))
    }

    const registration = pathname.match(/^\/api\/v1\/rides\/(\d+)\/self-registration$/)
    if (registration && role !== 'gast') {
      const target = rides.find(entry => entry.id === Number(registration[1]))
      if (!target) return json(route, 'Fahrt wurde nicht gefunden.', 404)
      const answer = () => json(route, { id: target.id, fahrerId: target.fahrerId, status: target.status })
      const signUp = method === 'POST'
      if (!state.driversMayTakeRides) {
        return json(route, `In deiner Initiative teilt die Disposition die Fahrten ein. Bitte wende dich an sie, wenn du diese Fahrt ${signUp ? 'übernehmen möchtest' : 'nicht fahren kannst'}.`, 403)
      }
      // Tapped twice the driver already has the ride. What somebody else has is taken, whatever the version says.
      const missing = signUp && refuseMissingVersion()
      if (missing) return missing
      if (signUp && target.fahrerId === 7) return answer()
      if (signUp && target.fahrerEingetragen) return changedMeanwhile('Diese Fahrt hat schon jemand anderes übernommen.')
      const refused = refuseOutdated(target)
      if (refused) return refused
      if (!signUp && target.fahrerId !== 7) return route.fulfill({ status: 403 })
      // F18: another own ride or an absence at that time is a question, not a refusal.
      const overlaps = [
        ...rides.filter(({ id, fahrerId }) => id !== target.id && fahrerId === 7)
          .map(({ id, startzeit, geplantesEnde }) => ({ art: 'Fahrer', what: 'schon für eine andere Fahrt eingeplant', fahrtId: id as number | null, startzeit, ende: geplantesEnde })),
        ...state.absences.filter(({ fahrerId }) => fahrerId === 7)
          .map(({ von, bis, art }) => ({ art: 'Abwesenheit', what: `abwesend (${art})`, fahrtId: null, startzeit: von, ende: bis })),
      ].filter(({ startzeit, ende }) => startzeit < target.geplantesEnde && ende > target.startzeit)
      if (signUp && overlaps.length > 0 && searchParams.get('confirmOverlaps') !== 'true') {
        return json(route, {
          title: 'Mögliche Überschneidung',
          detail: `Du bist in diesem Zeitraum ${overlaps[0].art === 'Fahrer' ? 'bereits eingeplant' : 'abwesend'}.`,
          ueberschneidungen: overlaps.map(({ what, ...overlap }) => ({
            ...overlap, hinweis: `Du bist am ${overlap.startzeit.slice(0, 10).split('-').reverse().join('.')} von ${overlap.startzeit.slice(11, 16)} bis ${overlap.ende.slice(11, 16)} Uhr ${what}.`, termin: null,
          })),
        }, 409)
      }
      countChange(target, driver.username, [{ feld: 'Fahrer', alt: signUp ? null : 'Erika Beispiel', neu: signUp ? 'Erika Beispiel' : null, fahrgast: null }])
      Object.assign(target, signUp
        ? { fahrerId: 7, fahrerEingetragen: true, status: 'Zugewiesen', nurUebersicht: false }
        : { fahrerId: null, fahrerEingetragen: false, status: target.fahrttyp === 'Themenfahrt' ? 'Themenfahrt' : 'Offen', nurUebersicht: true })
      return answer()
    }

    const completion = pathname.match(/^\/api\/v1\/participants\/(\d+)\/completion$/)
    if (completion && method === 'PATCH') {
      const { istAbgehakt } = request.postDataJSON() as { istAbgehakt: boolean }
      const owner = rides.find(entry => entry.teilnehmer.some(item => item.id === Number(completion[1])))
      const item = owner?.teilnehmer.find(entry => entry.id === Number(completion[1]))
      if (!owner || !item) return json(route, { message: 'Nicht gefunden.' }, 404)
      const refused = refuseOutdated(owner)
      if (refused) return refused
      item.istAbgehakt = istAbgehakt
      // A form that is open somewhere stays valid.
      owner.version = `${countOf(owner.version)}.${Number(owner.version.split('.')[1]) + 1}`
      return json(route, owner)
    }

    // At the end of the settings page.
    if (key === 'GET /api/v1/admin/version') return json(route, { version: null })

    state.unhandled.push(key)
    return json(route, { message: `Nicht nachgebildet: ${key}` }, 404)
  })

  return state
}
