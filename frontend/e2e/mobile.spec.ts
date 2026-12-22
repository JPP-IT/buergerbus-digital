import { expect, test, type Locator, type Page } from '@playwright/test'

import { expectMobileLayout, findHorizontalOverflow, MIN_TARGET_PX } from './layout'
import {
  buildRides, colleague, dayFromToday, driver, furtherDrivers, loginRejected, mockApi, password, rentalRequest, ride, today, type MockApi,
} from './mockApi'

// F15: login, calendar and day plan, own ride and the driver's availability on a phone and a tablet,
// upright and sideways, see the projects in playwright.config.ts.

const OWN_RIDE = 'Arztfahrt und Einkauf mit Rückfahrt'
const OPEN_RIDE = 'Fahrt zur Tagespflege'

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

test.describe('F15 Login', () => {
  test('signs in on a small screen', { tag: '@F15' }, async ({ page }) => {
    api = await mockApi(page)
    await page.goto('/')

    await expect(page.getByRole('heading', { name: 'Login' })).toBeVisible()
    await expectMobileLayout(page)

    await page.getByLabel('E-Mail-Adresse').fill(driver.email)
    await page.getByLabel('Passwort', { exact: true }).fill(password)
    await page.getByRole('button', { name: 'Passwort anzeigen' }).click()
    await expect(page.getByLabel('Passwort', { exact: true })).toHaveAttribute('type', 'text')
    await page.getByRole('button', { name: 'Login', exact: true }).click()

    await expect(page).toHaveURL(/\/dashboard$/)
  })

  test('shows a wrong password readably', { tag: '@F15' }, async ({ page }) => {
    api = await mockApi(page)
    await page.goto('/')

    await page.getByLabel('E-Mail-Adresse').fill(driver.email)
    await page.getByLabel('Passwort', { exact: true }).fill('falsch')
    await page.getByRole('button', { name: 'Login', exact: true }).click()

    await expect(page.getByText(loginRejected)).toBeVisible()
    await expectMobileLayout(page)
  })
})

test.describe('F15 password pages', () => {
  // The same page opens for every invitation: eye buttons and the way back are large enough to tap.
  test('setting a new password fits the screen', { tag: '@F15' }, async ({ page }) => {
    api = await mockApi(page)
    await page.goto('/reset-password?token=test-token')

    const password = page.getByLabel('Neues Passwort', { exact: true })
    await password.fill('Test-Passwort-2')
    await page.getByRole('button', { name: 'Passwort anzeigen' }).click()
    await expect(password).toHaveAttribute('type', 'text')
    await expect(page.getByRole('link', { name: 'Zurück zum Login' })).toBeVisible()
    await expectMobileLayout(page)
  })

  test('asking for a new password fits the screen', { tag: '@F15' }, async ({ page }) => {
    api = await mockApi(page)
    await page.goto('/passwort-vergessen')

    await expect(page.getByRole('link', { name: 'Zurück zum Login' })).toBeVisible()
    await expectMobileLayout(page)
  })
})

test.describe('F15 calendar and day plan', () => {
  test.beforeEach(async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    await page.goto('/dashboard')
    await expect(page.getByRole('button', { name: new RegExp(dayLabel(today())) }).first()).toBeVisible()
  })

  test('month, week and day fit the screen', { tag: '@F15' }, async ({ page }) => {
    const width = page.viewportSize()!.width
    const todayInMonth = page.getByRole('button', { name: new RegExp(dayLabel(today())) }).first()
    // On a phone the month shows a dot per ride, from 640 px the start of each ride.
    if (width < 640) {
      await expect(todayInMonth.locator('[aria-hidden="true"] > .rounded-full').first()).toBeVisible()
    } else {
      await expect(todayInMonth.getByText('08:45', { exact: true })).toBeVisible()
    }
    await expectMobileLayout(page)

    await page.getByRole('button', { name: 'Woche', exact: true }).click()
    // A screen reader hears time and title of each ride, not only how many there are.
    const todayInWeek = page.getByRole('button', { name: new RegExp(`\\d{2}:\\d{2}.* Uhr ${OWN_RIDE}`) })
    await expect(todayInWeek).toBeVisible()
    // Below 1024 px the week is a list of days with time and title, above it a grid of seven days.
    if (width < 1024) {
      await expect(page.getByRole('listitem').filter({ hasText: OWN_RIDE })).toContainText('08:45')
    } else {
      await expect(todayInWeek).toContainText(OWN_RIDE)
    }
    await expectMobileLayout(page)

    await page.getByRole('button', { name: 'Tag', exact: true }).click()
    await expect(page.getByRole('button', { name: new RegExp(OWN_RIDE) })).toBeVisible()
    // The day opens shortly before the first ride (08:45), not at midnight.
    await expect(page.getByText('08:00', { exact: true })).toBeInViewport()
    await expect(page.getByText('01:00', { exact: true })).not.toBeInViewport()
    await expectMobileLayout(page)
  })

  test('a long link in a notice stays on the screen', { tag: '@F15' }, async ({ page }) => {
    const link = 'https://example.test/hinweise/fahrplan/winter/eine-sehr-lange-adresse-ohne-leerzeichen-die-nicht-umbricht'
    api = await mockApi(page, { signedIn: true, notices: [{ id: '1', title: 'Neuer Fahrplan', message: `Alles unter ${link}`, priority: 'Info' }] })
    await page.goto('/dashboard')

    await expect(page.getByText(link)).toBeVisible()
    await expectMobileLayout(page)
  })

  test('the navigation fits the screen', { tag: '@F15' }, async ({ page }) => {
    await page.getByRole('button', { name: 'Navigation öffnen' }).click()
    await expect(page.getByRole('button', { name: 'Abmelden' })).toBeVisible()
    await expectMobileLayout(page)
  })

  test('the day plan lists the rides of the day', { tag: '@F15' }, async ({ page }) => {
    const dialog = await openToday(page)

    await expect(dialog.getByRole('heading', { name: OWN_RIDE })).toBeVisible()
    await expect(dialog.getByRole('heading', { name: OPEN_RIDE })).toBeVisible()
    await expectMobileLayout(page)

    // Scrolled down to the end, the last button lies inside the dialog and on the screen. click() would
    // scroll a hidden part into view itself, so the test compares the positions.
    const lastButton = dialog.getByRole('article').last().getByRole('button').last()
    await lastButton.evaluate(button => button.closest('.overflow-y-auto')?.scrollTo({ top: 1e6 }))
    const [buttonBox, dialogBox] = [await lastButton.boundingBox(), await dialog.boundingBox()]
    expect(buttonBox!.y + buttonBox!.height).toBeLessThanOrEqual(Math.min(dialogBox!.y + dialogBox!.height, page.viewportSize()!.height))
    await expect(lastButton).toBeInViewport({ ratio: 1 })
  })
})

test.describe('F15 day plan of the disposition', () => {
  // Return trip, tour, series and status beside each other: the title must not be squeezed to a few letters.
  test('a ride with every badge keeps its title readable', { tag: '@F15' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const serie = { regel: 'Woechentlich', intervall: 1, wochentage: [3], ende: null, anzahl: 4 }
    const ride = { ...buildRides()[0], tour: 'Vormittagstour Nord', serieId: 5, serieEinzelnGeaendert: true, serie }
    await page.route(url => url.pathname === '/api/v1/rides', route => route.fulfill({ json: [ride] }))
    await page.goto('/dashboard')

    const day = await openToday(page)
    await expect(day.getByRole('heading', { name: OWN_RIDE })).toBeVisible()
    await expectMobileLayout(page)
  })
})

test.describe('F15 own ride', () => {
  test('a driver reaches the passengers of the own ride in two taps', { tag: '@F15' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    await page.goto('/dashboard')

    const dialog = await openToday(page)
    // The driver sees which bus the ride takes.
    await expect(dialog.getByRole('article').filter({ has: page.getByRole('heading', { name: OWN_RIDE }) }))
      .toContainText('Bürgerbus 1 (XX-BB 101)')
    const toggle = dialog.getByRole('button', { name: `Fahrgäste anzeigen: ${OWN_RIDE}` })
    await expect(toggle).toHaveAttribute('aria-expanded', 'false')
    await toggle.click()
    await expect(dialog.getByRole('button', { name: `Fahrgäste ausblenden: ${OWN_RIDE}` }))
      .toHaveAttribute('aria-expanded', 'true')

    const passenger = dialog
      .getByRole('list', { name: `Fahrgäste: ${OWN_RIDE}` })
      .getByRole('listitem')
      .filter({ hasText: 'Anna Testperson' })
    // Right after the tap, without scrolling: the click itself would have scrolled the button into view only.
    await expect(passenger.getByText('Anna Testperson')).toBeInViewport()
    await expect(passenger).toContainText('Abholung 09:00')
    await expect(passenger).toContainText('Lange Dorfstraße 123a')
    await expect(passenger).toContainText('Gemeinschaftspraxis am Marktplatz')
    await expect(passenger).toContainText('Rückfahrt')
    await expect(passenger).toContainText('11:30')
    await expect(passenger.getByRole('link', { name: '0170 1234567' })).toHaveAttribute('href', 'tel:01701234567')
    // F02: every number can be called, and the notes are there without another tap.
    await expect(passenger.getByRole('link', { name: '0151 2345678' })).toHaveAttribute('href', 'tel:01512345678')
    await expect(passenger.getByRole('link', { name: '(01234) 56 78-90' })).toHaveAttribute('href', 'tel:01234567890')
    await expect(passenger).toContainText('Klingel defekt, bitte vorher anrufen.')
    await expectMobileLayout(page)

    // The box follows the saved state: it is ticked once the ride has been loaded again.
    const checkbox = passenger.getByRole('checkbox', { name: 'Anna Testperson' })
    await checkbox.click()
    await expect(checkbox).toBeChecked()
  })
})

test.describe('F15 availability', () => {
  test('a driver takes an open ride and gives it back', { tag: '@F15' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    await page.goto('/dashboard')

    await page.getByRole('button', { name: 'Offene Fahrten', exact: true }).click()
    await expectMobileLayout(page)
    await page.getByRole('button', { name: 'Alle Fahrten', exact: true }).click()

    const dialog = await openToday(page)
    const openRide = dialog.getByRole('article').filter({ hasText: OPEN_RIDE })
    await openRide.getByRole('button', { name: 'Anmelden' }).click()
    await expect(openRide.getByRole('button', { name: 'Abmelden' })).toBeVisible()
    // In the filter "Offene Fahrten" the ride would leave the list at once: the message says what happened.
    await expect(dialog.getByRole('status').filter({ hasText: 'Du fährst am' })).toContainText(OPEN_RIDE)
    await expectMobileLayout(page)

    await openRide.getByRole('button', { name: 'Abmelden' }).click()
    await expect(openRide.getByRole('button', { name: 'Anmelden' })).toBeVisible()
  })

  test('the own profile fits the screen', { tag: '@F15' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    await page.goto('/profil')

    await expect(page.getByLabel('E-Mail-Adresse')).toHaveValue(driver.email)
    await expectMobileLayout(page)

    // The profile is loaded again after saving: the message stays and stands next to the button.
    await page.getByRole('textbox', { name: 'Ort', exact: true }).fill('Neustadt')
    await page.getByRole('button', { name: 'Speichern', exact: true }).click()
    await expect(page.getByRole('status').filter({ hasText: 'Profil wurde gespeichert.' })).toBeInViewport()
    await expect(page.getByRole('textbox', { name: 'Ort', exact: true })).toHaveValue('Neustadt')
  })
})

