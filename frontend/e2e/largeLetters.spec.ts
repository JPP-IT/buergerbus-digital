import { expect, test, type Locator, type Page } from '@playwright/test'

import { adminPages, inList, openAsAdmin } from './adminPages'
import { findClippedText, findHorizontalOverflow, findOutOfReach, findOutsideOfCard, findSqueezedText, findTextBeyondItsBox, setBrowserFontSize, widenLetters } from './layout'
import { dayFromToday, initiatives, mockApi, rentalRequest, ride, today, type MockApi } from './mockApi'

// F20: many who drive or plan set larger letters on their phone. Nothing leaves the screen sideways then, and every
// button and field can still be reached with a finger.

let api: MockApi
// Of the page and all its dialogs, so that one run lists every one of them.
let problems: Set<string>

test.beforeEach(() => { problems = new Set() })

test.afterEach(() => {
  expect.soft([...problems]).toEqual([])
  expect(api.unhandled, 'every request of the page is answered by the mock').toEqual([])
})

const sizes = [
  { percent: 125, width: 360, height: 740 },
  { percent: 150, width: 360, height: 740 },
  { percent: 200, width: 360, height: 740 },
  { percent: 200, width: 412, height: 915 },
  { percent: 125, width: 740, height: 360 },
  { percent: 150, width: 740, height: 360 },
  { percent: 200, width: 740, height: 360 },
]

function dayLabel(isoDate: string) {
  const [year, month, day] = isoDate.split('-').map(Number)
  return new Intl.DateTimeFormat('de-DE', { day: 'numeric', month: 'long', year: 'numeric' }).format(new Date(year, month - 1, day))
}

async function measure(element: Locator, where: string, { percent }: typeof sizes[number], { squeezed = true } = {}) {
  await expect(element).toBeVisible()
  const page = element.page()
  // At 200 % a long word alone can be wider than a phone.
  const sideways = percent < 200 ? [...await findHorizontalOverflow(page, { exceptTables: true }), ...await findTextBeyondItsBox(page), ...await findOutsideOfCard(page), ...await findClippedText(page)] : []
  // A field has no long word, so it fits at every size.
  if (percent >= 200) sideways.push(...(await findHorizontalOverflow(page, { exceptTables: true })).filter(problem => /^<(input|select|textarea)> .* reaches from/.test(problem)))
  for (const problem of [...sideways, ...squeezed ? await findSqueezedText(page, percent < 200 ? 4 : 3) : [], ...await findOutOfReach(page)]) problems.add(`${where}: ${problem}`)
}

async function useLargeLetters(page: Page, { percent, width, height }: typeof sizes[number]) {
  await page.setViewportSize({ width, height })
  await setBrowserFontSize(page, percent)
  await widenLetters(page)
}

