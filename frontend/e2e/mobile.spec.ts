import { expect, test, type Page } from '@playwright/test'

import { expectMobileLayout } from './layout'
import { driver, loginRejected, mockApi, password, today, type MockApi } from './mockApi'

// F15: login, calendar and day plan, own ride and the driver's availability on a phone (360 px)
// and a tablet (768 px), see the projects in playwright.config.ts.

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

test.describe('F15 calendar and day plan', () => {
  test.beforeEach(async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    await page.goto('/dashboard')
    await expect(page.getByRole('button', { name: new RegExp(dayLabel(today())) }).first()).toBeVisible()
  })

  test('month, week and day fit the screen', { tag: '@F15' }, async ({ page }) => {
    await expectMobileLayout(page)

    await page.getByRole('button', { name: 'Woche', exact: true }).click()
    await expectMobileLayout(page)

    await page.getByRole('button', { name: 'Tag', exact: true }).click()
    await expect(page.getByRole('button', { name: new RegExp(OWN_RIDE) })).toBeVisible()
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
    await expect(passenger).toContainText('Rückfahrt')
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
    await expectMobileLayout(page)

    await openRide.getByRole('button', { name: 'Abmelden' }).click()
    await expect(openRide.getByRole('button', { name: 'Anmelden' })).toBeVisible()
  })

  test('the own profile fits the screen', { tag: '@F15' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    await page.goto('/profil')

    await expect(page.getByLabel('E-Mail-Adresse')).toHaveValue(driver.email)
    await expectMobileLayout(page)
  })
})