test.describe('F15 keyboard', () => {
  // A focus on a button that is gone leaves the dialog: Escape would no longer close it.
  test('the question whether to delete keeps the focus in the day', { tag: '@F15' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/dashboard')

    const dialog = await openToday(page)
    const remove = dialog.getByRole('button', { name: 'Löschen', exact: true }).first()
    await remove.focus()
    await page.keyboard.press('Enter')
    await expect(dialog.getByRole('button', { name: 'Abbrechen' })).toBeFocused()
    await page.keyboard.press('Enter')
    await expect(remove).toBeFocused()
    await page.keyboard.press('Escape')
    await expect(page.getByRole('dialog')).toHaveCount(0)
  })

  // Behind the form lies the calendar: Enter there would open a day nobody sees.
  test('the keyboard stays in the form of a ride', { tag: '@F15' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/dashboard')

    const day = await openToday(page)
    await day.getByRole('button', { name: 'Neue Fahrt erstellen' }).click()
    const form = page.getByRole('dialog', { name: 'Neue Fahrt erstellen' })
    await expect(form.getByRole('button', { name: 'Dialog schließen' })).toBeFocused()

    for (let tab = 0; tab < 60; tab++) await page.keyboard.press('Tab')
    expect(await form.evaluate(element => element.contains(document.activeElement))).toBe(true)

    // Escape would throw away what was entered.
    await page.keyboard.press('Escape')
    await expect(form).toBeVisible()
  })
})

// As on a slow network: matching requests wait until release() is called and then go on to the mock.
async function slowDown(page: Page, path: RegExp, method: string) {
  let release!: () => void
  const released = new Promise<void>(resolve => { release = resolve })
  const requests: string[] = []
  await page.route(url => path.test(url.pathname), async route => {
    if (route.request().method() !== method) return route.fallback()
    requests.push(new URL(route.request().url()).pathname)
    await released
    return route.fallback()
  })
  return { requests, release: () => release() }
}

// The answer of a request has arrived and React has rendered what follows from it.
async function settled(page: Page, response: Promise<unknown>) {
  await response
  await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))))
}

function isoDay(offset: number) {
  const [year, month, day] = today().split('-').map(Number)
  return new Date(Date.UTC(year, month - 1, day + offset)).toISOString().slice(0, 10)
}

test.describe('F09 ride form and series', () => {
  test('editing a ride keeps the day open until the ride is there', { tag: '@F09' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const loads = await slowDown(page, /^\/api\/v1\/rides\/1$/, 'GET')
    await page.goto('/dashboard')

    await openToday(page)
    const ownRide = () => page.getByRole('dialog').getByRole('article').filter({ has: page.getByRole('heading', { name: OWN_RIDE }) })
    await ownRide().getByRole('button', { name: 'Bearbeiten' }).click()
    const loading = ownRide().getByRole('button', { name: 'Lädt …' })
    await expect(loading).toHaveAttribute('aria-busy', 'true')
    await expect(loading).toBeFocused()

    // Closed in the meantime, the late answer opens no form.
    await page.keyboard.press('Escape')
    await expect(page.getByRole('dialog')).toHaveCount(0)
    const answer = page.waitForResponse(response => new URL(response.url()).pathname === '/api/v1/rides/1')
    loads.release()
    await settled(page, answer)
    await expect(page.getByRole('dialog')).toHaveCount(0)

    await openToday(page)
    await ownRide().getByRole('button', { name: 'Bearbeiten' }).click()
    await expect(page.getByRole('dialog', { name: 'Fahrt bearbeiten' })).toBeVisible()
  })

  // Who asks to delete a ride no longer wants to edit the other one: the late answer opens no form.
  test('asking to delete a ride drops the one that is still loading', { tag: '@F09' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const loads = await slowDown(page, /^\/api\/v1\/rides\/1$/, 'GET')
    await page.goto('/dashboard')

    const day = await openToday(page)
    const rideOf = (title: string) => day.getByRole('article').filter({ has: page.getByRole('heading', { name: title }) })
    await rideOf(OWN_RIDE).getByRole('button', { name: 'Bearbeiten' }).click()
    await rideOf(OPEN_RIDE).getByRole('button', { name: 'Löschen' }).click()
    await expect(day.getByText('Fahrt wirklich löschen?')).toBeVisible()

    const answer = page.waitForResponse(response => new URL(response.url()).pathname === '/api/v1/rides/1')
    loads.release()
    await settled(page, answer)
    await expect(page.getByRole('dialog', { name: 'Fahrt bearbeiten' })).toHaveCount(0)
    await expect(day.getByText('Fahrt wirklich löschen?')).toBeVisible()
  })

  // It also shows that it is loading until the answer that opens the form has arrived, not the one dropped before.
  // The question loads the ride as well, so that is the second answer.
  test('"Bearbeiten" works again right after the question whether to delete', { tag: '@F09' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const loads: Array<() => void> = []
    await page.route(url => url.pathname === '/api/v1/rides/1', async route => {
      await new Promise<void>(resolve => loads.push(resolve))
      return route.fallback()
    })
    await page.goto('/dashboard')

    const day = await openToday(page)
    const own = day.getByRole('article').filter({ has: page.getByRole('heading', { name: OWN_RIDE }) })
    await own.getByRole('button', { name: 'Bearbeiten' }).click()
    await own.getByRole('button', { name: 'Löschen' }).click()
    await expect.poll(() => loads.length).toBe(2)
    loads[1]()
    await day.getByRole('button', { name: 'Abbrechen' }).click()
    await own.getByRole('button', { name: 'Bearbeiten' }).click()
    await expect.poll(() => loads.length).toBe(3)

    const dropped = page.waitForResponse(response => new URL(response.url()).pathname === '/api/v1/rides/1')
    loads[0]()
    await settled(page, dropped)
    await expect(own.getByRole('button', { name: 'Lädt …' })).toBeVisible()
    loads[2]()
    await expect(page.getByRole('dialog', { name: 'Fahrt bearbeiten' })).toBeVisible()
  })

  // Sideways on a phone the list of overlaps must not push the button out of the dialog.
  // Who opens the form right after signing in is faster than the vehicles.
  test('a new ride gets the only vehicle even when it arrives after the form opened', { tag: '@F09' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const vehicles = await slowDown(page, /^\/api\/v1\/vehicles$/, 'GET')
    await page.goto('/dashboard')

    const day = await openToday(page)
    await day.getByRole('button', { name: 'Neue Fahrt erstellen' }).click()
    const form = page.getByRole('dialog', { name: 'Neue Fahrt erstellen' })
    await expect(form.getByText('Kein Fahrzeug verfügbar.')).toBeVisible()
    await form.getByRole('textbox', { name: 'Bemerkungen' }).fill('Schon getippt')

    vehicles.release()
    await expect(form.getByText('Ein Fahrzeug wurde automatisch vorausgewählt.')).toBeVisible()
    await expect(form.getByLabel('Fahrzeug', { exact: true })).toHaveValue('1')
    await expect(form.getByRole('button', { name: '+ Fahrgast hinzufügen' })).toBeEnabled()
    await expect(form.getByRole('textbox', { name: 'Bemerkungen' })).toHaveValue('Schon getippt')
  })

  test('a ride that was saved without a vehicle stays without one', { tag: '@F09' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const vehicles = await slowDown(page, /^\/api\/v1\/vehicles$/, 'GET')
    await page.route(url => url.pathname === '/api/v1/rides/1', route =>
      route.fulfill({ json: { ...buildRides()[0], fahrzeugId: null } }))
    await page.goto('/dashboard')

    const day = await openToday(page)
    await day.getByRole('article').filter({ has: page.getByRole('heading', { name: OWN_RIDE }) })
      .getByRole('button', { name: 'Bearbeiten' }).click()
    const form = page.getByRole('dialog', { name: 'Fahrt bearbeiten' })
    await expect(form).toBeVisible()

    const answer = page.waitForResponse(response => new URL(response.url()).pathname === '/api/v1/vehicles')
    vehicles.release()
    await settled(page, answer)
    await expect(form.getByLabel('Fahrzeug', { exact: true }).getByRole('option')).toHaveCount(2)
    await expect(form.getByLabel('Fahrzeug', { exact: true })).toHaveValue('')
  })

  test('"Trotzdem speichern" stays in reach with many overlaps', { tag: '@F09' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const date = today()
    let answer!: () => void
    const answered = new Promise<void>(resolve => { answer = resolve })
    await page.route(url => url.pathname === '/api/v1/rides/1', async route => {
      if (route.request().method() !== 'PUT') return route.fallback()
      await answered
      return route.fulfill({
        status: 409,
        contentType: 'application/problem+json',
        body: JSON.stringify({
          title: 'Mögliche Überschneidung',
          status: 409,
          detail: 'Das ausgewählte Fahrzeug ist in diesem Zeitraum bereits belegt.',
          ueberschneidungen: [2, 3, 4, 5].map(id => ({
            art: 'Fahrzeug',
            hinweis: `Das Fahrzeug fährt von ${8 + id}:00 bis ${9 + id}:00 Uhr eine andere Fahrt mit mehreren Fahrgästen.`,
            fahrtId: id,
            startzeit: `${date}T${8 + id}:00:00`,
            ende: `${date}T${9 + id}:00:00`,
            termin: null,
          })),
        }),
      })
    })
    await page.goto('/dashboard')

    const day = await openToday(page)
    await day.getByRole('article').filter({ has: page.getByRole('heading', { name: OWN_RIDE }) })
      .getByRole('button', { name: 'Bearbeiten' }).click()
    const form = page.getByRole('dialog', { name: 'Fahrt bearbeiten' })
    const save = form.getByRole('button', { name: 'Änderungen übernehmen' })
    // While saving, the button keeps the focus, so that the keyboard stays in the form.
    await save.focus()
    await page.keyboard.press('Enter')
    await expect(save).toHaveAttribute('aria-disabled', 'true')
    await expect(save).toBeFocused()
    answer()

    const confirm = form.getByRole('button', { name: 'Trotzdem speichern' })
    await expect(confirm).toBeInViewport({ ratio: 1 })
    const [confirmBox, formBox] = [await confirm.boundingBox(), await form.boundingBox()]
    expect(confirmBox!.y + confirmBox!.height).toBeLessThanOrEqual(formBox!.y + formBox!.height)
    await expect(save).not.toHaveAttribute('aria-disabled', 'true')

    // The buttons below the notice stay in the dialog as well.
    await expect(save).toBeInViewport({ ratio: 1 })
    const saveBox = await save.boundingBox()
    expect(saveBox!.y + saveBox!.height).toBeLessThanOrEqual(formBox!.y + formBox!.height)

    // On a small phone the footer is higher than the space left and scrolls to its last button.
    await page.setViewportSize({ width: 360, height: 600 })
    await expect(confirm).toBeVisible()
    await form.locator('footer').evaluate(footer => footer.scrollTo({ top: 1e6 }))
    const [lastBox, smallFormBox] = [await save.boundingBox(), await form.boundingBox()]
    expect(lastBox!.y + lastBox!.height).toBeLessThanOrEqual(smallFormBox!.y + smallFormBox!.height)
  })

  test('deleting a whole series of past dates says that nothing was deleted', { tag: '@F09' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const rides = buildRides().map(entry => entry.id === 3
      ? { ...entry, serieId: 5, serie: { regel: 'Woechentlich', intervall: 1, wochentage: [1], ende: null, anzahl: 3 } }
      : entry)
    await page.route(url => url.pathname === '/api/v1/rides', route =>
      route.request().method() === 'GET' ? route.fulfill({ json: rides }) : route.fallback())
    await page.route(url => url.pathname === '/api/v1/rides/3', route => route.fulfill({ json: rides[2] }))
    await page.route(url => url.pathname === '/api/v1/rides/3/series', route =>
      route.request().method() === 'DELETE' ? route.fulfill({ json: { geloescht: 0, behalten: 3 } }) : route.fallback())
    await page.goto('/dashboard')

    const day = await openToday(page)
    await day.getByRole('article').filter({ has: page.getByRole('heading', { name: OPEN_RIDE }) })
      .getByRole('button', { name: 'Löschen', exact: true }).click()
    await day.getByRole('button', { name: 'Ganze Serie' }).click()
    await expect(day.getByRole('status').filter({ hasText: 'Es wurde kein Termin gelöscht.' }))
      .toContainText('3 Termine bleiben erhalten, weil sie vergangen, abgeschlossen oder abgehakt sind.')
  })
})