for (const size of sizes) {
  test.describe(`letters at ${size.percent} % on ${size.width}x${size.height}`, () => {
    test.beforeEach(({ page }) => useLargeLetters(page, size))

    for (const { title, visit } of adminPages) {
      test(title, { tag: '@F20' }, async ({ page }) => {
        let step = 0
        await visit(page, { open: async (path, answers) => (api = await openAsAdmin(page, path, answers)), measure: element => measure(element, `step ${++step}`, size) })
      })
    }

    test('calendar, day and form of a ride', { tag: '@F20' }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true, role: 'disponent' })
      await page.goto('/dashboard')
      const day = page.getByRole('button', { name: new RegExp(dayLabel(today())) }).first()
      await measure(day, 'calendar', size)
      await day.click()
      const dialog = page.getByRole('dialog')
      await measure(dialog, 'day', size)
      await dialog.getByRole('button', { name: 'Bearbeiten' }).first().click()
      await measure(page.getByRole('dialog', { name: 'Fahrt bearbeiten' }), 'form of the ride', size)
    })

    test('day and profile of a driver', { tag: '@F20' }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true })
      await page.goto('/dashboard')
      await page.getByRole('button', { name: new RegExp(dayLabel(today())) }).first().click()
      await measure(page.getByRole('dialog'), 'day', size)
      await page.getByRole('button', { name: /^Fahrgäste anzeigen/ }).first().click()
      await measure(page.getByRole('dialog').getByText('Klingel defekt'), 'passengers', size)
      api.absences.push({ id: 900, fahrerId: 7, art: 'Urlaub', von: `${dayFromToday(20)}T00:00:00`, bis: `${dayFromToday(30)}T00:00:00` })
      await page.goto('/profil')
      const absences = page.getByRole('list', { name: 'Eingetragene Abwesenheiten' })
      await measure(absences, 'profile', size)
      for (const button of await absences.getByRole('button').all()) {
        await button.scrollIntoViewIfNeeded()
        await expect(button).toBeInViewport({ ratio: 1 })
      }
    })

    test('other views of the calendar and a new rental', { tag: '@F20' }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true, role: 'disponent' })
      await page.goto('/dashboard')
      for (const view of ['Woche', 'Tag']) {
        const button = page.getByRole('button', { name: view, exact: true })
        await button.click()
        await expect(page.getByText('Arztfahrt und Einkauf').filter({ visible: true }).first()).toBeVisible()
        if (view === 'Tag') {
          // The day opens shortly before its first ride.
          const timeline = page.getByRole('region', { name: 'Zeitleiste' })
          await timeline.evaluate(box => box.scrollIntoView({ block: 'center' }))
          await expect(timeline.getByRole('button').first()).toBeInViewport({ ratio: 0.5 })
        }
        await measure(button, view, size)
      }
      await page.getByRole('button', { name: 'Drucken' }).click()
      const print = page.getByRole('dialog', { name: 'Tagesplan drucken' })
      await measure(print, 'print', size)
      await print.getByRole('button', { name: 'Dialog schließen' }).click()
      await page.getByRole('button', { name: /^Fahrt öffnen/ }).first().click()
      await page.getByRole('button', { name: 'Neue Fahrt erstellen' }).click()
      const form = page.getByRole('dialog', { name: 'Neue Fahrt erstellen' })
      await measure(form, 'new ride', size)
      await form.getByRole('button', { name: 'Vermietung' }).click()
      await measure(form, 'new rental', size)
    })

    test('long rides side by side', { tag: '@F20' }, async ({ page }) => {
      // The columns are narrow, but every word can be read, on two lines if need be.
      api = await mockApi(page, { signedIn: true, role: 'disponent' })
      const rides = [1, 2, 3].map(id => ride(id, today(), '10:00', { anzahlFahrgaeste: 2 }, 150))
      await page.route(url => url.pathname === '/api/v1/rides', route => route.request().method() === 'GET' ? route.fulfill({ json: rides }) : route.fallback())
      await page.goto('/dashboard')
      await page.getByRole('button', { name: 'Tag', exact: true }).click()
      await measure(page.getByRole('region', { name: 'Zeitleiste' }).getByText('2 Fahrgäste').first(), 'day', size, { squeezed: false })
    })

    test('rental requests', { tag: '@F20' }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true, role: 'disponent' })
      api.rentalRequests = [rentalRequest(1, dayFromToday(5), { personenzahl: 9 })]
      await page.goto('/mietanfragen')
      for (const answer of ['Annehmen', 'Ablehnen']) {
        const button = page.getByRole('button', { name: answer })
        await measure(button, 'requests', size)
        await button.click()
        const dialog = page.getByRole('dialog')
        if (answer === 'Annehmen') await expect(dialog.getByRole('status')).toHaveText(/^Angefragt sind 9 Personen/)
        await measure(dialog, answer, size)
        await dialog.getByRole('button', { name: 'Dialog schließen' }).click()
      }
    })

    test('rental request of a guest', { tag: '@F20' }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true, role: 'gast' })
      await page.goto('/dashboard')
      await page.getByRole('button', { name: 'Mietanfrage stellen' }).click()
      await measure(page.getByRole('dialog', { name: 'Mietanfrage stellen' }), 'request', size)
    })

    test('pages without signing in', { tag: '@F20' }, async ({ page }) => {
      api = await mockApi(page)
      await page.goto('/')
      await measure(page.getByRole('button', { name: 'Login', exact: true }), 'login', size)
      await page.goto('/passwort-vergessen')
      await measure(page.getByRole('heading', { level: 1 }), 'forgotten password', size)
      await page.goto('/reset-password#token=test-token')
      await measure(page.getByLabel('Neues Passwort', { exact: true }), 'new password', size)
    })

    test('menu', { tag: '@F20' }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true, role: 'admin' })
      await page.goto('/dashboard')
      await page.getByRole('button', { name: 'Navigation öffnen' }).click()
      await measure(page.getByRole('button', { name: 'Abmelden' }), 'menu', size)
    })
  })
}

