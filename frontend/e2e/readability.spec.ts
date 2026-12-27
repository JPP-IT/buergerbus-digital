import { expect, test, type Page } from '@playwright/test'

import { buildRides, dayFromToday, driver, furtherDrivers, mockApi, password, rentalRequest, targetAddress, today, type MockApi } from './mockApi'
import { expectReadable, scrollAreas } from './readability'

// F20: contrast and text size of the core views, in the light and the dark theme, on a phone and on a
// desktop screen (see the projects in playwright.config.ts).

let api: MockApi

test.afterEach(() => {
  expect(api.unhandled, 'every request of the page is answered by the mock').toEqual([])
})

function dayLabel(isoDate: string) {
  const [year, month, day] = isoDate.split('-').map(Number)
  return new Intl.DateTimeFormat('de-DE', { day: 'numeric', month: 'long', year: 'numeric' })
    .format(new Date(year, month - 1, day))
}

async function openToday(page: Page) {
  await page.getByRole('button', { name: new RegExp(dayLabel(today())) }).first().click()
  return page.getByRole('dialog')
}

async function findOwnRide(page: Page) {
  const day = await openToday(page)
  return day.getByRole('article').filter({ has: page.getByRole('heading', { name: 'Arztfahrt und Einkauf mit Rückfahrt' }) })
}

const changeOfSomebodyElse = [
  { feld: 'Abfahrt', alt: '08:45', neu: '08:30', fahrgast: null },
  { feld: 'Telefon', alt: null, neu: null, fahrgast: 'Anna Testperson' },
]

// Somebody else saves the ride while its form is open.
async function saveAfterSomebodyElse(page: Page) {
  api = await mockApi(page, { signedIn: true, role: 'disponent' })
  await page.goto('/dashboard')

  const ride = await findOwnRide(page)
  await ride.getByRole('button', { name: 'Bearbeiten' }).click()
  const form = page.getByRole('dialog', { name: 'Fahrt bearbeiten' })
  await form.getByRole('textbox', { name: 'Bemerkungen' }).fill('Bitte zweimal klingeln.')
  api.changeRide(1, { bemerkung: 'Bitte anrufen.' }, changeOfSomebodyElse)
  await form.getByRole('button', { name: 'Änderungen übernehmen' }).click()
  await expect(form.getByRole('alert')).toContainText('Anna Testperson: Telefon geändert')
  return form
}

