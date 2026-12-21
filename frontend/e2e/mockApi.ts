import type { Page, Route } from '@playwright/test'

// Synthetic data for the mobile views; no real person or initiative.

export const driver = {
  id: 3,
  username: 'fahrer.test',
  email: 'fahrer@example.test',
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
  bemerkung: null,
}]

// role 'disponent' plans the rides: the day plan shows editing and deleting.
type MockOptions = { signedIn?: boolean; notices?: unknown[]; role?: 'fahrer' | 'disponent' }

export type MockApi = { unhandled: string[] }

// Answers all requests to /api/ like the backend would for a driver; anything not covered is
// answered with 404 and listed in unhandled, so that a test can fail on it.
export async function mockApi(page: Page, { signedIn = false, notices = [], role = 'fahrer' }: MockOptions = {}): Promise<MockApi> {
  let session = signedIn
  const rides = buildRides()
  const profile = { ...driver, fahrer: { ...driver.fahrer }, activeRole: role, roles: [role] }
  const state: MockApi = { unhandled: [] }

  const json = (route: Route, body: unknown, status = 200) =>
    route.fulfill({ status, contentType: 'application/json', body: JSON.stringify(body) })

  await page.route(url => url.pathname.startsWith('/api/'), async route => {
    const request = route.request()
    const { pathname } = new URL(request.url())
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

    if (key === 'GET /api/v1/users/me') return json(route, profile)
    if (key === `PUT /api/v1/users/${driver.id}`) {
      const { fahrer, ...fields } = request.postDataJSON() as { fahrer: { bemerkung: string | null } | null }
      Object.assign(profile, fields)
      if (fahrer) Object.assign(profile.fahrer, fahrer)
      return json(route, profile)
    }
    if (key === 'GET /api/v1/notifications/active') return json(route, notices)
    if (key === 'GET /api/v1/app-settings') return json(route, { defaultRideDurationMinutes: 60, showDashboardNotifications: true })
    if (key === 'GET /api/v1/rides') return json(route, rides)
    if (key === 'GET /api/v1/drivers') return json(route, drivers)
    if (key === 'GET /api/v1/vehicles') return json(route, vehicles)
    if (key === 'GET /api/v1/passengers' && role === 'disponent') return json(route, [])

    // "Bearbeiten" loads the ride again before the form opens.
    const single = pathname.match(/^\/api\/v1\/rides\/(\d+)$/)
    if (single && method === 'GET' && role === 'disponent') {
      const target = rides.find(entry => entry.id === Number(single[1]))
      return target ? json(route, target) : json(route, { message: 'Nicht gefunden.' }, 404)
    }

    const registration = pathname.match(/^\/api\/v1\/rides\/(\d+)\/self-registration$/)
    if (registration) {
      const target = rides.find(entry => entry.id === Number(registration[1]))
      if (!target) return json(route, { message: 'Nicht gefunden.' }, 404)
      const signUp = method === 'POST'
      Object.assign(target, signUp
        ? { fahrerId: 7, fahrerEingetragen: true, status: 'Zugewiesen', nurUebersicht: false }
        : { fahrerId: null, fahrerEingetragen: false, status: 'Offen', nurUebersicht: true })
      return json(route, target)
    }

    const completion = pathname.match(/^\/api\/v1\/participants\/(\d+)\/completion$/)
    if (completion && method === 'PATCH') {
      const { istAbgehakt } = request.postDataJSON() as { istAbgehakt: boolean }
      const owner = rides.find(entry => entry.teilnehmer.some(item => item.id === Number(completion[1])))
      const item = owner?.teilnehmer.find(entry => entry.id === Number(completion[1]))
      if (!owner || !item) return json(route, { message: 'Nicht gefunden.' }, 404)
      item.istAbgehakt = istAbgehakt
      return json(route, owner)
    }

    state.unhandled.push(key)
    return json(route, { message: `Nicht nachgebildet: ${key}` }, 404)
  })

  return state
}