test.describe('F13 several people at work', () => {
  // A field with its label.
  const MIN_FORM_PX = 90
  const articleOf = (day: Locator, title: string) => day.getByRole('article').filter({ has: day.page().getByRole('heading', { name: title }) })

  test('a ride changed by somebody else is not overwritten and the own entries stay', { tag: '@F13' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/dashboard')
    await articleOf(await openToday(page), OWN_RIDE).getByRole('button', { name: 'Bearbeiten' }).click()

    const form = page.getByRole('dialog', { name: 'Fahrt bearbeiten' })
    const remarks = form.getByRole('textbox', { name: 'Bemerkungen' })
    await remarks.fill('Bitte zweimal klingeln.')
    api.changeRide(1, { startzeit: `${today()}T08:30:00` }, [
      { feld: 'Abfahrt', alt: '08:45', neu: '08:30', fahrgast: null },
      { feld: 'Telefon', alt: null, neu: null, fahrgast: 'Anna Testperson' },
    ])

    // The calendar is loaded again after the first refusal. A second try still does not overwrite the change.
    const save = form.getByRole('button', { name: 'Änderungen übernehmen' })
    const notice = form.getByRole('alert')
    const load = notice.getByRole('button', { name: 'Aktuellen Stand laden' })
    for (let attempt = 0; attempt < 2; attempt++) {
      const reloaded = page.waitForResponse(response => new URL(response.url()).pathname === '/api/v1/rides')
      await save.click()
      await settled(page, reloaded)
      await expect(notice).toContainText('Diese Fahrt wurde inzwischen geändert.')
      await expect(save).not.toHaveAttribute('aria-disabled', 'true')
    }
    await expect(notice).toContainText(`von ${colleague}`)
    await expect(notice).toContainText('Abfahrt: 08:30 (vorher 08:45)')
    await expect(notice).toContainText('Anna Testperson: Telefon geändert')
    await expect(form.getByRole('button', { name: 'Trotzdem speichern' })).toHaveCount(0)
    await expect(remarks).toHaveValue('Bitte zweimal klingeln.')
    await expect(load).toBeInViewport({ ratio: 1 })
    await expect(save).toBeInViewport({ ratio: 1 })
    expect((await load.boundingBox())!.height).toBeGreaterThanOrEqual(MIN_TARGET_PX)
    expect(await findHorizontalOverflow(page)).toEqual([])

    // The button is gone afterwards: the focus stays in the form.
    await load.focus()
    await page.keyboard.press('Enter')
    await expect(notice).toContainText('Deine Eingaben sind noch da.')
    await expect(notice).toBeFocused()
    await expect(load).toHaveCount(0)
    await expect(form.getByLabel('Abfahrt: Stunde')).toHaveValue('08')
    await expect(remarks).toHaveValue('Bitte zweimal klingeln.')
    expect(await findHorizontalOverflow(page)).toEqual([])

    // On a small phone there is still room to check the entries.
    const viewport = page.viewportSize()!
    for (const size of [{ width: 375, height: 553 }, { width: 640, height: 360 }]) {
      await page.setViewportSize(size)
      await remarks.scrollIntoViewIfNeeded()
      expect((await form.locator('header + div').boundingBox())!.height, `${size.width} x ${size.height}`).toBeGreaterThanOrEqual(MIN_FORM_PX)
      await expect(remarks).toBeInViewport({ ratio: 1 })
    }
    await page.setViewportSize(viewport)

    await save.click()
    await expect(form).toHaveCount(0)
    // The form saves every ride of this kind under this title.
    const saved = articleOf(await openToday(page), 'Standardfahrt')
    await expect(saved).toContainText('Abfahrt 08:30 Uhr')
    await expect(saved).toContainText('Bitte zweimal klingeln.')
  })

  // Opens a ride and changes it as somebody else, so that saving is refused.
  async function openOutdated(page: Page) {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/dashboard')
    await articleOf(await openToday(page), OWN_RIDE).getByRole('button', { name: 'Bearbeiten' }).click()
    const form = page.getByRole('dialog', { name: 'Fahrt bearbeiten' })
    await form.getByRole('textbox', { name: 'Bemerkungen' }).fill('Bitte zweimal klingeln.')
    api.changeRide(1, { tour: 'Süd' }, [])
    return form
  }

  test('a load that is not answered locks only its own form', { tag: '@F13' }, async ({ page }) => {
    const form = await openOutdated(page)
    await form.getByRole('button', { name: 'Änderungen übernehmen' }).click()
    await expect(form.getByRole('alert')).toContainText('Diese Fahrt wurde inzwischen geändert.')
    const loads = await slowDown(page, /^\/api\/v1\/rides\/1$/, 'GET')
    await form.getByRole('button', { name: 'Aktuellen Stand laden' }).click()
    await expect(form.getByRole('button', { name: 'Lädt …' })).toHaveAttribute('aria-busy', 'true')
    // What is typed now would be lost.
    await expect(form.locator('[inert]').getByLabel('Bemerkungen')).toHaveCount(1)
    await form.getByRole('button', { name: 'Abbrechen' }).click()

    await articleOf(await openToday(page), OPEN_RIDE).getByRole('button', { name: 'Bearbeiten' }).click()
    const remarks = form.getByRole('textbox', { name: 'Bemerkungen' })
    await remarks.click()
    await remarks.pressSequentially('Andere Fahrt')
    await expect(remarks).toHaveValue('Andere Fahrt')

    // The late answer is about the ride before.
    const answer = page.waitForResponse(response => new URL(response.url()).pathname === '/api/v1/rides/1')
    loads.release()
    await settled(page, answer)
    await expect(remarks).toHaveValue('Andere Fahrt')
    await expect(form.getByRole('alert')).toHaveCount(0)
    await expect(form.getByRole('button', { name: 'Änderungen übernehmen' })).not.toHaveAttribute('aria-disabled', 'true')
  })

  test('a late answer for the calendar does not hide what was just saved', { tag: '@F13' }, async ({ page }) => {
    const form = await openOutdated(page)
    // The refusal loads the calendar again. That answer is from before the own change and arrives after it.
    let release!: () => void
    const released = new Promise<void>(resolve => { release = resolve })
    await page.route(url => url.pathname === '/api/v1/rides', async route => {
      await released
      return route.fulfill({ json: buildRides() })
    }, { times: 1 })
    await form.getByRole('button', { name: 'Änderungen übernehmen' }).click()
    await form.getByRole('button', { name: 'Aktuellen Stand laden' }).click()
    await expect(form.getByRole('alert')).toContainText('Deine Eingaben sind noch da.')
    await form.getByRole('button', { name: 'Änderungen übernehmen' }).click()
    await expect(form).toHaveCount(0)

    const day = await openToday(page)
    await expect(day.getByText('Bitte zweimal klingeln.')).toBeVisible()
    const late = page.waitForResponse(response => new URL(response.url()).pathname === '/api/v1/rides')
    release()
    await settled(page, late)
    await expect(day.getByText('Bitte zweimal klingeln.')).toBeVisible()
  })

  test('a failed save is said next to the buttons', { tag: '@F13' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.route(url => url.pathname === '/api/v1/rides/1', route =>
      route.request().method() === 'PUT' ? route.abort() : route.fallback())
    await page.goto('/dashboard')
    await articleOf(await openToday(page), OWN_RIDE).getByRole('button', { name: 'Bearbeiten' }).click()
    const form = page.getByRole('dialog', { name: 'Fahrt bearbeiten' })
    await form.getByRole('textbox', { name: 'Bemerkungen' }).fill('Bitte zweimal klingeln.')
    await form.getByRole('button', { name: 'Änderungen übernehmen' }).click()
    await expect(form.getByRole('alert')).toBeInViewport({ ratio: 1 })
    await expect(form.getByRole('textbox', { name: 'Bemerkungen' })).toHaveValue('Bitte zweimal klingeln.')
  })

  test('a ride deleted by somebody else is said to be gone', { tag: '@F13' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/dashboard')
    const day = await openToday(page)
    await articleOf(day, OPEN_RIDE).getByRole('button', { name: 'Bearbeiten' }).click()
    const form = page.getByRole('dialog', { name: 'Fahrt bearbeiten' })
    await expect(form).toBeVisible()
    api.deleteRide(3)
    await form.getByRole('button', { name: 'Entwurf speichern' }).click()
    await expect(form.getByRole('alert')).toContainText('Diese Fahrt wurde inzwischen gelöscht.')
    await form.getByRole('button', { name: 'Abbrechen' }).click()

    await openToday(page)
    await expect(articleOf(day, OWN_RIDE)).toBeVisible()
    await expect(articleOf(day, OPEN_RIDE)).toHaveCount(0)

    // The button goes with its ride, the focus stays in the day.
    api.deleteRide(1)
    await articleOf(day, OWN_RIDE).getByRole('button', { name: 'Löschen' }).click()
    await expect(day.getByRole('alert')).toContainText('Diese Fahrt wurde inzwischen gelöscht.')
    await expect(articleOf(day, OWN_RIDE)).toHaveCount(0)
    await expect(day).toBeFocused()
  })

  test('deleting starts again when the ride has changed since the question', { tag: '@F13' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/dashboard')
    const day = await openToday(page)
    const passengers = buildRides()[0].teilnehmer.map(item => ({ ...item, istAbgehakt: item.id === 101 }))
    await expect(articleOf(day, OWN_RIDE)).toBeVisible()
    api.changeRide(1, { teilnehmer: passengers }, [])

    // The question is about the ride as it is now, also with a day that was opened before.
    const remove = articleOf(day, OWN_RIDE).getByRole('button', { name: 'Löschen' })
    await remove.click()
    await expect(day.getByText('Bei dieser Fahrt ist schon 1 Fahrgast abgehakt.')).toBeVisible()
    await expectMobileLayout(page)
    api.changeRide(1, { bemerkung: 'Neu' }, [])
    await day.getByRole('button', { name: 'Endgültig löschen' }).click()
    await expect(day.getByRole('alert')).toContainText('Diese Fahrt wurde inzwischen geändert.')
    await expect(day.getByText('Fahrt wirklich löschen?')).toHaveCount(0)
    await expect(remove).toBeFocused()

    await remove.click()
    await day.getByRole('button', { name: 'Endgültig löschen' }).click()
    await expect(articleOf(day, OWN_RIDE)).toHaveCount(0)
    await expect(day.getByRole('alert')).toHaveCount(0)
  })

  test('the history of a ride opens on request and follows a change', { tag: '@F13' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const requests: string[] = []
    page.on('request', request => { if (request.url().endsWith('/history')) requests.push(request.url()) })
    await page.goto('/dashboard')

    const day = await openToday(page)
    const own = articleOf(day, OWN_RIDE)
    await expect(own.getByRole('button', { name: 'Verlauf anzeigen' })).toBeVisible()
    await expect(own).not.toContainText('Zuletzt geändert')

    api.changeRide(1, { startzeit: `${today()}T08:30:00` }, [{ feld: 'Abfahrt', alt: '08:45', neu: '08:30', fahrgast: null }])
    await page.reload()
    await openToday(page)
    await expect(own).toContainText(new RegExp(`Zuletzt geändert am \\d{2}\\.\\d{2}\\.\\d{4} um \\d{2}:\\d{2} Uhr von ${colleague}`))
    expect(requests).toEqual([])

    await own.getByRole('button', { name: 'Verlauf anzeigen' }).click()
    await expect(own.getByRole('button', { name: 'Verlauf ausblenden' })).toHaveAttribute('aria-expanded', 'true')
    await expect(own).toContainText('Abfahrt: 08:30 (vorher 08:45)')
    await expect(own.getByText(/^(Geändert|Angelegt) am/)).toHaveText([/^Geändert/, /^Angelegt/])
    await expect(own).not.toContainText('Aufbewahrungsfrist')
    await expectMobileLayout(page)

    // The question whether to delete loads the ride again. The open history does not stay behind.
    api.changeRide(1, { tour: 'Süd' }, [{ feld: 'Fahrzeugtour', alt: 'Nord', neu: 'Süd', fahrgast: null }])
    await own.getByRole('button', { name: 'Löschen' }).click()
    await day.getByRole('button', { name: 'Abbrechen' }).click()
    await expect(own).toContainText('Fahrzeugtour: Süd (vorher Nord)')
  })

  test('a driver sees neither the last change nor the history', { tag: '@F13' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    api.changeRide(1, {}, [{ feld: 'Telefon', alt: null, neu: null, fahrgast: 'Anna Testperson' }])
    await page.goto('/dashboard')
    const day = await openToday(page)
    await expect(articleOf(day, OWN_RIDE)).toBeVisible()
    await expect(day.getByText('Zuletzt geändert')).toHaveCount(0)
    await expect(day.getByRole('button', { name: 'Verlauf anzeigen' })).toHaveCount(0)
  })

  // Only the remark is another one: the driver ticks off the same person.
  test('a tick goes through although the ride has changed meanwhile', { tag: '@F13' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    await page.goto('/dashboard')
    const day = await openToday(page)
    await day.getByRole('button', { name: `Fahrgäste anzeigen: ${OWN_RIDE}` }).click()
    const anna = day.getByRole('checkbox', { name: 'Anna Testperson' })
    api.changeRide(1, { bemerkung: 'Neue Bemerkung' }, [])
    await anna.click()
    await expect(anna).toBeChecked()
    await expect(day.getByText('Neue Bemerkung')).toBeVisible()
    await expect(day.getByRole('alert')).toHaveCount(0)
  })
})

