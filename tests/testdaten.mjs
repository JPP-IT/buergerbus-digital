#!/usr/bin/env node
// Legt auf einer Testumgebung drei erfundene Initiativen an, siehe docs/betrieb.md, Abschnitt „Testdaten“.
// Braucht nur Node ab Version 22 und die Anmeldung eines Admins. Passwörter vergibt das Skript nicht: Jedes Konto
// bekommt wie im Betrieb eine Einladung.
import { createInterface } from 'node:readline/promises'
import { Writable } from 'node:stream'
import { parseArgs } from 'node:util'

const usage = 'Aufruf mit node tests/testdaten.mjs https://<Testumgebung> [--zusatz=<Kürzel>] [--ja]'

function stop(message) {
  console.error(message)
  process.exit(1)
}

function readArguments() {
  try {
    return parseArgs({ allowPositionals: true, options: { zusatz: { type: 'string', default: '' }, ja: { type: 'boolean', default: false } } })
  } catch {
    return stop(usage)
  }
}

const { values, positionals } = readArguments()
if (positionals.length !== 1 || !URL.canParse(positionals[0])) stop(usage)
const server = new URL(positionals[0])
const isLocal = ['localhost', '127.0.0.1', '[::1]'].includes(server.hostname)
if (server.protocol !== 'https:' && !(server.protocol === 'http:' && isLocal)) {
  stop('Die Adresse muss mit https:// beginnen, sonst ginge das Passwort unverschlüsselt über die Leitung.')
}
// Steht in Namen und E-Mail-Adressen, damit es mehrere Sätze nebeneinander geben kann.
if (!/^[a-z0-9]{0,8}$/.test(values.zusatz)) stop('--zusatz darf nur aus höchstens 8 Kleinbuchstaben und Ziffern bestehen.')
const inName = values.zusatz && ` ${values.zusatz}`
const inEmail = values.zusatz && `.${values.zusatz}`

let hidden = false
const screen = new Writable({
  write(chunk, _encoding, done) {
    if (!hidden) process.stdout.write(chunk)
    done()
  },
})
const terminal = createInterface({ input: process.stdin, output: screen, terminal: process.stdin.isTTY })
let inputEnded = false
terminal.on('close', () => { inputEnded = true })

// Ohne Eingabe, zum Beispiel in einem Skript, gilt eine Frage als nicht beantwortet.
function ask(question) {
  if (inputEnded) return Promise.resolve('')
  return Promise.race([
    terminal.question(question),
    new Promise(resolve => { terminal.once('close', () => resolve('')) }),
  ])
}

async function askHidden(question) {
  process.stdout.write(question)
  hidden = true
  const answer = await ask('')
  hidden = false
  process.stdout.write('\n')
  return answer
}

let token = ''
async function call(method, path, body) {
  let response
  try {
    response = await fetch(new URL(path, server), {
      method,
      headers: { 'Content-Type': 'application/json', ...(token && { Authorization: `Bearer ${token}` }) },
      body: body === undefined ? undefined : JSON.stringify(body),
    })
  } catch {
    return stop(`${server.origin} antwortet nicht.`)
  }
  if (!response.ok) stop(`Abgebrochen bei ${method} ${path}: HTTP ${response.status} ${(await response.text()).slice(0, 300)}`)
  return response.json()
}

// Tage ab heute und Uhrzeit, beides wie auf der Uhr in Deutschland.
const today = new Intl.DateTimeFormat('sv-SE', { timeZone: 'Europe/Berlin' }).format(new Date())
function at(days, time) {
  const day = new Date(`${today}T00:00:00Z`)
  day.setUTCDate(day.getUTCDate() + days)
  return `${day.toISOString().slice(0, 10)}T${time}:00`
}

const people = [
  { vorname: 'Anna', hinweise: 'Klingel defekt, bitte anrufen.' },
  { vorname: 'Bernd', hinweise: null },
  { vorname: 'Clara', hinweise: 'Wohnt im Hinterhaus.' },
  { vorname: 'Dieter', hinweise: null },
  { vorname: 'Elif', hinweise: null },
  { vorname: 'Frank', hinweise: 'Hört schlecht.' },
]