async function openVehicle(page: Page) {
  api = await openAsAdmin(page, '/fahrzeuginfos', { '/api/v1/initiatives/options': initiatives, '/api/v1/vehicles/1/maintenance': [], '/api/v1/vehicles/1/damages': [] })
  await page.route(url => url.pathname === '/api/v1/vehicles/1', route => route.request().method() === 'PUT' ? route.fulfill({ json: { id: 1, ...route.request().postDataJSON() as object } }) : route.fallback())
  await inList(page.getByRole('checkbox')).check()
  await page.getByRole('button', { name: 'Daten bearbeiten' }).click()
  return page.getByRole('dialog', { name: 'Fahrzeugdaten bearbeiten' })
}

async function openPassenger(page: Page) {
  api = await openAsAdmin(page, '/fahrgastinfos')
  await page.getByRole('button', { name: 'Fahrgast hinzufügen' }).click()
  return page.getByRole('dialog', { name: 'Fahrgast hinzufügen' })
}

async function openRide(page: Page) {
  api = await mockApi(page, { signedIn: true, role: 'disponent' })
  await page.goto('/dashboard')
  await page.getByRole('button', { name: new RegExp(dayLabel(today())) }).first().click()
  await page.getByRole('dialog').getByRole('button', { name: 'Bearbeiten' }).first().click()
  return page.getByRole('dialog', { name: 'Fahrt bearbeiten' })
}

const overlap = {
  status: 409,
  json: {
    title: 'Mögliche Überschneidung', status: 409, detail: 'Das ausgewählte Fahrzeug ist in diesem Zeitraum bereits belegt.',
    ueberschneidungen: [{ art: 'Fahrzeug', hinweis: 'Das Fahrzeug fährt von 10:00 bis 11:00 Uhr eine andere Fahrt.', fahrtId: 2, startzeit: `${today()}T10:00:00`, ende: `${today()}T11:00:00`, termin: null }],
  },
}

// Scrolling to an answer takes two frames.
const settle = (page: Page) => page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(() => requestAnimationFrame(resolve)))))