test.describe('F15 slow network and details', () => {
  test('a tick that is being saved locks only itself and keeps the focus', { tag: '@F15' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    const ticks = await slowDown(page, /^\/api\/v1\/participants\/\d+\/completion$/, 'PATCH')
    await page.goto('/dashboard')

    const dialog = await openToday(page)
    await dialog.getByRole('button', { name: `Fahrgäste anzeigen: ${OWN_RIDE}` }).click()
    const passengers = dialog.getByRole('list', { name: `Fahrgäste: ${OWN_RIDE}` })
    const anna = passengers.getByRole('checkbox', { name: 'Anna Testperson' })
    const bernd = passengers.getByRole('checkbox', { name: 'Bernd Beispielmann-Mustermann' })

    await anna.click()
    await expect(anna).toHaveAttribute('aria-disabled', 'true')
    await expect(anna).toBeFocused()
    // The next passenger can be ticked while the first answer is still on its way.
    await bernd.click()
    await expect.poll(() => ticks.requests.length).toBe(2)
    ticks.release()
    await expect(anna).toBeChecked()
    await expect(bernd).toBeChecked()
  })

  // Each tick loads the rides again. An older answer that arrives last must not take back a newer tick.
  test('a late older answer does not take back a newer tick', { tag: '@F15' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    let held: (() => void) | null = null
    let ticked = false
    await page.route(url => url.pathname === '/api/v1/rides', async route => {
      if (!ticked || held) return route.fallback()
      // The first answer after the first tick: as it is now, but delivered last.
      const body = JSON.stringify(buildRides().map(entry => entry.id === 1
        ? { ...entry, teilnehmer: entry.teilnehmer.map(item => ({ ...item, istAbgehakt: item.id === 101 })) }
        : entry))
      await new Promise<void>(resolve => { held = resolve })
      return route.fulfill({ contentType: 'application/json', body })
    })
    await page.goto('/dashboard')

    const dialog = await openToday(page)
    await dialog.getByRole('button', { name: `Fahrgäste anzeigen: ${OWN_RIDE}` }).click()
    const anna = dialog.getByRole('checkbox', { name: 'Anna Testperson' })
    const bernd = dialog.getByRole('checkbox', { name: 'Bernd Beispielmann-Mustermann' })
    ticked = true
    await anna.click()
    await expect.poll(() => held !== null).toBe(true)
    await bernd.click()
    await expect(bernd).toBeChecked()

    const late = page.waitForResponse(response => new URL(response.url()).pathname === '/api/v1/rides')
    held!()
    await settled(page, late)
    await expect(anna).not.toHaveAttribute('aria-disabled', 'true')
    await expect(anna).toBeChecked()
    await expect(bernd).toBeChecked()
  })

  test('typing on right after saving the profile keeps what was typed', { tag: '@F15' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    let saved = false
    let reload!: () => void
    const reloadAllowed = new Promise<void>(resolve => { reload = resolve })
    await page.route(url => url.pathname === `/api/v1/users/${driver.id}`, route => {
      saved = true
      return route.fallback()
    })
    await page.route(url => url.pathname === '/api/v1/users/me', async route => {
      if (saved) await reloadAllowed
      return route.fallback()
    })
    await page.goto('/profil')
    await expect(page.getByLabel('E-Mail-Adresse')).toHaveValue(driver.email)

    await page.getByRole('textbox', { name: 'Ort', exact: true }).fill('Neustadt')
    await page.getByRole('button', { name: 'Speichern', exact: true }).click()
    await expect(page.getByRole('status').filter({ hasText: 'Profil wurde gespeichert.' })).toBeVisible()
    const street = page.getByRole('textbox', { name: 'Straße', exact: true })
    await street.fill('Neuer Weg 2')

    const reloaded = page.waitForResponse(response => new URL(response.url()).pathname === '/api/v1/users/me')
    reload()
    await settled(page, reloaded)
    await expect(street).toHaveValue('Neuer Weg 2')
    await expect(page.getByRole('textbox', { name: 'Ort', exact: true })).toHaveValue('Neustadt')
  })

  // The administration ticks a passenger and changes the initiative before that has been saved, or before the rides
  // have been loaded again.
  for (const slow of ['saving', 'loading'] as const) {
    test(`slow ${slow} does not bring back the rides of another initiative`, { tag: '@F15' }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true, role: 'disponent' })
      await page.route(url => url.pathname === '/api/v1/users/me', route =>
        route.fulfill({ json: { ...driver, activeRole: 'admin', roles: ['admin'] } }))
      await page.route(url => url.pathname === '/api/v1/admin/initiatives', route =>
        route.fulfill({ json: [{ id: 1, name: 'Testinitiative' }, { id: 2, name: 'Zweite Initiative' }] }))
      let held: (() => void) | null = null
      let ticked = false
      const hold = () => new Promise<void>(resolve => { held = resolve })
      await page.route(url => url.pathname.endsWith('/completion'), async route => {
        if (slow === 'saving') await hold()
        return route.fallback()
      })
      await page.route(url => url.pathname === '/api/v1/rides', async route => {
        if (new URL(route.request().url()).searchParams.get('initiativeId') === '2') {
          return route.fulfill({ json: [ride(90, today(), '10:00', { titel: 'Fahrt der zweiten Initiative' })] })
        }
        if (slow === 'loading' && ticked) await hold()
        return route.fulfill({ json: buildRides() })
      })
      await page.goto('/dashboard')

      const day = await openToday(page)
      await day.getByRole('button', { name: 'Fahrer', exact: true }).click()
      await day.getByRole('button', { name: `Fahrgäste anzeigen: ${OWN_RIDE}` }).click()
      ticked = true
      await day.getByRole('checkbox', { name: 'Anna Testperson' }).click()
      await expect.poll(() => held !== null).toBe(true)
      await page.keyboard.press('Escape')
      await page.getByRole('combobox').first().selectOption({ label: 'Zweite Initiative' })
      const other = (await openToday(page)).getByRole('heading', { name: 'Fahrt der zweiten Initiative' })
      await expect(other).toBeVisible()

      const late = page.waitForResponse(response => slow === 'saving'
        ? response.url().includes('/completion')
        : response.url().includes('/api/v1/rides?initiativeId=1'))
      held!()
      await settled(page, late)
      await expect(other).toBeVisible()
    })
  }

  // While the profile is being saved and loaded again, what is typed stays, and a page opened in between takes over
  // the saved values instead of writing the old ones back with the next save.
  test('typing while the profile is saved and coming back keep every change', { tag: '@F15' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    const saves = await slowDown(page, new RegExp(`^/api/v1/users/${driver.id}$`), 'PUT')
    let saved = false
    let reload!: () => void
    const reloadAllowed = new Promise<void>(resolve => { reload = resolve })
    await page.route(url => url.pathname === '/api/v1/users/me', async route => {
      if (saved) await reloadAllowed
      return route.fallback()
    })
    const city = page.getByRole('textbox', { name: 'Ort', exact: true })
    const street = page.getByRole('textbox', { name: 'Straße', exact: true })
    const go = (path: string) => page.evaluate(target => {
      history.pushState({}, '', target)
      dispatchEvent(new PopStateEvent('popstate'))
    }, path)
    await page.goto('/profil')
    await expect(page.getByLabel('E-Mail-Adresse')).toHaveValue(driver.email)

    await city.fill('Neustadt')
    await page.getByRole('button', { name: 'Speichern', exact: true }).click()
    await expect.poll(() => saves.requests.length).toBe(1)
    await street.fill('Neuer Weg 2')
    saved = true
    saves.release()
    await expect(page.getByRole('status').filter({ hasText: 'Profil wurde gespeichert.' })).toBeVisible()
    await expect(street).toHaveValue('Neuer Weg 2')
    await expect(city).toHaveValue('Neustadt')

    await go('/dashboard')
    await expect(page.getByRole('button', { name: 'Tag', exact: true })).toBeVisible()
    await go('/profil')
    await expect(page.getByLabel('E-Mail-Adresse')).toHaveValue(driver.email)
    reload()
    await expect(city).toHaveValue('Neustadt')
  })

  // Saved twice in a row: the reload of the first save arrives last and must not bring the first text back.
  test('a late reload of the profile does not take back a newer save', { tag: '@F15' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    const reloads: Array<() => void> = []
    let saved = ''
    await page.route(url => url.pathname === '/api/v1/users/me', async route => {
      if (!saved) return route.fallback()
      const json = { ...driver, ort: saved }
      await new Promise<void>(resolve => reloads.push(resolve))
      return route.fulfill({ json })
    })
    await page.goto('/profil')
    await expect(page.getByLabel('E-Mail-Adresse')).toHaveValue(driver.email)

    const city = page.getByRole('textbox', { name: 'Ort', exact: true })
    for (const [index, text] of ['Neustadt', 'Altstadt'].entries()) {
      await city.fill(text)
      saved = text
      await page.getByRole('button', { name: 'Speichern', exact: true }).click()
      await expect.poll(() => reloads.length).toBe(index + 1)
    }
    const late = page.waitForResponse(response => new URL(response.url()).pathname === '/api/v1/users/me')
    reloads[0]()
    await settled(page, late)
    await expect(city).toHaveValue('Altstadt')
    reloads[1]()
  })

  // The server sends the two dates as midnight without a time zone. Saving something else must not move them.
  for (const own of [true, false]) {
    test(`saving ${own ? 'the own profile' : 'the profile of a user'} keeps the dates of the G25`, { tag: '@F15' }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true, role: own ? 'fahrer' : 'disponent' })
      const user = { ...driver, letzteG25: '2026-11-05T00:00:00', naechsteG25: '2029-11-05T00:00:00' }
      let sent: { letzteG25?: string; naechsteG25?: string } = {}
      await page.route(url => url.pathname === '/api/v1/users/me', route =>
        route.fulfill({ json: own ? user : { ...user, activeRole: 'admin', roles: ['admin'] } }))
      await page.route(url => url.pathname === `/api/v1/users/${driver.id}`, route => {
        if (route.request().method() === 'PUT') sent = route.request().postDataJSON()
        return route.fulfill({ json: user })
      })
      await page.route(url => url.pathname === '/api/v1/admin/initiatives', route => route.fulfill({ json: [{ id: 1, name: 'Testinitiative' }] }))
      await page.goto(own ? '/profil' : `/users/${driver.id}/profile`)
      if (!own) await page.getByRole('button', { name: 'Profil bearbeiten' }).click()

      await expect(page.locator('input[type="date"]').first()).toHaveValue('2026-11-05')
      await page.getByRole('button', { name: /speichern/i }).first().click()
      await expect.poll(() => [sent.letzteG25, sent.naechsteG25]).toEqual(['2026-11-05', '2029-11-05'])
    })
  }

  // Signed out while the profile is still loading: the late answer does not replace who signed in since.
  test('a late answer of an earlier session does not change who is signed in', { tag: '@F15' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    const earlier = { ...driver, id: 4, email: 'vorher@example.test' }
    const reloads: Array<() => void> = []
    let saved = false
    await page.route(url => url.pathname === '/api/v1/users/me', async route => {
      if (saved) await new Promise<void>(resolve => reloads.push(resolve))
      return route.fulfill({ json: earlier })
    })
    await page.route(url => url.pathname === `/api/v1/users/${earlier.id}`, route => route.fulfill({ json: earlier }))
    await page.goto('/profil')
    await expect(page.getByLabel('E-Mail-Adresse')).toHaveValue(earlier.email)

    saved = true
    await page.getByRole('button', { name: 'Speichern', exact: true }).click()
    await expect.poll(() => reloads.length).toBe(1)
    await page.getByRole('button', { name: 'Navigation öffnen' }).click()
    await page.getByRole('button', { name: 'Abmelden' }).click()
    await page.getByLabel('E-Mail-Adresse').fill(driver.email)
    await page.getByLabel('Passwort', { exact: true }).fill(password)
    await page.getByRole('button', { name: 'Login', exact: true }).click()
    await expect(page.getByRole('button', { name: 'Tag', exact: true })).toBeVisible()
    await page.evaluate(() => {
      history.pushState({}, '', '/profil')
      dispatchEvent(new PopStateEvent('popstate'))
    })
    await expect(page.getByLabel('E-Mail-Adresse')).toHaveValue(driver.email)

    const late = page.waitForResponse(response => new URL(response.url()).pathname === '/api/v1/users/me')
    reloads[0]()
    await settled(page, late)
    await expect(page.getByLabel('E-Mail-Adresse')).toHaveValue(driver.email)
  })

  // From its second day on, a rental fills the day from midnight. It comes first, and the day view still opens
  // shortly before the first ride of the day itself.
  test('a rental over several days keeps the order and the start of the day', { tag: '@F15' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    const date = today()
    const rental = 'Vermietung an den Sportverein'
    const early = 'Frühe Fahrt zum Bahnhof'
    const rides = [
      ...buildRides(date),
      ride(20, isoDay(-1), '08:00', {
        titel: rental,
        fahrttyp: 'Vermietung',
        datumBis: `${isoDay(1)}T00:00:00`,
        endzeit: `${isoDay(1)}T18:00:00`,
        geplantesEnde: `${isoDay(1)}T18:00:00`,
      }),
      ride(21, date, '07:00', { titel: early }),
    ]
    await page.route(url => url.pathname === '/api/v1/rides', route =>
      route.request().method() === 'GET' ? route.fulfill({ json: rides }) : route.fallback())
    await page.goto('/dashboard')

    const day = await openToday(page)
    const titles = day.getByRole('article').getByRole('heading')
    await expect(titles.nth(0)).toHaveText(rental)
    await expect(titles.nth(1)).toHaveText(early)
    await page.keyboard.press('Escape')

    await page.getByRole('button', { name: 'Tag', exact: true }).click()
    const timeline = page.locator('[class~="max-h-[70vh]"]')
    await expect(timeline.getByText(early).first()).toBeVisible()
    // 48 px an hour, half an hour before seven.
    await expect.poll(() => timeline.evaluate(element => element.scrollTop)).toBe(6.5 * 48)
  })

  test('a rental that ends in the morning is in sight when the day has no other ride', { tag: '@F15' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    const date = today()
    const rental = 'Vermietung bis zum frühen Morgen'
    await page.route(url => url.pathname === '/api/v1/rides', route => route.fulfill({ json: [
      ride(20, isoDay(-1), '08:00', {
        titel: rental,
        fahrttyp: 'Vermietung',
        datumBis: `${date}T00:00:00`,
        endzeit: `${date}T06:30:00`,
        geplantesEnde: `${date}T06:30:00`,
      }),
    ] }))
    await page.goto('/dashboard')

    await page.getByRole('button', { name: 'Tag', exact: true }).click()
    const timeline = page.locator('[class~="max-h-[70vh]"]')
    await expect(timeline.getByText(rental).first()).toBeVisible()
    await expect.poll(() => timeline.evaluate(element => element.scrollTop)).toBe(0)
  })

  test('the boxes of the ride form are dark in the dark design', { tag: '@F15' }, async ({ page }) => {
    await page.addInitScript(() => localStorage.setItem('buergerbus-theme-preference', 'dark'))
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/dashboard')

    const day = await openToday(page)
    await day.getByRole('button', { name: 'Neue Fahrt erstellen' }).click()
    const form = page.getByRole('dialog', { name: 'Neue Fahrt erstellen' })
    await expect(form.getByText('Wiederholung', { exact: true })).toBeVisible()
    const backgrounds = await form.evaluate(element =>
      [...element.querySelectorAll('[class~="bg-slate-50/50"], [class~="bg-slate-50/60"]')]
        .map(box => getComputedStyle(box).backgroundColor))
    expect(backgrounds.length).toBeGreaterThan(0)
    expect(new Set(backgrounds)).toEqual(new Set(['rgb(43, 45, 49)']))
  })
})