async function createInitiative(letter, roles) {
  const initiative = await call('POST', '/api/v1/admin/initiatives', { name: `Testinitiative ${letter}${inName}` })
  const initiativeId = initiative.id
  const accounts = []
  for (const [role, label] of [['Disponent', 'Disposition'], ['Fahrer', 'Fahrer 1'], ['Fahrer', 'Fahrer 2'], ['Gast', 'Gast']]) {
    const email = `${label.toLowerCase().replaceAll(' ', '')}.${letter.toLowerCase()}${inEmail}@example.invalid`
    await call('POST', '/api/v1/users', {
      name: `Test ${label} ${letter}${inName}`, email, roleId: roles.get(role), initiativeId,
    })
    accounts.push(email)
  }
  const drivers = (await call('GET', `/api/v1/drivers?initiativeId=${initiativeId}`)).sort((a, b) => a.name.localeCompare(b.name))

  const vehicle = (number, bezeichnung, kapazitaet) => call('POST', '/api/v1/vehicles', {
    kennzeichen: `XX-T${letter} ${number}${inName}`, bezeichnung, kapazitaet, kilometerstand: 1000 * number,
    betriebsaufnahme: '2026-01-01', initiativeId, status: 'Einsatzbereit',
  })
  const bus = await vehicle(1, 'Testbus', 8)
  const car = await vehicle(2, 'Testwagen', 4)

  for (const [bezeichnung, adresse, hinweise] of [
    ['Testpraxis', 'Praxisweg 1, 00000 Testort', 'Eingang über den Hof.'],
    ['Testmarkt', 'Marktplatz 2, 00000 Testort', null],
  ]) await call('POST', '/api/v1/target-addresses', { bezeichnung, adresse, hinweise, initiativeId })

  const passengers = []
  for (const [index, person] of people.entries()) {
    passengers.push(await call('POST', '/api/v1/passengers', {
      vorname: person.vorname, nachname: `Testgast ${letter}`, adresse: `Testweg ${index + 1}, 00000 Testort`,
      telefonnummer: `0170 000000${index + 1}`, hinweise: person.hinweise, aktiv: true, initiativeId,
    }))
  }

  const ride = (titel, days, start, end, driver, fahrzeugId, travellers, status = 'Offen') => call('POST', '/api/v1/rides', {
    fahrt: {
      titel, datum: at(days, '00:00'), zielort: 'Testort', fahrttyp: 'standard', startzeit: at(days, start),
      endzeit: at(days, end), bemerkung: null, status, fahrerId: driver?.fahrerId ?? null, fahrzeugId, initiativeId,
    },
    teilnehmer: travellers.map(({ person, pickup, appointment, back, ...more }) => ({
      fahrgastId: passengers[person].id, vorname: passengers[person].vorname, nachname: passengers[person].nachname,
      telefonnummer: passengers[person].telefonnummer, hinweise: passengers[person].hinweise, alsStammgastSpeichern: false,
      abholadresse: passengers[person].adresse, zieladresse: 'Praxisweg 1, 00000 Testort',
      startzeit: at(days, pickup), terminzeit: appointment ? at(days, appointment) : null,
      rueckfahrt: back ? {
        abholadresse: 'Praxisweg 1, 00000 Testort', zieladresse: passengers[person].adresse, startzeit: at(days, back), endzeit: null,
      } : null,
      ...more,
    })),
  })

  await ride('Fahrt zur Testpraxis', 1, '09:00', '11:30', drivers[0], bus.id, [
    { person: 0, pickup: '09:00', appointment: '09:45', back: '11:00' },
    { person: 1, pickup: '09:10', hilfsmittel: 'Rollator' },
    { person: 2, pickup: '09:20', hatBegleitperson: true },
  ])
  await ride('Einkaufsfahrt', 1, '13:00', '14:30', null, car.id, [{ person: 3, pickup: '13:00' }, { person: 4, pickup: '13:10' }])
  await ride('Fahrt zur Testpraxis', 3, '08:30', '10:00', null, bus.id, [{ person: 5, pickup: '08:30', appointment: '09:15' }])
  await ride('Einkaufsfahrt', 7, '10:00', '12:00', drivers[1], bus.id, [{ person: 1, pickup: '10:00' }, { person: 2, pickup: '10:15' }])
  await ride('Noch nicht veröffentlicht', 8, '15:00', '16:00', null, bus.id, [{ person: 0, pickup: '15:00' }], 'Gespeichert')
  await ride('Fahrt mit Rückweg', 10, '09:00', '13:00', null, bus.id, [{ person: 4, pickup: '09:00', back: '12:15' }])

  console.log(`${initiative.name}: 4 Konten, 2 Fahrzeuge, ${passengers.length} Stammgäste, 6 Fahrten`)
  return accounts
}

const email = process.env.TESTDATEN_ADMIN_EMAIL ?? await ask('E-Mail-Adresse des Admins: ')
const password = process.env.TESTDATEN_ADMIN_PASSWORT ?? await askHidden('Passwort (wird nicht angezeigt): ')
token = (await call('POST', '/api/v1/auth/login', { email, password })).token

const letters = ['A', 'B', 'C']
const existing = await call('GET', '/api/v1/admin/initiatives')
const taken = existing.filter(initiative => letters.some(letter => initiative.name === `Testinitiative ${letter}${inName}`))
if (taken.length) stop(`${taken[0].name} gibt es schon. Nimm für einen weiteren Satz ein eigenes Kürzel, zum Beispiel --zusatz=neu.`)

console.log(`Auf ${server.origin} gibt es ${existing.length} Initiativen. Dazu kommen drei erfundene mit je 4 Konten.`)
if (!values.ja && (await ask('Ist das eine Testumgebung, und soll ich sie anlegen? (ja/nein) ')).trim().toLowerCase() !== 'ja') {
  stop('Nichts angelegt.')
}

const roles = new Map((await call('GET', '/api/v1/roles')).map(role => [role.name, role.id]))
const invited = []
for (const letter of letters) invited.push(...await createInitiative(letter, roles))
terminal.close()
console.log(`\nDie Einladungen liegen im Testpostfach. Über den Link darin bekommt jedes Konto sein Passwort:\n${invited.join('\n')}`)