// There the dialog scrolls as a whole, and the answer to a button would appear out of sight.
for (const size of sizes.filter(({ percent }) => percent === 200)) {
  test.describe(`answers with letters at ${size.percent} % on ${size.width}x${size.height}`, () => {
    test.beforeEach(({ page }) => useLargeLetters(page, size))

    test('a name that is missing', { tag: '@F20' }, async ({ page }) => {
      api = await openAsAdmin(page, '/initiativen')
      await inList(page.getByRole('button', { name: 'Bearbeiten' })).click()
      const name = page.getByRole('dialog').getByRole('textbox', { name: 'Name' })
      await name.fill('')
      await name.press('Enter')
      await expect(page.getByText('Bitte gib einen Namen ein.')).toBeInViewport({ ratio: 1 })
    })

    test('a passenger without an initiative', { tag: '@F20' }, async ({ page }) => {
      const dialog = await openPassenger(page)
      await dialog.getByRole('textbox', { name: 'Vorname' }).fill('Anna')
      await dialog.getByRole('textbox', { name: 'Nachname' }).fill('Musterfrau')
      // The second answer is the same as the first, so nothing in the dialog changes.
      for (const field of ['Nachname', 'Vorname']) {
        await dialog.getByRole('textbox', { name: field }).press('Enter')
        await expect(dialog.getByText('Bitte eine Initiative auswählen.'), field).toBeInViewport({ ratio: 1 })
      }
    })

    test('a maintenance without a date, and what is not saved yet', { tag: '@F20' }, async ({ page }) => {
      const dialog = await openVehicle(page)
      await dialog.getByRole('button', { name: 'Wartungen' }).click()
      // As long as a finger does, so that letting go of the key comes after the answer.
      await dialog.getByLabel('Letzter Termin').press('Enter', { delay: 90 })
      const message = dialog.getByText('Letzter Termin ist erforderlich.')
      await expect(message).toBeVisible()
      await settle(page)
      await expect(message).toBeInViewport({ ratio: 1 })

      // The old message comes back with its tab. It answers nothing, so the tab stays in sight.
      const tab = (name: string) => dialog.getByRole('button', { name, exact: true })
      await dialog.getByLabel('Ort').fill('Werkstatt Nord')
      await tab('Schäden').click()
      await dialog.getByLabel('Entstanden am').press('Enter', { delay: 90 })
      const damage = dialog.getByText('Beschreibung ist erforderlich.')
      await expect(damage).toBeVisible()
      await settle(page)
      await expect(damage).toBeInViewport({ ratio: 1 })
      await tab('Wartungen').click()
      await expect(message).toBeVisible()
      await settle(page)
      await expect(tab('Wartungen')).toBeInViewport({ ratio: 1 })

      await tab('Stammdaten').click()
      await dialog.getByRole('button', { name: 'Änderungen speichern' }).click()
      await expect(dialog.getByText('Das Fahrzeug ist gespeichert.')).toBeInViewport({ ratio: 1 })
    })

    test('the same refusal once more', { tag: '@F20' }, async ({ page }) => {
      const dialog = await openRide(page)
      await page.route(url => url.pathname === '/api/v1/rides/1', route => route.request().method() === 'PUT' ? route.fulfill({ status: 500 }) : route.fallback())
      for (const attempt of ['first', 'second', 'third']) {
        await dialog.getByRole('button', { name: 'Änderungen übernehmen' }).click()
        await expect(dialog.getByRole('alert'), `the ${attempt} answer`).toBeInViewport({ ratio: 0.9 })
      }
    })

    test('a ride at the same time as another', { tag: '@F20' }, async ({ page }) => {
      const dialog = await openRide(page)
      await page.route(url => url.pathname === '/api/v1/rides/1', route => route.request().method() === 'PUT' ? route.fulfill(overlap) : route.fallback())
      await dialog.getByRole('button', { name: 'Änderungen übernehmen' }).click()
      // The notice can be higher than the screen. It is there then, and not just its last line.
      await expect(dialog.getByRole('alert')).toBeInViewport({ ratio: 0.5 })
    })
  })
}

// Sideways with the bars of the browser, at the usual size of the letters.
for (const { form, open, button } of [
  { form: 'ride', open: openRide, button: 'Änderungen übernehmen' },
  { form: 'vehicle', open: openVehicle, button: 'Änderungen speichern' },
  { form: 'passenger', open: openPassenger, button: 'Fahrgast anlegen' },
]) {
  test(`the buttons of the form of a ${form} stay in sight on a phone held sideways`, { tag: '@F20' }, async ({ page }) => {
    await page.setViewportSize({ width: 740, height: 300 })
    const save = (await open(page)).getByRole('button', { name: button })
    await expect(save).toBeInViewport({ ratio: 1 })
    await page.setViewportSize({ width: 640, height: 280 })
    await expect(save).toBeInViewport({ ratio: 1 })
  })
}

for (const percent of [100, 125, 150, 200]) {
  test(`the field being filled in stays in sight when the phone is turned, with letters at ${percent} %`, { tag: '@F20' }, async ({ page }) => {
    await useLargeLetters(page, { percent, width: 360, height: 740 })
    const hint = (await openRide(page)).getByPlaceholder('Hinweise').last()
    await hint.fill('Bitte zweimal klingeln.')
    for (const size of [{ width: 740, height: 360 }, { width: 360, height: 740 }]) {
      await page.setViewportSize(size)
      await expect(hint, `${size.width} x ${size.height}`).toBeInViewport({ ratio: 1 })
    }
  })
}

test('turning the phone does not throw back whoever only reads', { tag: '@F20' }, async ({ page }) => {
  await useLargeLetters(page, { percent: 200, width: 360, height: 740 })
  const dialog = await openRide(page)
  await expect(dialog.getByPlaceholder('Hinweise').last()).toBeAttached()
  const scrolled = () => dialog.evaluate(box => box.scrollTop)
  await dialog.evaluate(box => { box.scrollTop = 3000 })
  await page.setViewportSize({ width: 740, height: 360 })
  await settle(page)
  expect(await scrolled()).toBeGreaterThan(1000)
})
