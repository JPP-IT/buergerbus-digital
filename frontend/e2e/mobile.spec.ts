import { expect, test, type Page } from '@playwright/test'

import { expectMobileLayout } from './layout'
import { buildRides, driver, loginRejected, mockApi, password, today, type MockApi } from './mockApi'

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
    await expect(form.getByRole('button', { name: 'Dialog schliessen' })).toBeFocused()

    for (let tab = 0; tab < 60; tab++) await page.keyboard.press('Tab')
    expect(await form.evaluate(element => element.contains(document.activeElement))).toBe(true)

    // Escape would throw away what was entered.
    await page.keyboard.press('Escape')
    await expect(form).toBeVisible()
  })
})