for (const theme of ['light', 'dark'] as const) {
  test.describe(`F20 ${theme} theme`, () => {
    test.beforeEach(async ({ page }) => {
      // As the profile page stores the choice.
      await page.addInitScript(value => localStorage.setItem('buergerbus-theme-preference', value), theme)
    })

    test('login and password pages', { tag: '@F20' }, async ({ page }) => {
      api = await mockApi(page)
      await page.goto('/')
      await expect(page.getByRole('heading', { name: 'Login' })).toBeVisible()
      await expectReadable(page)

      // The message after a wrong password is text like any other.
      await page.getByLabel('E-Mail-Adresse').fill(driver.email)
      await page.getByLabel('Passwort', { exact: true }).fill(`${password}-falsch`)
      await page.getByRole('button', { name: 'Login', exact: true }).click()
      await expect(page.getByRole('alert')).toBeVisible()
      await expectReadable(page)

      await page.goto('/passwort-vergessen')
      await expect(page.getByRole('link', { name: 'Zurück zum Login' })).toBeVisible()
      await expectReadable(page)
    })

    test('month, week and day of the calendar', { tag: '@F20' }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true, role: 'disponent' })
      await page.goto('/dashboard')
      await expect(page.getByRole('button', { name: new RegExp(dayLabel(today())) }).first()).toBeVisible()
      await expectReadable(page)

      await page.getByRole('button', { name: 'Woche', exact: true }).click()
      await expect(page.getByRole('button', { name: /Arztfahrt und Einkauf/ })).toBeVisible()
      await expectReadable(page)

      await page.getByRole('button', { name: 'Tag', exact: true }).click()
      await expect(page.getByRole('region', { name: 'Zeitleiste' }).getByRole('button', { name: /Fahrt zur Tagespflege/ })).toBeVisible()
      await expectReadable(page)
    })

    // The shared rides only come as "Offen" and "Zugewiesen". Two hours each, so that the line with the
    // passengers is there as well.
    test('every status of a ride', { tag: '@F20' }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true, role: 'disponent' })
      const base = buildRides()[1]
      const day = base.datum.slice(0, 10)
      const own = { fahrerId: 7, fahrerEingetragen: true }
      const at = (hour: number) => `${day}T${String(hour).padStart(2, '0')}:00:00`
      const rides = [
        { titel: 'Abgeschlossen', status: 'Abgeschlossen', ...own },
        { titel: 'Themenfahrt', fahrttyp: 'Themenfahrt', ...own },
        { titel: 'Vermietung', fahrttyp: 'Vermietung', status: 'Vermietung', endzeit: at(16) },
        { titel: 'Gespeichert', status: 'Gespeichert' },
      ].map((fields, index) => ({
        ...base, id: 900 + index, startzeit: at(8 + 2 * index), geplantesEnde: at(10 + 2 * index), ...fields,
      }))
      await page.route(url => url.pathname === '/api/v1/rides', route => route.fulfill({ json: rides }))
      await page.goto('/dashboard')
      await page.getByRole('button', { name: 'Tag', exact: true }).click()
      for (const { titel } of rides) await expect(page.getByRole('region', { name: 'Zeitleiste' }).getByRole('button', { name: new RegExp(titel) })).toBeVisible()
      await expectReadable(page)
    })

    test('day plan and form of a ride', { tag: '@F20' }, async ({ page }) => {
      // Both dialogs are long and are checked step by step.
      test.slow()
      api = await mockApi(page, { signedIn: true, role: 'disponent' })
      await page.goto('/dashboard')

      const day = await openToday(page)
      await expect(day.getByRole('heading', { name: 'Fahrt zur Tagespflege' })).toBeVisible()
      await expectReadable(page)

      await day.getByRole('button', { name: 'Neue Fahrt erstellen' }).click()
      await expect(page.getByRole('dialog', { name: 'Neue Fahrt erstellen' })).toBeVisible()
      await expectReadable(page)
    })

    test('history of a ride', { tag: '@F13' }, async ({ page }) => {
      test.slow()
      api = await mockApi(page, { signedIn: true, role: 'disponent' })
      api.changeRide(1, {}, changeOfSomebodyElse)
      await page.goto('/dashboard')

      const ride = await findOwnRide(page)
      await ride.getByRole('button', { name: 'Verlauf anzeigen' }).click()
      await expect(ride.getByText('Abfahrt: 08:30 (vorher 08:45)')).toBeVisible()
      await expectReadable(page)
    })

    test('notice about changes of somebody else', { tag: '@F13' }, async ({ page }) => {
      test.slow()
      await saveAfterSomebodyElse(page)
      // On a phone the notice leaves only a narrow strip of the form. The other tests check the form itself.
      await expectReadable(page, scrollAreas(page).filter({ hasNot: page.getByRole('textbox') }))
    })

    test('form with the changes of somebody else', { tag: '@F13' }, async ({ page }) => {
      test.slow()
      const form = await saveAfterSomebodyElse(page)
      await form.getByRole('button', { name: 'Aktuellen Stand laden' }).click()
      await expect(form.getByRole('alert')).toContainText('Bemerkungen: Bitte anrufen.')
      await expectReadable(page)
    })

    test('own ride of a driver', { tag: '@F20' }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true })
      await page.goto('/dashboard')

      const day = await openToday(page)
      await day.getByRole('button', { name: 'Fahrgäste anzeigen: Arztfahrt und Einkauf mit Rückfahrt' }).click()
      await expect(day.getByRole('list', { name: 'Fahrgäste: Arztfahrt und Einkauf mit Rückfahrt' })).toContainText('Anna Testperson')
      // F02: the box with the notes of the passenger, also in the dark theme.
      await expect(day.getByRole('list', { name: 'Fahrgäste: Arztfahrt und Einkauf mit Rückfahrt' })).toContainText('Klingel defekt')
      await expectReadable(page)
    })

    // Asked before taking a second ride at the same time.
    test('overlap question for a driver', { tag: '@F18' }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true })
      api.changeRide(3, { startzeit: `${today()}T09:00:00`, geplantesEnde: `${today()}T10:00:00` }, [])
      await page.goto('/dashboard')

      const day = await openToday(page)
      await day.getByRole('article').filter({ hasText: 'Fahrt zur Tagespflege' }).getByRole('button', { name: 'Anmelden' }).click()
      await expect(day.getByRole('alert')).toContainText('schon für eine andere Fahrt eingeplant')
      await expectReadable(page)
    })

    test('rides that only the disposition assigns', { tag: '@F18' }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true })
      api.driversMayTakeRides = false
      await page.goto('/dashboard')

      await expect((await openToday(page)).getByText('Die Fahrten teilt in deiner Initiative die Disposition ein.')).toBeVisible()
      await expectReadable(page)
    })

    test('setting whether drivers take rides themselves', { tag: '@F18' }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true, role: 'disponent' })
      await page.goto('/fahrerinfos')
      const setting = page.getByRole('checkbox', { name: 'Fahrer dürfen offene Fahrten selbst übernehmen und wieder abgeben' })
      // While it is loading the box is empty, and there would be nothing to uncheck.
      await expect(setting).toBeChecked()
      await setting.uncheck()
      await expect(page.getByText('Gespeichert. Fahrten teilt jetzt nur noch die Disposition ein.')).toBeVisible()
      await expectReadable(page)
    })

    test('rental requests of a guest', { tag: '@F16' }, async ({ page }) => {
      const taken = dayFromToday(3)
      api = await mockApi(page, { signedIn: true, role: 'gast' })
      api.occupancy = [{ fahrzeugId: 1, von: `${taken}T07:00:00`, bis: `${taken}T08:00:00` }]
      api.rentalRequests = [
        rentalRequest(2, dayFromToday(9)),
        rentalRequest(1, dayFromToday(5), { status: 'Angenommen', antwort: 'Schlüssel gibt es im Gemeindehaus.', bearbeitetAm: `${today()}T07:00:00Z` }),
        rentalRequest(3, dayFromToday(4), { status: 'Entfallen', bearbeitetAm: `${today()}T06:00:00Z` }),
      ]
      await page.goto('/mietanfragen')
      await expect(page.getByRole('heading', { name: 'Entschieden (2)' })).toBeVisible()
      await expectReadable(page)

      await page.getByRole('button', { name: 'Mietanfrage stellen' }).click()
      const form = page.getByRole('dialog', { name: 'Mietanfrage stellen' })
      await expect(form.getByLabel('Fahrzeug')).toHaveValue('1')
      await form.getByLabel('Datum von').fill(taken)
      await expect(form.getByRole('status')).toBeVisible()
      // The button fades in once the vehicles are there. What counts is how it looks afterwards.
      await expect(form.getByRole('button', { name: 'Anfrage senden' })).toHaveCSS('opacity', '1')
      await expectReadable(page)
      await form.getByLabel('Uhrzeit von: Stunde').selectOption('07')
      await form.getByLabel('Uhrzeit bis: Stunde').selectOption('17')
      await expect(form.getByRole('alert')).toBeVisible()
      await expectReadable(page)
    })

    test('rental requests of the disposition', { tag: '@F16' }, async ({ page }) => {
      const day = dayFromToday(5)
      api = await mockApi(page, { signedIn: true, role: 'disponent' })
      api.occupancy = [{ fahrzeugId: 1, von: `${day}T10:00:00`, bis: `${day}T11:00:00` }]
      api.rentalRequests = [
        rentalRequest(2, day, { personenzahl: 9, bemerkung: 'Wir holen das Fahrzeug selbst ab.' }),
        rentalRequest(1, dayFromToday(6), { status: 'Abgelehnt', antwort: 'An diesem Tag ist die Werkstatt dran.', bearbeitetAm: `${today()}T07:00:00Z`, bearbeitetVon: 'Disposition Test' }),
        rentalRequest(3, dayFromToday(4), { status: 'Entfallen', bearbeitetAm: `${today()}T06:00:00Z`, bearbeitetVon: 'Disposition Test' }),
      ]
      await page.goto('/mietanfragen')
      await expect(page.getByRole('heading', { name: 'Entschieden (2)' })).toBeVisible()
      await expect(page.getByText('Der Gast bekommt dazu eine E-Mail, wenn sein Konto noch aktiv ist')).toBeVisible()
      await expectReadable(page)

      await page.getByRole('button', { name: 'Annehmen' }).click()
      const dialog = page.getByRole('dialog', { name: 'Mietanfrage annehmen' })
      await expect(dialog.getByRole('status')).toBeVisible()
      await dialog.getByRole('button', { name: 'Anfrage annehmen' }).click()
      await expect(dialog.getByRole('button', { name: 'Trotzdem annehmen' })).toHaveCSS('opacity', '1')
      await expectReadable(page)
    })

    test('absences in the own profile', { tag: '@F04' }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true })
      api.absences = [{ id: 1, fahrerId: 7, von: `${today()}T00:00:00`, bis: `${dayFromToday(3)}T00:00:00`, art: 'Krank' }]
      await page.goto('/profil')
      const section = page.getByRole('region', { name: 'Abwesenheiten' })
      await expect(section.getByRole('listitem')).toContainText('Zurzeit')
      await expectReadable(page)

      await section.getByRole('button', { name: 'Abwesenheit eintragen' }).click()
      await section.getByRole('button', { name: 'Abwesenheit speichern' }).click()
      await expect(section.getByRole('alert')).toBeVisible()
      await expectReadable(page)
    })

    test('profile of a driver for the disposition', { tag: '@F04' }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true, role: 'disponent' })
      await page.goto('/fahrerinfos')
      await page.getByRole('checkbox', { name: 'Erika Beispiel auswählen' }).check()
      await expectReadable(page)
      await page.getByRole('button', { name: 'Bearbeiten', exact: true }).click()
      const dialog = page.getByRole('dialog', { name: 'Profil von Erika Beispiel bearbeiten' })
      await dialog.getByLabel('Telefonnummer').fill('abends')
      await dialog.getByRole('button', { name: 'Speichern', exact: true }).click()
      await expect(dialog.getByRole('alert')).toBeVisible()
      await expectReadable(page)

      await dialog.getByLabel('Telefonnummer').fill('0987 654321')
      await dialog.getByRole('button', { name: 'Speichern', exact: true }).click()
      await expect(page.getByRole('status').filter({ hasText: 'wurden gespeichert' })).toBeVisible()
      await expectReadable(page)
    })

    test('filtered list of the drivers with an inactive one', { tag: '@F04' }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true, role: 'disponent' })
      api.drivers.push(...furtherDrivers)
      await page.goto('/fahrerinfos')
      await expect(page.getByText('Inaktive Fahrer lassen sich hier nur ansehen.')).toBeVisible()
      await expectReadable(page)

      await page.getByRole('combobox', { name: 'Verfügbarkeit' }).selectOption('Abwesend')
      await page.getByRole('combobox', { name: 'Dienstzeit', exact: true }).selectOption('Montag')
      await expect(page.getByText('Keine passenden Fahrer gefunden.')).toBeVisible()
      await expectReadable(page)
    })

    for (const role of ['fahrer', 'disponent'] as const) {
      test(`duty times of a driver, role ${role}`, { tag: '@F04' }, async ({ page }) => {
        api = await mockApi(page, { signedIn: true, role })
        api.drivers[0].dienstzeiten = [{ id: 1, wochentag: 2, von: '08:00:00', bis: '12:00:00' }]
        await page.goto(role === 'fahrer' ? '/profil' : '/fahrerinfos')
        if (role === 'disponent') {
          await page.getByRole('checkbox', { name: 'Erika Beispiel auswählen' }).check()
          await page.getByRole('button', { name: 'Dienstzeiten', exact: true }).click()
        }
        const section = role === 'fahrer' ? page.getByRole('region', { name: 'Dienstzeiten' }) : page.getByRole('dialog', { name: 'Dienstzeiten von Erika Beispiel' })
        await expect(section.getByRole('listitem')).toContainText('Dienstag')
        await expectReadable(page)

        await section.getByRole('button', { name: 'Dienstzeit eintragen' }).click()
        await section.getByRole('button', { name: 'Mittwoch' }).click()
        await section.getByRole('button', { name: 'Dienstzeit speichern' }).click()
        await expect(section.getByRole('alert')).toBeVisible()
        await expectReadable(page)
      })
    }

    test('absences of a driver for the disposition', { tag: '@F04' }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true, role: 'disponent' })
      api.absences = [
        { id: 1, fahrerId: 7, von: `${today()}T00:00:00`, bis: `${dayFromToday(3)}T00:00:00`, art: 'Krank' },
        { id: 2, fahrerId: 7, von: `${dayFromToday(9)}T09:00:00`, bis: `${dayFromToday(9)}T12:00:00`, art: 'Fortbildung' },
      ]
      await page.goto('/fahrerinfos')
      await expect(page.getByText('und 1 weitere').filter({ visible: true })).toBeVisible()
      await expectReadable(page)

      await page.getByRole('checkbox', { name: 'Erika Beispiel auswählen' }).check()
      await page.getByRole('button', { name: 'Abwesenheiten', exact: true }).click()
      const dialog = page.getByRole('dialog', { name: 'Abwesenheiten von Erika Beispiel' })
      await dialog.getByRole('button', { name: /^Löschen: Fortbildung/ }).click()
      await page.getByRole('dialog', { name: 'Abwesenheit löschen?' }).getByRole('button', { name: 'Löschen' }).click()
      await expect(dialog.getByRole('status')).toHaveText('Die Abwesenheit wurde gelöscht.')
      await expectReadable(page)
    })

    test('absent driver in month, week and day of the calendar', { tag: '@F04' }, async ({ page }) => {
      test.slow()
      api = await mockApi(page, { signedIn: true, role: 'disponent' })
      // From yesterday until the next month, so that the sign is on the chosen day, on others and on a grey one.
      api.absences = [{ id: 1, fahrerId: 7, von: `${dayFromToday(-1)}T00:00:00`, bis: `${dayFromToday(45)}T00:00:00`, art: 'Fortbildung' }]
      await page.goto('/dashboard')
      await expect(page.getByTitle('Abwesend: Erika Beispiel').first()).toBeVisible()
      await expectReadable(page)

      await page.getByRole('button', { name: 'Woche', exact: true }).click()
      await expect(page.getByRole('button', { name: /, abwesend: Erika Beispiel$/ }).first()).toBeVisible()
      await expectReadable(page)

      await page.getByRole('button', { name: 'Tag', exact: true }).click()
      await expect(page.getByRole('listitem').filter({ hasText: 'Erika Beispiel: Fortbildung' })).toBeVisible()
      await expectReadable(page)
    })

    test('absent driver in the day and in the form of a ride', { tag: '@F04' }, async ({ page }) => {
      test.slow()
      api = await mockApi(page, { signedIn: true, role: 'disponent' })
      api.absences = [{ id: 1, fahrerId: 7, von: `${today()}T00:00:00`, bis: `${dayFromToday(3)}T00:00:00`, art: 'Krank' }]
      await page.goto('/dashboard')
      const ride = await findOwnRide(page)
      await expect(ride).toContainText('Fahrer abwesend:')
      await expectReadable(page)

      await ride.getByRole('button', { name: 'Bearbeiten' }).click()
      const form = page.getByRole('dialog', { name: 'Fahrt bearbeiten' })
      await expect(form.getByRole('status').filter({ hasText: 'Fahrer abwesend:' })).toBeVisible()
      await expectReadable(page)

      await form.getByLabel('Fahrer (max. 1)').fill('Erika')
      const choice = form.getByRole('option', { name: /^Erika Beispiel/ })
      await expect(choice).toContainText('Abwesend: Krank')
      // The rest of the form is as before.
      await expectReadable(page, choice)
    })

    test('blocked vehicles', { tag: '@F19' }, async ({ page }) => {
      test.slow()
      api = await mockApi(page, { signedIn: true, role: 'disponent' })
      api.blockedPeriods = [{ id: 900, fahrzeugId: 1, von: `${today()}T13:00:00`, bis: `${dayFromToday(3)}T00:00:00`, grund: 'Werkstatt' }]
      await page.route(url => /^\/api\/v1\/vehicles\/1\/(maintenance|damages)$/.test(url.pathname), route => route.fulfill({ json: [] }))
      await page.route(url => url.pathname === '/api/v1/initiatives/options', route => route.fulfill({ json: [{ id: 1, name: 'Testinitiative' }] }))
      await page.goto('/dashboard')
      await expect(page.getByRole('button', { name: /Gesperrt: Bürgerbus 1 \(ab 13:00 Uhr\)/ })).toBeVisible()
      await expectReadable(page)
      await page.getByRole('button', { name: 'Woche', exact: true }).click()
      await expect(page.getByText(/ab 13:00 Uhr/).filter({ visible: true }).last()).toBeVisible()
      await expectReadable(page)
      await page.getByRole('button', { name: 'Tag', exact: true }).click()
      await expect(page.getByRole('region', { name: 'Gesperrte Fahrzeuge' })).toBeVisible()
      await expectReadable(page)

      await page.getByRole('region', { name: 'Zeitleiste' }).getByRole('button', { name: /Fahrt zur Tagespflege/ }).click()
      await expect(page.getByRole('dialog').getByRole('region', { name: 'Gesperrte Fahrzeuge' })).toBeVisible()
      await expectReadable(page)

      await page.goto('/fahrzeuginfos')
      await page.getByRole('checkbox').or(page.getByRole('button', { name: 'Details' })).filter({ visible: true }).first().click()
      await page.getByRole('button', { name: /bearbeiten/i }).filter({ visible: true }).first().click()
      const dialog = page.getByRole('dialog', { name: 'Fahrzeugdaten bearbeiten' })
      await dialog.getByRole('button', { name: 'Sperrzeiten' }).click()
      // The page behind it is none of the core views of F20.
      await page.addStyleTag({ content: 'main > :not(:has([role=dialog])) { visibility: hidden }' })
      await dialog.getByLabel('Gesperrt von').fill(today())
      await dialog.getByLabel('Grund').fill('Werkstatt')
      await expectReadable(page)
      await dialog.getByRole('button', { name: 'Sperrzeit eintragen' }).click()
      await expect(dialog.getByRole('button', { name: 'Trotzdem speichern' })).toBeFocused()
      await expectReadable(page, dialog.getByRole('group', { name: 'Eingeplante Fahrten' }))
    })

    test('target addresses of an admin', { tag: '@F03' }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true, role: 'admin' })
      api.targetAddresses = [targetAddress(1, 'Ärztehaus', { hinweise: 'Eingang über den Hof.' }), targetAddress(2, 'Bahnhof')]
      await page.goto('/zieladressen')
      await page.getByLabel('Bahnhof auswählen').filter({ visible: true }).click()
      await expect(page.getByRole('button', { name: 'Zieladresse löschen' })).toHaveCSS('opacity', '1')
      await expectReadable(page)

      await page.getByRole('button', { name: 'Zieladresse hinzufügen' }).click()
      await page.getByRole('button', { name: 'Zieladresse anlegen' }).click()
      await expect(page.getByRole('alert')).toBeVisible()
      await expectReadable(page)
    })

    test('target addresses in the form of a ride', { tag: '@F03' }, async ({ page }) => {
      test.slow()
      api = await mockApi(page, { signedIn: true, role: 'disponent' })
      api.targetAddresses = [targetAddress(1, 'Ärztehaus'), targetAddress(2, 'Bahnhof')]
      await page.goto('/dashboard')
      await (await openToday(page)).getByRole('button', { name: 'Neue Fahrt erstellen' }).click()
      // The suggestions cover a part of it, and a contrast can only be measured with a text.
      await page.getByPlaceholder('Hinweise').fill('Klingel defekt')
      await page.getByPlaceholder('Zieladresse', { exact: true }).click()
      await page.keyboard.press('ArrowDown')
      await expect(page.getByRole('listbox').getByRole('option', { selected: true })).toBeVisible()
      await expectReadable(page)
    })

    test('own profile', { tag: '@F20' }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true })
      await page.goto('/profil')
      await expect(page.getByLabel('E-Mail-Adresse')).toHaveValue(driver.email)
      // Without the overview its time cannot be chosen, and that has to be visible.
      const time = page.getByLabel('Uhrzeit der Tagesübersicht: Stunde')
      const background = () => time.evaluate(element => getComputedStyle(element).backgroundColor)
      await expect(time).toBeDisabled()
      const switchedOff = await background()
      await page.getByRole('checkbox', { name: 'Tagesübersicht' }).click()
      await expect(page.getByText('Gespeichert', { exact: true })).toBeVisible()
      expect(await background()).not.toBe(switchedOff)
      await expectReadable(page)
    })
  })
}