test.describe('F04 absences', () => {
  // As the page writes a day, "Di., 12.01.2027".
  const shown = (isoDate: string) => {
    const [year, month, day] = isoDate.split('-').map(Number)
    return new Intl.DateTimeFormat('de-DE', { weekday: 'short', day: '2-digit', month: '2-digit', year: 'numeric' }).format(new Date(year, month - 1, day))
  }

  test('a driver enters, changes and deletes an absence in the own profile', { tag: '@F04' }, async ({ page }) => {
    const [first, last, later] = [dayFromToday(3), dayFromToday(5), dayFromToday(8)]
    api = await mockApi(page, { signedIn: true })
    await page.goto('/profil')
    const section = page.getByRole('region', { name: 'Abwesenheiten' })
    await expect(section).toContainText('Es ist keine Abwesenheit eingetragen.')

    const add = section.getByRole('button', { name: 'Abwesenheit eintragen' })
    await add.click()
    await expect(section.getByLabel('Art')).toBeFocused()
    await section.getByRole('button', { name: 'Abwesenheit speichern' }).click()
    await expect(section.getByRole('alert')).toHaveText('Bitte wähle eine Art aus.')
    await section.getByLabel('Art').selectOption('Urlaub')
    await section.getByLabel('Datum von').fill(first)
    // The last day follows the first one.
    await expect(section.getByLabel('Datum bis')).toHaveValue(first)
    await section.getByLabel('Datum bis').fill(last)
    await expectMobileLayout(page)
    await section.getByRole('button', { name: 'Abwesenheit speichern' }).click()

    await expect(section.getByRole('status')).toHaveText('Die Abwesenheit wurde eingetragen.')
    await expect(add).toBeFocused()
    expect(api.absences).toEqual([{ id: 900, fahrerId: 7, von: `${first}T00:00:00`, bis: `${dayFromToday(6)}T00:00:00`, art: 'Urlaub' }])
    const entry = section.getByRole('listitem')
    await expect(entry).toContainText(`${shown(first)} bis ${shown(last)}`)
    await expectMobileLayout(page)

    await entry.getByRole('button', { name: /^Bearbeiten/ }).click()
    await expect(section.getByLabel('Datum bis')).toHaveValue(last)
    await section.getByLabel('Datum bis').fill(later)
    await section.getByLabel('Uhrzeit bis (optional): Stunde').selectOption('12')
    await section.getByRole('button', { name: 'Abwesenheit speichern' }).click()
    await expect(entry).toContainText(`${shown(first)} bis ${shown(later)}, 12:00 Uhr`)

    // A time can be added and taken away again, each on its own.
    await entry.getByRole('button', { name: /^Bearbeiten/ }).click()
    await expect(section.getByLabel('Uhrzeit bis (optional): Stunde')).toHaveValue('12')
    await section.getByLabel('Uhrzeit bis (optional): Stunde').selectOption('')
    await section.getByLabel('Uhrzeit von (optional): Stunde').selectOption('09')
    await section.getByRole('button', { name: 'Abwesenheit speichern' }).click()
    await expect(entry).toContainText(`${shown(first)}, 09:00 Uhr bis ${shown(later)}`)

    await entry.getByRole('button', { name: /^Löschen/ }).click()
    await page.getByRole('dialog', { name: 'Abwesenheit löschen?' }).getByRole('button', { name: 'Löschen' }).click()
    await expect(section.getByRole('status')).toHaveText('Die Abwesenheit wurde gelöscht.')
    await expect(section).toContainText('Es ist keine Abwesenheit eingetragen.')
    await expect(add).toBeFocused()
    expect(api.absences).toEqual([])
  })

  test('a refused absence keeps the entries and shows what is in the way', { tag: '@F04' }, async ({ page }) => {
    const day = dayFromToday(3)
    api = await mockApi(page, { signedIn: true })
    await page.goto('/profil')
    const section = page.getByRole('region', { name: 'Abwesenheiten' })
    await expect(section).toContainText('Es ist keine Abwesenheit eingetragen.')
    // The disposition enters the same day meanwhile.
    api.absences = [{ id: 1, fahrerId: 7, von: `${day}T00:00:00`, bis: `${dayFromToday(4)}T00:00:00`, art: 'Fortbildung' }]

    await section.getByRole('button', { name: 'Abwesenheit eintragen' }).click()
    await section.getByLabel('Art').selectOption('Krank')
    await section.getByLabel('Datum von').fill(day)
    await section.getByRole('button', { name: 'Abwesenheit speichern' }).click()

    await expect(section.getByRole('alert')).toHaveText('In dieser Zeit ist schon eine Abwesenheit eingetragen.')
    await expect(section.getByLabel('Art')).toHaveValue('Krank')
    await expect(section.getByRole('listitem')).toContainText('Fortbildung')
  })

  test('the disposition enters an absence of a driver', { tag: '@F04' }, async ({ page }) => {
    const [first, last] = [dayFromToday(-1), dayFromToday(2)]
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/fahrerinfos')
    const open = page.getByRole('button', { name: 'Abwesenheiten', exact: true })
    // Neither a duty time nor an absence.
    await expect(page.getByText('Keine eingetragen').filter({ visible: true })).toHaveCount(2)
    await expect(open).toBeDisabled()
    await page.getByRole('checkbox', { name: 'Erika Beispiel auswählen' }).check()
    await open.click()

    const dialog = page.getByRole('dialog', { name: 'Abwesenheiten von Erika Beispiel' })
    await dialog.getByRole('button', { name: 'Abwesenheit eintragen' }).click()
    await dialog.getByLabel('Art').selectOption('Krank')
    // It has started already.
    await dialog.getByLabel('Datum von').fill(first)
    await dialog.getByLabel('Datum bis').fill(last)
    await expectMobileLayout(page)
    // A key pressed by mistake does not throw away the entries.
    await page.keyboard.press('Escape')
    await dialog.getByRole('button', { name: 'Abwesenheit speichern' }).click()
    await expect(dialog.getByRole('listitem')).toContainText('Zurzeit')
    await expectMobileLayout(page)

    await dialog.getByRole('button', { name: 'Dialog schließen' }).click()
    await expect(open).toBeFocused()
    const summary = page.getByText(`${shown(first)} bis ${shown(last)}`).filter({ visible: true })
    await expect(summary).toBeVisible()
    await expectMobileLayout(page)
  })

  test('the disposition changes the contact data and the remark of a driver', { tag: '@F04' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/fahrerinfos')
    // As with the passengers: tick somebody, then use a button below the list.
    const open = page.getByRole('button', { name: 'Bearbeiten', exact: true })
    const selection = page.getByRole('checkbox', { name: 'Erika Beispiel auswählen' })
    await expect(selection).toBeVisible()
    await expect(open).toBeDisabled()
    await selection.check()
    await expect(open).toBeEnabled()
    // Whoever the search hides is not edited by mistake.
    await page.getByPlaceholder(/^Suche/).fill('niemand')
    await expect(open).toBeDisabled()
    await page.getByPlaceholder(/^Suche/).fill('')
    await expect(selection).toBeChecked()
    await expectMobileLayout(page)
    await open.click()

    const dialog = page.getByRole('dialog', { name: 'Profil von Erika Beispiel bearbeiten' })
    await expect(dialog.getByLabel('Straße und Hausnummer')).toHaveValue(driver.strasse)
    await expect(dialog.getByText(driver.email)).toBeVisible()
    await expectMobileLayout(page)
    const phone = dialog.getByLabel('Telefonnummer')
    await phone.fill('0987 654321 abends')
    await dialog.getByLabel('Ort').fill('Neustadt')
    await dialog.getByLabel('Bemerkung').fill('Nur dienstags')
    // A key pressed by mistake does not throw away the entries.
    await page.keyboard.press('Escape')
    await dialog.getByRole('button', { name: 'Speichern', exact: true }).click()
    await expect(dialog.getByRole('alert')).toContainText('Die Telefonnummer darf nur Ziffern')
    await expect(dialog.getByLabel('Ort')).toHaveValue('Neustadt')
    await expectMobileLayout(page)

    const sent = page.waitForRequest(request => request.method() === 'PUT')
    await phone.fill('0987 654321')
    await dialog.getByRole('button', { name: 'Speichern', exact: true }).click()
    // Nothing else, so that the disposition cannot change the account by mistake.
    expect((await sent).postDataJSON()).toEqual({
      telefonnummer: '0987 654321', strasse: driver.strasse, postleitzahl: driver.postleitzahl, ort: 'Neustadt', bemerkung: 'Nur dienstags',
    })
    await expect(dialog).toHaveCount(0)
    await expect(open).toBeFocused()
    await expect(page.getByRole('status').filter({ hasText: 'Die Angaben zu Erika Beispiel wurden gespeichert.' })).toBeVisible()
    await expect(page.getByRole('link', { name: '0987 654321' })).toBeVisible()
    await expect(page.getByText('Nur dienstags').filter({ visible: true })).toBeVisible()
    await expectMobileLayout(page)

    // It is the own account here, so the own profile must not write the old data back later.
    await page.evaluate(() => {
      history.pushState({}, '', '/profil')
      dispatchEvent(new PopStateEvent('popstate'))
    })
    await expect(page.getByRole('textbox', { name: 'Ort', exact: true })).toHaveValue('Neustadt')
  })

  test('only one driver is selected for editing', { tag: '@F04' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    api.drivers.push(...furtherDrivers)
    await page.goto('/fahrerinfos')
    const [erika, max] = ['Erika Beispiel', 'Max Albrecht'].map(name => page.getByRole('checkbox', { name: `${name} auswählen` }))
    const open = page.getByRole('button', { name: 'Bearbeiten', exact: true })

    await erika.check()
    await max.check()
    await expect(erika).not.toBeChecked()
    await max.uncheck()
    await expect(open).toBeDisabled()
    await max.check()
    await page.route(url => url.pathname === '/api/v1/users/4', route => route.fulfill({ json: driver }))
    await open.click()
    await expect(page.getByRole('dialog', { name: 'Profil von Max Albrecht bearbeiten' }).getByLabel('Ort')).toBeVisible()
  })

  test('the list of the drivers is filtered and sorted and shows inactive ones', { tag: '@F04' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    api.drivers.push(...furtherDrivers)
    api.absences = [{ id: 1, fahrerId: 7, von: `${today()}T00:00:00`, bis: `${dayFromToday(2)}T00:00:00`, art: 'Urlaub' }]
    await page.goto('/fahrerinfos')
    const [erika, max, ina] = ['Erika Beispiel', 'Max Albrecht', 'Ina Zander'].map(name => `${name} auswählen`)
    const expectList = async (...names: string[]) =>
      expect.poll(() => page.getByRole('checkbox').evaluateAll(boxes => boxes.map(box => box.getAttribute('aria-label')))).toEqual(names)

    await expectList(max, erika, ina)
    await expect(page.getByText('3 von 3 angezeigt')).toBeVisible()
    await expect(page.getByText('Inaktiv', { exact: true }).filter({ visible: true })).toHaveCount(1)
    await expect(page.getByRole('checkbox', { name: ina })).toBeDisabled()
    await expect(page.getByText('Inaktive Fahrer lassen sich hier nur ansehen.')).toBeVisible()
    await expectMobileLayout(page)

    await page.getByPlaceholder(/^Suche/).fill('albrecht')
    await expectList(max)
    await page.getByPlaceholder(/^Suche/).fill('')
    await page.getByRole('combobox', { name: 'Status' }).selectOption('Inaktiv')
    await expectList(ina)
    await page.getByRole('combobox', { name: 'Status' }).selectOption('Aktiv')
    await expectList(max, erika)
    await page.getByRole('combobox', { name: 'Status' }).selectOption('Alle')

    const availability = page.getByRole('combobox', { name: 'Verfügbarkeit' })
    await availability.selectOption('Abwesend')
    await expectList(erika)
    await expect(page.getByText(`Abwesend am ${shown(today())}. 1 von 3 angezeigt`)).toBeVisible()
    await expectMobileLayout(page)
    await page.getByLabel('Verfügbarkeit am').fill(dayFromToday(2))
    await expectList()
    await expect(page.getByText('Keine passenden Fahrer gefunden.')).toBeVisible()
    await availability.selectOption('Verfügbar')
    await expectList(max, erika)
    await availability.selectOption('Alle')

    // Max drives from Monday to Friday between 8 and 12.
    await expect(page.getByText('Mo. bis Fr. 08:00–12:00 Uhr').filter({ visible: true })).toHaveCount(1)
    const dutyTime = page.getByRole('combobox', { name: 'Dienstzeit', exact: true })
    await dutyTime.selectOption('Freitag')
    await expectList(max)
    await page.getByLabel('Dienstzeit um: Stunde').selectOption('11')
    await expectList(max)
    await expectMobileLayout(page)
    await page.getByLabel('Dienstzeit um: Stunde').selectOption('12')
    await expectList()
    await dutyTime.selectOption('Keine eingetragen')
    await expectList(erika, ina)
    await dutyTime.selectOption('Alle')

    await page.getByRole('combobox', { name: 'Fahrer seit' }).selectOption('Unter 1 Jahr')
    await expectList(max)
    await page.getByRole('combobox', { name: 'Fahrer seit' }).selectOption('Alle')
    const order = page.getByRole('combobox', { name: 'Sortieren nach' })
    await order.selectOption('Am längsten Fahrer zuerst')
    await expectList(ina, erika, max)
    await order.selectOption('Nächste Abwesenheit zuerst')
    await expectList(erika, max, ina)
    await order.selectOption('Nachname Z-A')
    await expectList(ina, erika, max)
    await order.selectOption('Früheste Dienstzeit zuerst')
    await expectList(max, erika, ina)
  })

  test('an absence that hides its driver in the filtered list leaves the dialog open', { tag: '@F04' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/fahrerinfos')
    await page.getByRole('combobox', { name: 'Verfügbarkeit' }).selectOption('Verfügbar')
    await page.getByRole('checkbox', { name: 'Erika Beispiel auswählen' }).check()
    const open = page.getByRole('button', { name: 'Abwesenheiten', exact: true })
    await open.click()

    const dialog = page.getByRole('dialog', { name: 'Abwesenheiten von Erika Beispiel' })
    await dialog.getByRole('button', { name: 'Abwesenheit eintragen' }).click()
    await dialog.getByLabel('Art').selectOption('Urlaub')
    await dialog.getByLabel('Datum von').fill(today())
    await dialog.getByLabel('Datum bis').fill(today())
    await dialog.getByRole('button', { name: 'Abwesenheit speichern' }).click()
    await expect(page.getByText('0 von 1 angezeigt')).toBeAttached()
    await expect(dialog.getByRole('listitem')).toContainText('Urlaub')

    await dialog.getByRole('button', { name: 'Dialog schließen' }).click()
    await expect(page.getByText('Keine passenden Fahrer gefunden.')).toBeVisible()
    await expect(open).toBeDisabled()
  })

  test('a driver enters and deletes duty times in the own profile', { tag: '@F04' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    await page.goto('/profil')
    const section = page.getByRole('region', { name: 'Dienstzeiten' })
    await expect(section).toContainText('Es ist keine Dienstzeit eingetragen.')
    await expect(section).toContainText('Fahrten außerhalb davon sind weiterhin möglich.')

    const add = section.getByRole('button', { name: 'Dienstzeit eintragen' })
    const save = section.getByRole('button', { name: 'Dienstzeit speichern' })
    await add.click()
    await expect(section.getByRole('button', { name: 'Montag' })).toBeFocused()
    await save.click()
    await expect(section.getByRole('alert')).toHaveText('Bitte wähle mindestens einen Wochentag aus.')
    for (const day of ['Donnerstag', 'Dienstag', 'Montag', 'Montag']) await section.getByRole('button', { name: day }).click()
    await expect(section.getByRole('button', { pressed: true })).toHaveText(['Dienstag', 'Donnerstag'])
    await section.getByLabel('Uhrzeit von: Stunde').selectOption('08')
    await section.getByLabel('Uhrzeit bis: Stunde').selectOption('12')
    await section.getByLabel('Uhrzeit bis: Minute').selectOption('30')
    await expectMobileLayout(page)
    await save.click()

    await expect(section.getByRole('status')).toHaveText('Die Dienstzeit wurde eingetragen.')
    await expect(add).toBeFocused()
    const entries = section.getByRole('listitem')
    await expect(entries).toContainText(['Dienstag, 08:00 bis 12:30 Uhr', 'Donnerstag, 08:00 bis 12:30 Uhr'])
    await expectMobileLayout(page)

    // The refused entry stays in the form, to be corrected.
    await add.click()
    await section.getByRole('button', { name: 'Dienstag' }).click()
    await section.getByLabel('Uhrzeit von: Stunde').selectOption('12')
    await section.getByLabel('Uhrzeit bis: Stunde').selectOption('14')
    await save.click()
    await expect(section.getByRole('alert')).toHaveText('Zu dieser Zeit ist schon eine Dienstzeit eingetragen.')
    await section.getByLabel('Uhrzeit von: Minute').selectOption('30')
    await save.click()
    await expect(entries).toHaveCount(3)

    await section.getByRole('button', { name: 'Löschen: Dienstag, 08:00 bis 12:30 Uhr' }).click()
    await page.getByRole('dialog', { name: 'Dienstzeit löschen?' }).getByRole('button', { name: 'Löschen' }).click()
    await expect(section.getByRole('status')).toHaveText('Die Dienstzeit wurde gelöscht.')
    await expect(entries).toContainText(['Dienstag, 12:30 bis 14:00 Uhr', 'Donnerstag, 08:00 bis 12:30 Uhr'])
    await expect(add).toBeFocused()
  })

  test('the disposition enters a duty time of a driver', { tag: '@F04' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/fahrerinfos')
    await page.getByRole('combobox', { name: 'Dienstzeit', exact: true }).selectOption('Keine eingetragen')
    const open = page.getByRole('button', { name: 'Dienstzeiten', exact: true })
    await expect(open).toBeDisabled()
    await page.getByRole('checkbox', { name: 'Erika Beispiel auswählen' }).check()
    await open.click()

    const dialog = page.getByRole('dialog', { name: 'Dienstzeiten von Erika Beispiel' })
    await dialog.getByRole('button', { name: 'Dienstzeit eintragen' }).click()
    for (const day of ['Samstag', 'Sonntag']) await dialog.getByRole('button', { name: day }).click()
    await dialog.getByLabel('Uhrzeit von: Stunde').selectOption('09')
    await dialog.getByLabel('Uhrzeit bis: Stunde').selectOption('17')
    await expectMobileLayout(page)
    await dialog.getByRole('button', { name: 'Dienstzeit speichern' }).click()
    await expect(dialog.getByRole('listitem')).toContainText(['Samstag, 09:00 bis 17:00 Uhr', 'Sonntag, 09:00 bis 17:00 Uhr'])
    await expectMobileLayout(page)

    // The filter hides the driver now, but the dialog stayed.
    await dialog.getByRole('button', { name: 'Dialog schließen' }).click()
    await expect(page.getByText('0 von 1 angezeigt')).toBeVisible()
    await expect(open).toBeDisabled()
    await page.getByRole('combobox', { name: 'Dienstzeit', exact: true }).selectOption('Sonntag')
    await expect(page.getByText('Sa., So. 09:00–17:00 Uhr').filter({ visible: true })).toBeVisible()
    await expectMobileLayout(page)
  })

  test('the profile of a driver that cannot be loaded cannot be saved either', { tag: '@F04' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.route(url => url.pathname === `/api/v1/users/${driver.id}`, route => route.fulfill({ status: 500 }))
    await page.goto('/fahrerinfos')
    await page.getByRole('checkbox', { name: 'Erika Beispiel auswählen' }).check()
    await page.getByRole('button', { name: 'Bearbeiten', exact: true }).click()

    const dialog = page.getByRole('dialog', { name: 'Profil von Erika Beispiel bearbeiten' })
    await expect(dialog.getByRole('alert')).toContainText('Profil konnte nicht geladen werden.')
    await expect(dialog.getByRole('button', { name: 'Speichern' })).toHaveCount(0)
    await expectMobileLayout(page)
  })

  test('the form of a ride marks a driver who is absent at that time', { tag: '@F04' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    api.absences = [{ id: 1, fahrerId: 7, von: `${today()}T10:00:00`, bis: `${today()}T12:00:00`, art: 'Fortbildung' }]
    await page.goto('/dashboard')
    const day = await openToday(page)
    await day.getByRole('button', { name: 'Neue Fahrt erstellen' }).click()
    const form = page.getByRole('dialog', { name: 'Neue Fahrt erstellen' })

    // Without a departure the whole day counts. The driver can be chosen all the same.
    await form.getByLabel('Fahrer (max. 1)').fill('Erika')
    const choice = form.getByRole('button', { name: /^Erika Beispiel/ })
    await expect(choice).toContainText(`Abwesend: Fortbildung, ${shown(today())}, 10:00 bis 12:00 Uhr`)
    expect((await choice.boundingBox())!.height).toBeGreaterThanOrEqual(MIN_TARGET_PX)
    expect(await findHorizontalOverflow(page)).toEqual([])
    await choice.click()
    const notice = form.getByRole('status').filter({ hasText: 'Fahrer abwesend: Erika Beispiel, Fortbildung' })
    await expect(notice).toBeVisible()
    expect(await findHorizontalOverflow(page)).toEqual([])

    const departure = form.getByRole('group', { name: 'Abfahrt' })
    await departure.getByLabel('Abfahrt: Stunde').selectOption('12')
    await expect(notice).toHaveCount(0)
    await expect(form.getByText('Fahrer zugewiesen')).toBeVisible()
    // Planned for an hour, the ride reaches the absence.
    await departure.getByLabel('Abfahrt: Stunde').selectOption('09')
    await departure.getByLabel('Abfahrt: Minute').selectOption('30')
    await expect(notice).toBeVisible()
  })

  for (const role of ['disponent', 'fahrer'] as const) {
    test(`the day marks a ride whose driver is absent, role ${role}`, { tag: '@F04' }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true, role })
      api.absences = [{ id: 1, fahrerId: 7, von: `${today()}T00:00:00`, bis: `${dayFromToday(3)}T00:00:00`, art: 'Urlaub' }]
      await page.goto('/dashboard')
      const day = await openToday(page)

      const mark = role === 'fahrer' ? 'Du bist abwesend: Urlaub' : 'Fahrer abwesend: Erika Beispiel, Urlaub'
      await expect(day.getByRole('article').filter({ has: page.getByRole('heading', { name: OWN_RIDE }) }))
        .toContainText(`${mark}, ${shown(today())} bis ${shown(dayFromToday(2))}`)
      await expect(day.getByText(/abwesend:/)).toHaveCount(1)
      await expectMobileLayout(page)
    })
  }

  test('month, week and day of the calendar show the absent drivers', { tag: '@F04' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    api.absences = [
      { id: 1, fahrerId: 7, von: `${today()}T00:00:00`, bis: `${dayFromToday(1)}T00:00:00`, art: 'Urlaub' },
      { id: 2, fahrerId: 8, von: `${today()}T14:00:00`, bis: `${dayFromToday(1)}T00:00:00`, art: 'Fortbildung' },
    ]
    const colleague = { fahrerId: 8, benutzerId: 4, name: 'Maximilian Mustermann-Beispielhausen', status: 'Aktiv', aktiv: true }
    await page.route(url => url.pathname === '/api/v1/drivers', async route => {
      const own = { ...colleague, fahrerId: 7, benutzerId: 3, name: 'Erika Beispiel' }
      await route.fulfill({ json: [own, colleague] })
    })
    await page.goto('/dashboard')
    const names = `Erika Beispiel, ${colleague.name} (ab 14:00 Uhr)`
    const absentToday = page.getByRole('button', { name: new RegExp(`${dayLabel(today())}.*, abwesend: ${names.replace(/[()]/g, '\\$&')}$`) })

    // The month has a sign with the number of drivers.
    await expect(absentToday).toBeVisible()
    await expect(page.getByTitle(`Abwesend: ${names}`)).toHaveText('2')
    await expect(page.getByTitle(/^Abwesend/)).toHaveCount(1)
    await expect(page.getByText('Fahrer abwesend', { exact: true })).toBeVisible()
    await expectMobileLayout(page)

    await page.getByRole('button', { name: 'Woche', exact: true }).click()
    await expect(absentToday).toBeVisible()
    await expect(absentToday.getByText(names, { exact: true })).toBeVisible()
    await expectMobileLayout(page)

    const entries = [`Erika Beispiel: Urlaub, ${shown(today())}`, `${colleague.name}: Fortbildung, ${shown(today())}, ab 14:00 Uhr`]
    await page.getByRole('button', { name: 'Tag', exact: true }).click()
    await expect(page.getByRole('listitem').filter({ hasText: /Urlaub|Fortbildung/ })).toHaveText(entries)
    await expectMobileLayout(page)

    // The opened day names them as well, the month has no room for that.
    await page.getByRole('button', { name: 'Monat', exact: true }).click()
    const day = await openToday(page)
    await expect(day.getByRole('listitem').filter({ hasText: /Urlaub|Fortbildung/ })).toHaveText(entries)
    await expectMobileLayout(page)
  })

  test('the calendar follows a changed absence and says when it could not load them', { tag: '@F04' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/dashboard')
    const sign = page.getByTitle('Abwesend: Erika Beispiel')
    const day = await openToday(page)
    await expect(sign).toHaveCount(0)
    api.absences = [{ id: 1, fahrerId: 7, von: `${today()}T00:00:00`, bis: `${dayFromToday(1)}T00:00:00`, art: 'Krank' }]
    await day.getByRole('button', { name: 'Dialog schließen' }).click()
    await expect(sign).toBeVisible()

    await page.route(url => url.pathname === '/api/v1/absences', route => route.fulfill({ status: 500 }))
    await page.reload()
    await expect(page.getByRole('status').filter({ hasText: 'Die Abwesenheiten der Fahrer konnten nicht geladen werden. Im Kalender fehlen sie deshalb.' })).toBeVisible()
    await expect(sign).toHaveCount(0)
    await expectMobileLayout(page)
  })

  test('a driver sees the own absence in the calendar', { tag: '@F04' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    api.absences = [{ id: 1, fahrerId: 7, von: `${today()}T00:00:00`, bis: `${dayFromToday(1)}T00:00:00`, art: 'Urlaub' }]
    await page.goto('/dashboard')
    await expect(page.getByTitle('Abwesend: Erika Beispiel')).toBeVisible()
    // The legend does not speak of the other drivers, whose absences are not shown.
    await expect(page.getByText('Du bist abwesend', { exact: true })).toBeVisible()
    await expect(page.getByText('Fahrer abwesend', { exact: true })).toHaveCount(0)
    await expectMobileLayout(page)
  })

  test('without the role of a driver the own profile has no absences and duty times', { tag: '@F04' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/profil')
    await expect(page.getByLabel('E-Mail-Adresse')).toHaveValue(driver.email)
    await expect(page.getByRole('heading', { name: /Abwesenheiten|Dienstzeiten/ })).toHaveCount(0)
  })
})

test.describe('F16 rental requests', () => {
  async function fillPeriod(form: Locator, day: string) {
    await form.getByLabel('Datum von').fill(day)
    await form.getByLabel('Uhrzeit von: Stunde').selectOption('09')
    await form.getByLabel('Uhrzeit bis: Stunde').selectOption('17')
  }

  test('a guest asks for the vehicle for a time in which it is free', { tag: '@F16' }, async ({ page }) => {
    const day = dayFromToday(3)
    const taken = `${day.split('-').reverse().join('.')}, 09:30 bis 10:30 Uhr`
    api = await mockApi(page, { signedIn: true, role: 'gast' })
    api.occupancy = [{ fahrzeugId: 1, von: `${day}T09:30:00`, bis: `${day}T10:30:00` }]
    await page.goto('/dashboard')

    await page.getByRole('button', { name: 'Mietanfrage stellen' }).click()
    const form = page.getByRole('dialog', { name: 'Mietanfrage stellen' })
    const send = form.getByRole('button', { name: 'Anfrage senden' })
    // The only vehicle is chosen, and what the account knows is filled in.
    await expect(form.getByLabel('Fahrzeug')).toHaveValue('1')
    await expect(form.getByLabel('Name oder Verein')).toHaveValue('Erika Beispiel')
    await expect(form.getByText(driver.email)).toBeVisible()
    await expectMobileLayout(page)

    // The day tells when the vehicle is needed, so that the guest can choose the times by it.
    await form.getByLabel('Datum von').fill(day)
    await expect(form.getByLabel('Datum bis')).toHaveValue(day)
    await expect(form.getByRole('status')).toContainText(taken)
    await expect(send).toBeEnabled()

    await fillPeriod(form, day)
    await expect(form.getByRole('alert')).toContainText('Das Fahrzeug ist in dieser Zeit schon belegt:')
    await expect(form.getByRole('alert')).toContainText(taken)
    await expect(send).toBeDisabled()
    await expectMobileLayout(page)

    // Right after the ride it is free, on the same day.
    await form.getByLabel('Uhrzeit von: Stunde').selectOption('10')
    await form.getByLabel('Uhrzeit von: Minute').selectOption('30')
    await expect(form.getByRole('alert')).toHaveCount(0)
    // What is missing is said next to the button.
    await send.click()
    await expect(form.getByRole('alert')).toHaveText('Bitte gib an, wofür du das Fahrzeug brauchst.')
    await form.getByLabel('Zweck').fill('Vereinsausflug')
    await form.getByLabel('Personenzahl').fill('6')
    await expect(form.getByRole('alert')).toHaveCount(0)
    await send.click()

    await expect(form).toBeHidden()
    await expect(page.getByRole('status').filter({ hasText: 'Deine Mietanfrage ist eingegangen.' })).toBeVisible()
    expect(api.rentalRequests).toHaveLength(1)
    expect(api.rentalRequests[0]).toMatchObject({
      fahrzeugId: 1, von: `${day}T10:30:00`, bis: `${day}T17:00:00`, zweck: 'Vereinsausflug', personenzahl: 6,
    })
  })

  test('a refused request keeps the entries', { tag: '@F16' }, async ({ page }) => {
    const refused = 'Das Fahrzeug ist inzwischen belegt.'
    api = await mockApi(page, { signedIn: true, role: 'gast' })
    await page.route(url => url.pathname === '/api/v1/rental-requests', route => route.fulfill({ status: 409, json: refused }))
    await page.goto('/dashboard')

    await page.getByRole('button', { name: 'Mietanfrage stellen' }).click()
    const form = page.getByRole('dialog', { name: 'Mietanfrage stellen' })
    await expect(form.getByLabel('Fahrzeug')).toHaveValue('1')
    await fillPeriod(form, dayFromToday(4))
    await form.getByLabel('Zweck').fill('Vereinsausflug')
    await form.getByLabel('Personenzahl').fill('6')
    await form.getByRole('button', { name: 'Anfrage senden' }).click()

    await expect(form.getByRole('alert')).toHaveText(refused)
    await expect(form.getByRole('alert')).toBeInViewport({ ratio: 1 })
    await expect(form.getByLabel('Zweck')).toHaveValue('Vereinsausflug')
    await expect(form.getByRole('button', { name: 'Anfrage senden' })).toBeEnabled()
  })

  test('a guest follows the own requests', { tag: '@F16' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'gast' })
    api.rentalRequests = [
      rentalRequest(2, dayFromToday(9)),
      rentalRequest(1, dayFromToday(5), { status: 'Abgelehnt', antwort: 'An diesem Tag ist die Werkstatt dran.', bearbeitetAm: `${today()}T07:00:00Z` }),
    ]
    await page.goto('/dashboard')

    await page.getByRole('button', { name: 'Navigation öffnen' }).click()
    await page.getByRole('button', { name: 'Meine Mietanfragen' }).click()
    await expect(page).toHaveURL(/\/mietanfragen$/)
    await expect(page.getByRole('heading', { name: 'Offen (1)' })).toBeVisible()
    await expect(page.getByRole('article').last()).toContainText('An diesem Tag ist die Werkstatt dran.')
    await expect(page.getByRole('button', { name: 'Annehmen' })).toHaveCount(0)
    await expectMobileLayout(page)
  })

  test('the disposition accepts a request, also over another ride', { tag: '@F16' }, async ({ page }) => {
    const day = dayFromToday(5)
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    api.rentalRequests = [rentalRequest(1, day, { personenzahl: 9 })]
    api.occupancy = [{ fahrzeugId: 1, von: `${day}T10:00:00`, bis: `${day}T11:00:00` }]
    await page.goto('/mietanfragen')

    const card = page.getByRole('article', { name: /^Sportverein Musterstadt/ })
    await expect(card.getByRole('link', { name: '0170 1234567' })).toHaveAttribute('href', 'tel:01701234567')
    await expectMobileLayout(page)

    await card.getByRole('button', { name: 'Annehmen' }).click()
    const dialog = page.getByRole('dialog', { name: 'Mietanfrage annehmen' })
    await expect(dialog.getByRole('status')).toHaveText('Angefragt sind 9 Personen, das Fahrzeug hat 8 Fahrgastplätze.')
    await dialog.getByRole('button', { name: 'Anfrage annehmen' }).click()

    // Nothing is planned before the overlap has been seen.
    await expect(dialog.getByRole('alert')).toContainText('Das Fahrzeug fährt in dieser Zeit eine andere Fahrt.')
    expect(api.rentalRequests[0].status).toBe('Offen')
    const confirm = dialog.getByRole('button', { name: 'Trotzdem annehmen' })
    await expect(confirm).toBeFocused()
    await expectMobileLayout(page)
    await confirm.click()

    await expect(dialog).toBeHidden()
    await expect(page.getByText('Die Vermietung steht im Kalender.')).toBeVisible()
    await expect(page.getByRole('heading', { name: 'Entschieden (1)' })).toBeVisible()
    await expect(card).toContainText('Angenommen')
  })

  test('the disposition changes the time before accepting', { tag: '@F16' }, async ({ page }) => {
    const day = dayFromToday(5)
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    api.rentalRequests = [rentalRequest(1, day)]
    api.occupancy = [{ fahrzeugId: 1, von: `${day}T10:00:00`, bis: `${day}T11:00:00` }]
    await page.goto('/mietanfragen')

    await page.getByRole('button', { name: 'Annehmen' }).click()
    const dialog = page.getByRole('dialog', { name: 'Mietanfrage annehmen' })
    await expect(dialog.getByLabel('Datum von')).toHaveValue(day)
    await expect(dialog.getByLabel('Uhrzeit von: Stunde')).toHaveValue('09')
    const accept = dialog.getByRole('button', { name: 'Anfrage annehmen' })
    await accept.click()
    await expect(dialog.getByRole('button', { name: 'Trotzdem annehmen' })).toBeVisible()

    // Another time, so the question starts again.
    await dialog.getByLabel('Uhrzeit von: Stunde').selectOption('18')
    await expect(dialog.getByRole('alert')).toHaveCount(0)
    await accept.click()
    await expect(dialog.getByRole('alert')).toHaveText('Das Ende muss nach dem Beginn liegen.')
    await dialog.getByLabel('Uhrzeit von: Stunde').selectOption('11')
    await accept.click()

    await expect(dialog).toBeHidden()
    await expect(page.getByRole('article')).toContainText('11:00 bis 17:00 Uhr')
    expect(api.rentalRequests[0]).toMatchObject({ status: 'Angenommen', von: `${day}T11:00:00`, bis: `${day}T17:00:00` })
  })

  test('the disposition rejects a request with a reason', { tag: '@F16' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    api.rentalRequests = [rentalRequest(1, dayFromToday(5))]
    await page.goto('/mietanfragen')

    await page.getByRole('button', { name: 'Ablehnen' }).click()
    const dialog = page.getByRole('dialog', { name: 'Mietanfrage ablehnen' })
    await dialog.getByLabel('Nachricht an den Gast').fill('An diesem Tag ist die Werkstatt dran.')
    await expectMobileLayout(page)
    await dialog.getByRole('button', { name: 'Anfrage ablehnen' }).click()

    await expect(dialog).toBeHidden()
    await expect(page.getByRole('article')).toContainText('An diesem Tag ist die Werkstatt dran.')
    await expect(page.getByRole('button', { name: 'Ablehnen' })).toHaveCount(0)
  })

  test('a driver has no rental requests', { tag: '@F16' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    await page.goto('/mietanfragen')

    await expect(page).toHaveURL(/\/dashboard$/)
    await expect(page.getByRole('button', { name: 'Mietanfrage stellen' })).toHaveCount(0)
    await page.getByRole('button', { name: 'Navigation öffnen' }).click()
    await expect(page.getByRole('button', { name: 'Abmelden' })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Mietanfragen' })).toHaveCount(0)
  })
})
