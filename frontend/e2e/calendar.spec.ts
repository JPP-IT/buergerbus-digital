import { readFile } from 'node:fs/promises'

import { expect, test, type Locator, type Page } from '@playwright/test'

import { expectMobileLayout } from './layout'
import { buildRides, dayFromToday, driver, mockApi, ride, today, type MockApi } from './mockApi'
import { expectReadable } from './readability'

// F10: month, week and day of the calendar, the plan of a day and its printout, on a phone and on a desktop screen
// (see the projects in playwright.config.ts). F11: who can save which rides as a calendar file.

const OWN_RIDE = 'Arztfahrt und Einkauf mit Rückfahrt'

let api: MockApi

test.afterEach(() => {
  expect(api.unhandled, 'every request of the page is answered by the mock').toEqual([])
})

const isRides = (url: URL) => url.pathname === '/api/v1/rides'

const show = (page: Page, view: 'Monat' | 'Woche' | 'Tag') => page.getByRole('button', { name: view, exact: true }).click()
const next = (page: Page) => page.getByRole('button', { name: 'Nächster Zeitraum' }).click()
const plan = (page: Page) => page.getByRole('region', { name: 'Tagesplan' })
const card = (page: Page, title: string) => plan(page).getByRole('article', { name: title })
const sheet = (page: Page) => page.locator('.print-sheet')

// The days every request asked for, "from to" as in the address.
function watchPeriods(page: Page, path: string) {
  const periods: string[] = []
  page.on('request', request => {
    const { pathname, searchParams } = new URL(request.url())
    if (pathname === path) periods.push(`${searchParams.get('from')} ${searchParams.get('to')}`)
  })
  return periods
}

async function openPrintDialog(page: Page) {
  await plan(page).getByRole('button', { name: 'Drucken' }).click()
  const dialog = page.getByRole('dialog', { name: 'Tagesplan drucken' })
  await expect(dialog.getByRole('button', { name: 'Drucken', exact: true })).toBeEnabled()
  return dialog
}

// What comes out of the printer. The paper lies in the page all the time, only printing shows it.
async function readPaper(page: Page) {
  await page.emulateMedia({ media: 'print' })
  const text = await page.evaluate(() => document.body.innerText)
  const controls = await page.locator('button:visible, a:visible, input:visible, select:visible').count()
  await page.emulateMedia({ media: 'screen' })
  expect(controls, 'controls on the paper').toBe(0)
  return text
}

test.describe('F10 loading only what is shown', () => {
  test('month, week and day ask for exactly their own days', { tag: '@F10' }, async ({ page }) => {
    await page.clock.setFixedTime(new Date('2026-12-30T10:00:00+01:00'))
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const periods = watchPeriods(page, '/api/v1/rides')
    const last = () => expect.poll(() => periods.at(-1))
    await page.goto('/dashboard')

    await expect(page.getByRole('heading', { name: 'Dezember 2026' })).toBeVisible()
    await last().toBe('2026-11-30 2027-01-03')
    await next(page)
    await expect(page.getByRole('heading', { name: 'Januar 2027' })).toBeVisible()
    await last().toBe('2026-12-28 2027-01-31')
    await page.getByRole('button', { name: 'Vorheriger Zeitraum' }).click()
    await last().toBe('2026-11-30 2027-01-03')

    await show(page, 'Woche')
    await last().toBe('2026-12-28 2027-01-03')
    await show(page, 'Tag')
    await last().toBe('2026-12-30 2026-12-30')
    await next(page)
    await next(page)
    await last().toBe('2027-01-01 2027-01-01')
    await expect(page.getByRole('heading', { name: 'Januar 2027' })).toBeVisible()

    // Nobody asks twice for the same view. Only the first one comes twice, from StrictMode of the dev server.
    expect(periods.slice(1).filter((period, index, all) => period === all[index - 1])).toEqual([])
  })

  test('the rides load at the same time as the drivers and show their names', { tag: ['@F10', '@P6'] }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    let answer!: () => void
    const held = new Promise<void>(resolve => { answer = resolve })
    await page.route(url => url.pathname === '/api/v1/drivers', async route => { await held; await route.fallback() })
    const rides = page.waitForResponse(response => isRides(new URL(response.url())))
    await page.goto('/dashboard')
    await show(page, 'Tag')
    await (await rides).finished()
    // Without the names every ride would seem to have no driver.
    await expect(plan(page)).toContainText('Die Fahrten werden geladen …')
    await expect(card(page, OWN_RIDE)).toHaveCount(0)

    answer()
    await expect(card(page, OWN_RIDE)).toContainText('Erika Beispiel')
  })

  test('guests load the occupied times of the shown days only', { tag: '@F10' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'gast' })
    api.occupancy = [{ fahrzeugId: 1, von: `${today()}T10:00:00`, bis: `${today()}T12:00:00` }]
    const periods = watchPeriods(page, '/api/v1/vehicles/occupancy')
    const rides = watchPeriods(page, '/api/v1/rides')
    await page.goto('/dashboard')

    await show(page, 'Tag')
    await expect.poll(() => periods.at(-1)).toBe(`${today()} ${today()}`)
    await expect(page.getByRole('button', { name: /Bürgerbus 1/ })).toBeVisible()
    await next(page)
    await expect.poll(() => periods.at(-1)).toBe(`${dayFromToday(1)} ${dayFromToday(1)}`)
    // Neither the plan of the day nor the printout is for them.
    await expect(plan(page)).toHaveCount(0)
    await expect(page.getByRole('button', { name: 'Drucken' })).toHaveCount(0)
    expect(rides).toEqual([])
  })

  test('a slow answer is announced, and an outdated one does not get in the way', { tag: '@F10' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/dashboard')
    await show(page, 'Tag')
    await expect(card(page, OWN_RIDE)).toBeVisible()

    const tomorrow = dayFromToday(1)
    let answer!: () => void
    const held = new Promise<void>(resolve => { answer = resolve })
    await page.route(url => isRides(url) && url.searchParams.get('from') === tomorrow, async route => {
      await held
      return route.fulfill({ json: [ride(50, tomorrow, '09:00', { titel: 'Fahrt von morgen' })] })
    })
    await next(page)
    await expect(page.getByText('Kalender wird geladen …')).toBeVisible()
    // Not "no rides": that is not known yet. And nothing of the day before stands under the new date.
    await expect(plan(page)).toContainText('Die Fahrten werden geladen …')
    await expect(card(page, OWN_RIDE)).toHaveCount(0)

    await next(page)
    await expect(plan(page)).toContainText('An diesem Tag ist keine Fahrt geplant.')
    const late = page.waitForResponse(response => response.url().includes(`from=${tomorrow}`))
    answer()
    await (await late).finished()
    await expect(page.getByText('Kalender wird geladen …')).toHaveCount(0)
    await expect(plan(page)).toContainText('An diesem Tag ist keine Fahrt geplant.')

    await page.getByRole('button', { name: 'Vorheriger Zeitraum' }).click()
    await expect(card(page, 'Fahrt von morgen')).toBeVisible()
  })

  for (const type of ['Standardfahrt', 'Vermietung'] as const) {
    test(`a new ride stands in the plan once when the calendar was faster than the answer: ${type}`, { tag: ['@F10', '@F13'] }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true, role: 'disponent' })
      const added = ride(50, today(), '18:00', { titel: `Neue ${type}`, fahrttyp: type === 'Vermietung' ? type : 'Standard', nurUebersicht: false })
      let isSaved = false
      let answer!: () => void
      const held = new Promise<void>(resolve => { answer = resolve })
      await page.route(isRides, async route => {
        if (route.request().method() === 'POST') {
          isSaved = true
          await held
          return route.fulfill({ json: added })
        }
        // Somebody else has already added a remark.
        return isSaved ? route.fulfill({ json: [{ ...added, version: '2.0', bemerkung: 'Schlüssel liegt im Büro' }] }) : route.fallback()
      })
      await page.goto('/dashboard')
      await show(page, 'Tag')
      await card(page, OWN_RIDE).getByRole('button', { name: /^Fahrt öffnen/ }).click()
      await page.getByRole('button', { name: 'Neue Fahrt erstellen' }).click()
      const form = page.getByRole('dialog', { name: 'Neue Fahrt erstellen' })
      if (type === 'Vermietung') await form.getByRole('button', { name: type }).click()
      const sent = page.waitForRequest(request => request.method() === 'POST' && isRides(new URL(request.url())))
      await form.getByRole('button', { name: 'Entwurf speichern' }).click()
      await sent
      // The form does not wait for the answer, and paging loads the rides again.
      await form.getByRole('button', { name: 'Abbrechen' }).click()
      await next(page)
      await page.getByRole('button', { name: 'Vorheriger Zeitraum' }).click()
      await expect(card(page, added.titel)).toContainText('Schlüssel liegt im Büro')

      const late = page.waitForResponse(response => response.request().method() === 'POST' && isRides(new URL(response.url())))
      answer()
      await (await late).finished()
      await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))))
      await expect(card(page, added.titel)).toHaveCount(1)
      await expect(card(page, added.titel)).toContainText('Schlüssel liegt im Büro')
    })
  }

  test('days that could not be loaded are not shown as free', { tag: '@F10' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/dashboard')
    await show(page, 'Tag')
    await expect(card(page, OWN_RIDE)).toBeVisible()

    await page.route(url => isRides(url) && url.searchParams.get('from') === dayFromToday(1), route => route.fulfill({ status: 500 }))
    await next(page)
    await expect(page.getByRole('alert')).toBeVisible()
    await expect(plan(page)).toHaveCount(0)

    await page.getByRole('button', { name: 'Vorheriger Zeitraum' }).click()
    await expect(card(page, OWN_RIDE)).toBeVisible()
    await expect(page.getByRole('alert')).toHaveCount(0)
  })

  // On a phone the open day covers the message of the calendar.
  test('a day that is opened before its rides are there does not look free', { tag: '@F10' }, async ({ page }) => {
    // The next month does not reach back to today.
    await page.clock.setFixedTime(new Date('2027-03-10T10:00:00+01:00'))
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    let answer!: (status: number) => void
    await page.route(url => isRides(url) && url.searchParams.get('from') === '2027-03-29', async route => {
      const status = await new Promise<number>(resolve => { answer = resolve })
      return status === 200
        ? route.fulfill({ json: [ride(50, '2027-04-20', '09:00', { titel: 'Fahrt im April' })] })
        : route.fulfill({ status })
    })
    const april = page.getByRole('button', { name: /20\. April 2027/ })
    const day = page.getByRole('dialog', { name: /20\. April 2027/ })
    await page.goto('/dashboard')
    await expect(page.getByRole('button', { name: /10\. März 2027, keine Fahrten/ })).toBeVisible()

    await next(page)
    await expect(april).toHaveAccessibleName('Dienstag, 20. April 2027, noch nicht geladen')
    await april.click()
    await expect(day.getByText('Die Fahrten werden geladen …')).toHaveCount(2)
    await expect(day).not.toContainText('Keine Fahrten')
    await expect(day).not.toContainText('0 Fahrten')

    answer(500)
    await expect(day.getByText('Die Fahrten konnten nicht geladen werden.')).toHaveCount(2)
    await expect(day).not.toContainText('Keine Fahrten')
    await expectMobileLayout(page)
    await page.keyboard.press('Escape')
    await expect(april).toHaveAccessibleName('Dienstag, 20. April 2027, noch nicht geladen')

    await page.getByRole('button', { name: 'Vorheriger Zeitraum' }).click()
    await next(page)
    await april.click()
    await expect(day.getByText('Die Fahrten werden geladen …')).toHaveCount(2)
    answer(200)
    await expect(day.getByRole('heading', { name: 'Fahrt im April' })).toBeVisible()
    await expect(day.getByText('1 Fahrt', { exact: true })).toBeVisible()
  })

  for (const role of ['disponent', 'gast'] as const) {
    test(`a week that could not be loaded does not look free, as ${role}`, { tag: '@F10' }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true, role })
      await page.route(url => isRides(url) || url.pathname === '/api/v1/vehicles/occupancy', route => route.fulfill({ status: 500 }))
      await page.goto('/dashboard')
      await show(page, 'Woche')

      await expect(page.getByRole('alert')).toBeVisible()
      await expect(page.getByRole('button', { name: /, noch nicht geladen$/ })).toHaveCount(7)
      await expect(page.getByText('Keine Fahrten')).toHaveCount(0)
    })
  }
})

test.describe('F10 month and week', () => {
  const days = (page: Page) => page.getByRole('button', { name: /^(Montag|Dienstag|Mittwoch|Donnerstag|Freitag|Samstag|Sonntag), / })

  test('the month ends with the week of its last day', { tag: '@F10' }, async ({ page }) => {
    await page.clock.setFixedTime(new Date('2027-01-31T10:00:00+01:00'))
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/dashboard')

    await expect(days(page)).toHaveCount(35)
    await expect(days(page).last()).toHaveAccessibleName(/^Sonntag, 31\. Januar 2027/)
    // February 2027 has exactly four weeks, May 2027 needs six.
    await next(page)
    await expect(page.getByRole('heading', { name: 'Februar 2027' })).toBeVisible()
    await expect(days(page)).toHaveCount(28)
    for (let month = 3; month <= 5; month++) await next(page)
    await expect(page.getByRole('heading', { name: 'Mai 2027' })).toBeVisible()
    await expect(days(page)).toHaveCount(42)
    await expect(days(page).last()).toHaveAccessibleName(/^Sonntag, 6\. Juni 2027/)
  })

  // The days at the edge of a month belong to the next one.
  test('after a day at the edge of the month a new ride is still in the month that is shown', { tag: '@F10' }, async ({ page }) => {
    await page.clock.setFixedTime(new Date('2026-12-15T10:00:00+01:00'))
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/dashboard')
    for (const [day, step, heading, date] of [
      [/^Freitag, 1\. Januar 2027/, 'Nächster Zeitraum', 'Januar 2027', '2027-01-01'],
      [/^Montag, 28\. Dezember 2026/, 'Vorheriger Zeitraum', 'Dezember 2026', '2026-12-28'],
    ] as const) {
      await page.getByRole('button', { name: day }).click()
      await page.keyboard.press('Escape')
      await expect(page.getByRole('dialog')).toHaveCount(0)
      await page.getByRole('button', { name: step }).click()
      await expect(page.getByRole('heading', { name: heading })).toBeVisible()
      await page.getByRole('button', { name: 'Fahrt', exact: true }).click()
      const form = page.getByRole('dialog', { name: 'Neue Fahrt erstellen' })
      await expect(form.locator('input[type=date]').first()).toHaveValue(date)
      await form.getByRole('button', { name: 'Abbrechen' }).click()
      await expect(page.getByRole('dialog')).toHaveCount(0)
    }
  })

  // The list on a phone, the seven columns on a desktop screen. The columns are narrow: they leave out "Fahrer:".
  const week = (page: Page) => days(page).filter({ visible: true }).filter({ hasText: OWN_RIDE })
  const isList = (page: Page) => page.viewportSize()!.width < 1024

  test('the week says who drives', { tag: '@F10' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/dashboard')
    await show(page, 'Woche')

    await expect(week(page)).toHaveAccessibleName(new RegExp(`${OWN_RIDE}, Fahrer: Erika Beispiel; .*Einkaufsfahrt, Fahrer: noch keiner`))
    await expect(week(page).getByText(isList(page) ? 'Fahrer: Erika Beispiel' : 'Erika Beispiel', { exact: true })).toBeVisible()
    await expect(week(page).getByText(isList(page) ? 'Fahrer: noch keiner' : 'Ohne Fahrer', { exact: true })).toHaveCount(6)
    await expectMobileLayout(page)
  })

  // Nobody is needed for it any more, for example after the account of the driver was deleted.
  test('a completed ride without a driver is no open task', { tag: '@F10' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    api.changeRide(4, { status: 'Abgeschlossen' }, [])
    await page.goto('/dashboard')
    await show(page, 'Woche')
    await expect(week(page).getByText(isList(page) ? 'Fahrer: noch keiner' : 'Ohne Fahrer', { exact: true })).toHaveCount(5)
    await show(page, 'Tag')
    await expect(plan(page).getByRole('article')).toHaveCount(7)
    await expect(plan(page).getByText('noch keiner', { exact: true })).toHaveCount(5)
  })

  // The account is blocked or has lost the role. The ride keeps the driver, but somebody else has to be found.
  test('a ride whose driver is not active any more is an open task', { tag: ['@F10', '@F18'] }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    api.changeRide(1, { fahrerId: 99, fahrerNichtMehrVerfuegbar: true }, [])
    await page.goto('/dashboard')
    await show(page, 'Woche')
    await expect(week(page)).toHaveAccessibleName(new RegExp(`${OWN_RIDE}, Fahrer: nicht mehr aktiv`))
    await expect(week(page).getByText(isList(page) ? 'Fahrer: nicht mehr aktiv' : 'Fahrer nicht mehr aktiv', { exact: true })).toBeVisible()
    await expectMobileLayout(page)

    await show(page, 'Tag')
    await page.getByRole('button', { name: 'Offene Fahrten' }).click()
    const planned = plan(page).getByRole('article', { name: OWN_RIDE })
    await expect(planned.getByText('nicht mehr aktiv', { exact: true })).toBeVisible()
    await expect(planned.getByText('Offene Fahrten', { exact: true })).toBeVisible()

    await planned.getByRole('button', { name: /^Fahrt öffnen/ }).click()
    const dialog = page.getByRole('dialog')
    const opened = dialog.getByRole('article').filter({ has: page.getByRole('heading', { name: OWN_RIDE }) })
    await expect(opened).toContainText('Fahrer: nicht mehr aktiv')
    await expect(opened.getByText('Offene Fahrten', { exact: true })).toBeVisible()
    await dialog.getByRole('button', { name: 'Fahrer', exact: true }).click()
    await expect(opened).toContainText('Fahrer nicht mehr aktiv')
    await expect(opened).not.toContainText('Fahrer eingetragen')
    await expectMobileLayout(page)

    // Whoever opens the form to find somebody else is not told there that all is well.
    await dialog.getByRole('button', { name: 'Dispo', exact: true }).click()
    await opened.getByRole('button', { name: 'Bearbeiten' }).click()
    const form = page.getByRole('dialog', { name: 'Fahrt bearbeiten' })
    await expect(form.getByText('Fahrer nicht mehr aktiv', { exact: true })).toBeVisible()
    await expect(form.getByText('Fahrer zugewiesen', { exact: true })).toHaveCount(0)
    await form.getByLabel(/^Fahrer \(max\. 1\)/).fill('Erika')
    await form.getByRole('option', { name: /Erika Beispiel/ }).click()
    await expect(form.getByText('Fahrer zugewiesen', { exact: true })).toBeVisible()
    await expect(form.getByText('Fahrer nicht mehr aktiv', { exact: true })).toHaveCount(0)
  })

  test('a driver sees in the week only whether the rides of others have a driver', { tag: ['@F10', '@F14'] }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'fahrer' })
    api.changeRide(4, { status: 'Zugewiesen', fahrerEingetragen: true }, [])
    await page.goto('/dashboard')
    await show(page, 'Woche')

    await expect(week(page).getByText(isList(page) ? 'Fahrer: Erika Beispiel' : 'Erika Beispiel', { exact: true })).toHaveCount(1)
    await expect(week(page).getByText(isList(page) ? 'Fahrer: eingetragen' : 'Mit Fahrer', { exact: true })).toHaveCount(1)
  })

  // Rides every hour from 7 o'clock, those at the given places without a driver.
  const fillDay = (page: Page, count: number, open: number[]) => page.route(isRides, route => route.fulfill({
    json: Array.from({ length: count }, (_, index) => ride(40 + index, today(), `${String(7 + index).padStart(2, '0')}:00`, {
      titel: `Fahrt Nummer ${index + 1}`, nurUebersicht: false,
      ...(open.includes(index + 1) ? {} : { status: 'Zugewiesen', fahrerId: 7, fahrerEingetragen: true }),
    })),
  }))
  const fullDay = (page: Page, count: number) => days(page).filter({ visible: true }).and(page.getByRole('button', { name: new RegExp(`${count} Fahrten`) }))
  const shownRides = (page: Page, count: number) => fullDay(page, count).getByText(/^\d{2}:00 .*Fahrt Nummer \d+/)

  test('a day with many rides stays short and says how many of the hidden ones are open', { tag: '@F10' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await fillDay(page, 10, [2, 9, 10])
    await page.goto('/dashboard')

    // The month: three rides, on a phone as dots.
    const day = fullDay(page, 10)
    await expect(day.getByText('+7', { exact: isList(page) }).filter({ visible: true })).toBeVisible()
    if (!isList(page)) await expect(day.getByText('2 offen', { exact: true })).toBeVisible()

    await show(page, 'Woche')
    await expect(shownRides(page, 10)).toHaveCount(isList(page) ? 10 : 7)
    if (!isList(page)) {
      await expect(day.getByText('+3 weitere, 2 offen', { exact: true })).toBeVisible()
      // Seven rides in two lines each, and the line for the rest.
      expect((await day.boundingBox())!.height).toBeLessThan(480)
    }
    await expect(day).toHaveAccessibleName(/Fahrt Nummer 10, Fahrer: noch keiner/)
    await expectMobileLayout(page)

    // The day has all of them.
    await day.click()
    await expect(page.getByRole('dialog').getByRole('heading', { name: 'Fahrt Nummer 10' })).toBeVisible()
  })

  test('eight rides on a day are all there', { tag: '@F10' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await fillDay(page, 8, [8])
    await page.goto('/dashboard')
    await show(page, 'Woche')

    await expect(shownRides(page, 8)).toHaveCount(8)
    await expect(fullDay(page, 8).getByText(/weitere/)).toHaveCount(0)
  })

  test('guests learn nothing about the driver in the week', { tag: ['@F10', '@F14'] }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'gast' })
    api.occupancy = [{ fahrzeugId: 1, von: `${today()}T10:00:00`, bis: `${today()}T12:00:00` }]
    await page.goto('/dashboard')
    await show(page, 'Woche')

    const day = days(page).filter({ visible: true }).filter({ hasText: 'Bürgerbus 1' })
    await expect(day).toBeVisible()
    await expect(day).not.toContainText('Fahrer')
    // Until when the vehicle is in use matters to them.
    await expect(day.getByText(isList(page) ? '10:00 – 12:00 Uhr' : 'bis 12:00', { exact: true })).toBeVisible()
  })
})

test.describe('F10 plan of the day', () => {
  for (const role of ['disponent', 'fahrer'] as const) {
    test(`shows everything about a ride without opening it, as ${role}`, { tag: '@F10' }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true, role })
      await page.goto('/dashboard')
      await show(page, 'Tag')

      const own = card(page, OWN_RIDE)
      for (const fact of ['08:45 – 09:45 Uhr', 'Fahrer: Erika Beispiel', 'Fahrtart: Standardfahrt', 'Fahrzeug: Bürgerbus 1 (XX-BB 101)', 'Tour Nord']) {
        await expect(own).toContainText(fact)
      }
      // In the order in which they are picked up, each with both addresses.
      const passengers = own.getByRole('listitem')
      await expect(passengers).toHaveText([/^1\. Anna Testperson/, /^2\. Bernd Beispielmann-Mustermann/])
      await expect(passengers.first()).toContainText('Einstieg09:00 UhrLange Dorfstraße 123a')
      await expect(passengers.first()).toContainText('AusstiegGemeinschaftspraxis am Marktplatz')
      await expect(passengers.first()).toContainText(/RückfahrtAbholung 11:30 UhrGemeinschaftspraxis am Marktplatz.* → Lange Dorfstraße 123a/)
      await expect(passengers.last()).not.toContainText('Rückfahrt')
      await expect(passengers.first().getByRole('link', { name: '0170 1234567' })).toHaveAttribute('href', 'tel:01701234567')

      // The rides stand in the order of their times.
      await expect(plan(page).getByRole('heading', { level: 3 })).toHaveText([
        OWN_RIDE, 'Einkaufsfahrt', 'Einkaufsfahrt', 'Einkaufsfahrt', 'Einkaufsfahrt', /^Themenfahrt zum Weihnachtsmarkt/, 'Fahrt zur Tagespflege',
      ])
      await expectMobileLayout(page)
    })
  }

  test('a ride opens from the plan with its passengers', { tag: '@F10' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/dashboard')
    await show(page, 'Tag')

    await card(page, OWN_RIDE).getByRole('button', { name: /^Fahrt öffnen/ }).click()
    const day = page.getByRole('dialog')
    await expect(day.getByRole('article').filter({ hasText: OWN_RIDE }).getByText('Anna Testperson').first()).toBeVisible()
    await page.keyboard.press('Escape')
    await expect(day).toHaveCount(0)
  })

  test('the day opens at the chosen ride, and otherwise at the first one', { tag: '@F10' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/dashboard')
    await show(page, 'Tag')
    const day = page.getByRole('dialog')
    const heading = (title: string) => day.getByRole('heading', { name: title })

    const last = 'Fahrt zur Tagespflege'
    await card(page, last).getByRole('button', { name: /^Fahrt öffnen/ }).click()
    await expect(heading(last)).toBeInViewport({ ratio: 1 })
    await expect(heading(OWN_RIDE)).not.toBeInViewport()
    await page.keyboard.press('Escape')

    await page.getByRole('region', { name: 'Zeitleiste' }).getByRole('button', { name: new RegExp(last) }).click()
    await expect(heading(last)).toBeInViewport({ ratio: 1 })
    await page.keyboard.press('Escape')

    await show(page, 'Woche')
    await page.getByRole('button', { name: new RegExp(OWN_RIDE) }).click()
    await expect(heading(OWN_RIDE)).toBeInViewport({ ratio: 1 })
  })

  test('the view of the drivers stays while another day loads', { tag: '@F10' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const tomorrow = dayFromToday(1)
    await page.route(url => isRides(url) && url.searchParams.get('from') === tomorrow, route =>
      route.fulfill({ json: [ride(50, tomorrow, '09:00', { titel: 'Fahrt von morgen' })] }))
    await page.goto('/dashboard')
    await show(page, 'Tag')
    const open = (title: string) => card(page, title).getByRole('button', { name: /^Fahrt öffnen/ }).click()
    const day = page.getByRole('dialog')

    await open(OWN_RIDE)
    await day.getByRole('button', { name: 'Fahrer', exact: true }).click()
    await page.keyboard.press('Escape')
    await next(page)
    await open('Fahrt von morgen')
    // Only the drivers have this button.
    await expect(day.getByRole('button', { name: /^(Details|Fahrgäste) (anzeigen|ausblenden)/ })).toBeVisible()
  })

  test('month, week and day show the same rides', { tag: '@F10' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const date = today()
    // A rental over three days belongs to each of them.
    const rental = ride(30, dayFromToday(-1), '08:00', {
      titel: 'Vermietung an den Sportverein', fahrttyp: 'Vermietung', status: 'Vermietung',
      datumBis: `${dayFromToday(1)}T00:00:00`, endzeit: `${dayFromToday(1)}T18:00:00`, geplantesEnde: `${dayFromToday(1)}T18:00:00`,
    })
    await page.route(isRides, route => route.fulfill({ json: [rental, ...buildRides(date).slice(0, 1)] }))
    await page.goto('/dashboard')

    const [year, month, day] = date.split('-').map(Number)
    const cell = page.getByRole('button', { name: new RegExp(`${day}\\. ${new Intl.DateTimeFormat('de-DE', { month: 'long' }).format(new Date(year, month - 1, 1))} ${year}`) }).first()
    await expect(cell).toHaveAccessibleName(/2 Fahrten/)
    await show(page, 'Woche')
    for (const title of [OWN_RIDE, 'Vermietung an den Sportverein']) {
      await expect(page.getByRole('button', { name: new RegExp(title) }).first()).toBeVisible()
    }
    await show(page, 'Tag')
    await expect(plan(page).getByRole('article')).toHaveCount(2)
    await next(page)
    await expect(plan(page).getByRole('article')).toHaveCount(1)
    await expect(card(page, 'Vermietung an den Sportverein')).toContainText(/^00:00 – 18:00 Uhr/)

    // Its bar opens the day it stands on, not the first day of the rental.
    await page.getByRole('region', { name: 'Zeitleiste' }).getByRole('button', { name: /Vermietung an den Sportverein/ }).click()
    const last = dayFromToday(1).split('-').map(Number)
    await expect(page.getByRole('dialog')).toHaveAccessibleName(new RegExp(` ${last[2]}\\. `))
  })

  test('a rental until midnight is not on the day after it', { tag: '@F10' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const rental = ride(30, dayFromToday(-1), '18:00', {
      titel: 'Vermietung bis Mitternacht', fahrttyp: 'Vermietung', status: 'Vermietung',
      datumBis: `${today()}T00:00:00`, endzeit: `${today()}T00:00:00`, geplantesEnde: `${today()}T00:00:00`,
    })
    await page.route(isRides, route => route.fulfill({ json: [rental, ...buildRides(today()).slice(0, 1)] }))
    await page.goto('/dashboard')
    await show(page, 'Tag')
    await expect(card(page, OWN_RIDE)).toBeVisible()
    await expect(plan(page).getByRole('article')).toHaveCount(1)
    await expect(page.getByRole('region', { name: 'Zeitleiste' }).getByRole('button', { name: /Vermietung bis Mitternacht/ })).toHaveCount(0)
    await page.getByRole('button', { name: 'Vorheriger Zeitraum' }).click()
    await expect(card(page, 'Vermietung bis Mitternacht')).toContainText(/^18:00 – 24:00 Uhr/)
  })

  test('a rental without an end takes the rest of its day', { tag: '@F10' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const rental = (id: number, time: string, titel: string) => ride(id, today(), time, {
      titel, fahrttyp: 'Vermietung', status: 'Vermietung', datumBis: `${today()}T00:00:00`, endzeit: null, geplantesEnde: `${dayFromToday(1)}T00:00:00`,
    })
    await page.route(isRides, route => route.fulfill({ json: [rental(30, '08:00', 'Vermietung ab morgens'), rental(31, '00:00', 'Vermietung ohne Uhrzeit')] }))
    await page.goto('/dashboard')
    await show(page, 'Tag')
    const timeline = page.getByRole('region', { name: 'Zeitleiste' })
    for (const [title, start, hours] of [['Vermietung ab morgens', '08:00', 16], ['Vermietung ohne Uhrzeit', '00:00', 24]] as const) {
      const bar = timeline.getByRole('button', { name: new RegExp(title) })
      await expect(bar).toContainText(`${start} – 24:00 Uhr`)
      expect((await bar.boundingBox())!.height).toBeCloseTo(hours * 48, 0)
    }
  })

  test('looking into the form of a rental leaves the chosen day', { tag: ['@F09', '@F10'] }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const rental = ride(30, dayFromToday(-1), '18:00', {
      titel: 'Vermietung über zwei Tage', fahrttyp: 'Vermietung', status: 'Vermietung', nurUebersicht: false,
      datumBis: `${today()}T00:00:00`, endzeit: `${today()}T12:00:00`, geplantesEnde: `${today()}T12:00:00`,
    })
    await page.route(isRides, route => route.fulfill({ json: [rental] }))
    await page.route(url => url.pathname === '/api/v1/rides/30', route => route.fulfill({ json: rental }))
    await page.goto('/dashboard')
    await show(page, 'Tag')
    await card(page, rental.titel).getByRole('button', { name: /^Fahrt öffnen/ }).click()
    await page.getByRole('dialog').getByRole('button', { name: 'Bearbeiten' }).click()
    const form = page.getByRole('dialog', { name: 'Fahrt bearbeiten' })
    await expect(form.getByLabel('Datum von')).toHaveValue(dayFromToday(-1))
    await form.getByRole('button', { name: 'Abbrechen' }).click()

    await page.getByRole('button', { name: 'Fahrt', exact: true }).click()
    await expect(page.getByRole('dialog', { name: 'Neue Fahrt erstellen' }).getByLabel('Datum der Fahrt')).toHaveValue(today())
  })

  for (const theme of ['light', 'dark'] as const) {
    test(`plan and print dialog are readable in the ${theme} theme`, { tag: '@F10' }, async ({ page }) => {
      test.slow()
      await page.addInitScript(value => localStorage.setItem('buergerbus-theme-preference', value), theme)
      api = await mockApi(page, { signedIn: true, role: 'disponent' })
      await page.goto('/dashboard')
      await show(page, 'Tag')
      await expect(card(page, OWN_RIDE)).toBeVisible()
      await expectReadable(page)

      await openPrintDialog(page)
      await expectMobileLayout(page)
      await expectReadable(page)
    })
  }
})

test.describe('F07 order of the passengers', () => {
  const form = (page: Page) => page.getByRole('dialog', { name: 'Fahrt bearbeiten' })
  const nameFields = (page: Page) => form(page).getByPlaceholder(/^Name des Fahrgasts/)
  const names = (page: Page) => nameFields(page).evaluateAll(fields => fields.map(field => (field as HTMLInputElement).value))
  const moveButton = (page: Page, place: number, direction: 'oben' | 'unten') =>
    form(page).getByRole('button', { name: `Fahrgast ${place} nach ${direction}`, exact: true })

  // The plan of the day and the form of the ride with Anna, Bernd and a third passenger.
  async function openForm(page: Page) {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const [first, second] = buildRides()[0].teilnehmer
    const third = {
      ...first, id: 103, vorname: 'Clara', nachname: 'Dritte', hinweise: null,
      teilstrecken: [{ ...first.teilstrecken[0], id: 1030, fahrtTeilnehmerId: 103, startzeit: `${today()}T09:30:00` }],
    }
    api.changeRide(1, { teilnehmer: [first, second, third], anzahlFahrgaeste: 3 }, [])

    await page.goto('/dashboard')
    await show(page, 'Tag')
    await editFromPlan(page)
  }

  async function editFromPlan(page: Page, title = OWN_RIDE) {
    await card(page, title).getByRole('button', { name: /^Fahrt öffnen/ }).click()
    await page.getByRole('dialog').getByRole('article').filter({ has: page.getByRole('heading', { name: title }) }).getByRole('button', { name: 'Bearbeiten' }).click()
    await expect(form(page)).toBeVisible()
  }

  async function saveForm(page: Page) {
    const request = page.waitForRequest(sent => sent.method() === 'PUT' && new URL(sent.url()).pathname === '/api/v1/rides/1')
    await form(page).getByRole('button', { name: 'Änderungen übernehmen' }).click()
    const { teilnehmer } = (await request).postDataJSON() as { teilnehmer: Array<{ id: number; reihenfolge: number | null }> }
    await expect(form(page)).toHaveCount(0)
    return teilnehmer.map(({ id, reihenfolge }) => [id, reihenfolge])
  }

  // Whoever looks at today does not see a ride that was just saved for another day.
  const saved = (page: Page) => page.getByRole('status').filter({ hasText: 'Gespeichert' })
  const standsOn = (days: number) => {
    const [year, month, day] = dayFromToday(days).split('-').map(Number)
    const name = new Intl.DateTimeFormat('de-DE', { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' }).format(new Date(year, month - 1, day))
    return `Gespeichert: Die Fahrt steht am ${name} im Kalender.`
  }
  const OPEN_RIDE = 'Fahrt zur Tagespflege'

  test('a ride that was saved for another day is not gone without a word', { tag: '@F09' }, async ({ page }) => {
    await openForm(page)
    await saveForm(page)
    await expect(card(page, OWN_RIDE)).toBeVisible()
    await expect(saved(page)).toHaveCount(0)

    await editFromPlan(page)
    await form(page).getByLabel('Datum der Fahrt').fill(dayFromToday(1))
    await saveForm(page)
    await expect(card(page, OWN_RIDE)).toHaveCount(0)
    await expect(saved(page)).toContainText(standsOn(1))
    await expect(saved(page)).toBeInViewport()

    // Deleted, it no longer stands there.
    await next(page)
    await card(page, OWN_RIDE).getByRole('button', { name: /^Fahrt öffnen/ }).click()
    const dialog = page.getByRole('dialog')
    await dialog.getByRole('button', { name: 'Löschen', exact: true }).click()
    await expect(saved(page)).toHaveCount(1)
    await dialog.getByRole('button', { name: 'Endgültig löschen' }).click()
    await expect(card(page, OWN_RIDE)).toHaveCount(0)
    await expect(saved(page)).toHaveCount(0)
  })

  test('a ride that is on another day and hidden by the filter as well is told with both', { tag: '@F09' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/dashboard')
    await show(page, 'Tag')
    await page.getByRole('button', { name: 'Offene Fahrten' }).click()
    await editFromPlan(page, OPEN_RIDE)
    await form(page).getByLabel('Datum der Fahrt').fill(dayFromToday(1))
    await form(page).getByRole('button', { name: 'Entwurf speichern' }).click()
    await expect(saved(page)).toContainText(`${standsOn(1)} Unter „Offene Fahrten“ ist sie nicht zu sehen.`)
  })

  test('the first date of a new series on another day is named', { tag: '@F09' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const dates = [3, 4].map(days => ride(50 + days, dayFromToday(days), '18:00', { nurUebersicht: false }))
    await page.route(url => url.pathname === '/api/v1/ride-series', route => route.fulfill({ json: { id: 7, initiativeId: 1, regel: {}, fahrten: dates, unveraendert: 0 } }))
    await page.goto('/dashboard')
    await show(page, 'Tag')
    await page.getByRole('button', { name: 'Fahrt', exact: true }).click()
    const form = page.getByRole('dialog', { name: 'Neue Fahrt erstellen' })
    await form.getByLabel('Datum der Fahrt').fill(dayFromToday(3))
    await form.getByLabel('Wiederholung', { exact: true }).selectOption('daily')
    await form.getByRole('spinbutton', { name: 'Anzahl Termine' }).fill('2')
    await form.getByRole('button', { name: 'Entwurf speichern' }).click()
    await expect(form).toHaveCount(0)
    await expect(saved(page)).toContainText(standsOn(3))
  })

  test('nothing is said about a ride whose form was closed before the answer', { tag: '@F09' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    let answer!: () => void
    const held = new Promise<void>(resolve => { answer = resolve })
    await page.route(isRides, async route => {
      if (route.request().method() !== 'POST') return route.fallback()
      await held
      return route.fulfill({ json: ride(50, dayFromToday(1), '18:00', { titel: 'Neue Fahrt', nurUebersicht: false }) })
    })
    await page.goto('/dashboard')
    await show(page, 'Tag')
    const open = () => page.getByRole('button', { name: 'Fahrt', exact: true }).click()
    const form = page.getByRole('dialog', { name: 'Neue Fahrt erstellen' })
    await open()
    await form.getByLabel('Datum der Fahrt').fill(dayFromToday(1))
    const late = page.waitForResponse(response => response.request().method() === 'POST' && isRides(new URL(response.url())))
    await form.getByRole('button', { name: 'Entwurf speichern' }).click()
    await form.getByRole('button', { name: 'Abbrechen' }).click()
    // Otherwise it would seem to be about the ride of the form that is open now.
    await open()
    answer()
    await (await late).finished()
    await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))))
    await form.getByRole('button', { name: 'Abbrechen' }).click()
    await expect(form).toHaveCount(0)
    await expect(saved(page)).toHaveCount(0)
  })

  const SERIES = { serieId: 5, serie: { regel: 'Woechentlich', intervall: 1, wochentage: null, ende: null, anzahl: 4 } }
  const newForm = (page: Page) => page.getByRole('dialog', { name: 'Neue Fahrt erstellen' })
  const openNewForm = (page: Page) => page.getByRole('button', { name: 'Fahrt', exact: true }).click()
  const changeFollowing = async (page: Page) => {
    await form(page).getByRole('radio', { name: 'Diesen und alle folgenden Termine ändern' }).check()
    await form(page).getByRole('button', { name: 'Ab diesem Termin übernehmen' }).click()
  }

  // Answers a request only when the test says so, and waits until the page has dealt with the answer.
  async function holdAnswer(page: Page, method: string, path: string, json: unknown) {
    let release!: () => void
    const held = new Promise<void>(resolve => { release = resolve })
    const isPath = (url: URL) => url.pathname === path
    await page.route(isPath, async route => {
      if (route.request().method() !== method) return route.fallback()
      await held
      return route.fulfill({ json })
    })
    return async () => {
      const reloaded = page.waitForResponse(response => response.request().method() === 'GET' && isRides(new URL(response.url())))
      release()
      await (await reloaded).finished()
      await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))))
    }
  }

  test('what a late answer says about a series stays until somebody has read it', { tag: '@F09' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    api.changeRide(1, SERIES, [])
    const answer = await holdAnswer(page, 'PUT', '/api/v1/rides/1/series', { id: 5, initiativeId: 1, regel: {}, fahrten: [], unveraendert: 2 })
    await page.route(isRides, route => route.request().method() === 'POST'
      ? route.fulfill({ json: ride(50, today(), '18:00', { titel: 'Neue Fahrt', nurUebersicht: false }) }) : route.fallback())
    const notice = page.getByRole('status').filter({ hasText: 'Die Serie wurde gespeichert. 2 Termine blieben unverändert' })
    await page.goto('/dashboard')
    await show(page, 'Tag')
    await editFromPlan(page)
    await changeFollowing(page)
    await form(page).getByRole('button', { name: 'Abbrechen' }).click()

    // It arrives behind the form of the next ride.
    await openNewForm(page)
    await answer()
    await newForm(page).getByRole('button', { name: 'Entwurf speichern' }).click()
    await expect(newForm(page)).toHaveCount(0)
    await expect(notice).toBeVisible()

    await card(page, OPEN_RIDE).getByRole('button', { name: /^Fahrt öffnen/ }).click()
    const day = page.getByRole('dialog')
    await day.getByRole('article').filter({ has: page.getByRole('heading', { name: OPEN_RIDE }) }).getByRole('button', { name: 'Löschen', exact: true }).click()
    await day.getByRole('button', { name: 'Endgültig löschen' }).click()
    await expect(card(page, OPEN_RIDE)).toHaveCount(0)
    await expect(notice).toHaveCount(1)
  })

  test('the late answer to a closed form does not take away what is said about the next ride', { tag: '@F09' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const answer = await holdAnswer(page, 'POST', '/api/v1/ride-series', { id: 7, initiativeId: 1, regel: {}, fahrten: [ride(51, dayFromToday(3), '18:00', {})], unveraendert: 0 })
    await page.route(isRides, route => route.request().method() === 'POST'
      ? route.fulfill({ json: ride(50, dayFromToday(1), '18:00', { nurUebersicht: false }) }) : route.fallback())
    await page.goto('/dashboard')
    await show(page, 'Tag')
    await openNewForm(page)
    await newForm(page).getByLabel('Wiederholung', { exact: true }).selectOption('daily')
    await newForm(page).getByRole('button', { name: 'Entwurf speichern' }).click()
    await newForm(page).getByRole('button', { name: 'Abbrechen' }).click()

    await openNewForm(page)
    await newForm(page).getByLabel('Datum der Fahrt').fill(dayFromToday(1))
    await newForm(page).getByRole('button', { name: 'Entwurf speichern' }).click()
    await expect(saved(page)).toContainText(standsOn(1))
    await answer()
    await expect(saved(page)).toContainText(standsOn(1))
  })

  test('a series with dates left out says as well that the filter hides the ride', { tag: '@F09' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    api.changeRide(3, SERIES, [])
    const taken = { ...buildRides()[2], ...SERIES, status: 'Zugewiesen', fahrerId: buildRides()[0].fahrerId, fahrerEingetragen: true }
    await page.route(url => url.pathname === '/api/v1/rides/3/series', route => route.fulfill({ json: { id: 5, initiativeId: 1, regel: {}, fahrten: [taken], unveraendert: 2 } }))
    await page.goto('/dashboard')
    await show(page, 'Tag')
    await page.getByRole('button', { name: 'Offene Fahrten' }).click()
    await editFromPlan(page, OPEN_RIDE)
    await changeFollowing(page)
    await expect(form(page)).toHaveCount(0)
    await expect(page.getByRole('status').filter({ hasText: 'Die Serie wurde gespeichert.' }))
      .toContainText('abgehakt sind. Unter „Offene Fahrten“ ist die Fahrt nicht zu sehen.')
  })

  // Without a word it would look as if nothing had been saved.
  for (const { name, unveraendert, days, text } of [
    { name: 'a new series', unveraendert: 0, days: 0, text: 'Die Serie wurde gespeichert. Die Ansicht ist nicht aktuell. Bitte lade die Seite neu.' },
    { name: 'a new series that begins on another day', unveraendert: 0, days: 3, text: 'Die Ansicht ist nicht aktuell. Bitte lade die Seite neu. Die Fahrt steht am ' },
    { name: 'a changed series with dates left out', unveraendert: 2, days: 0, text: '2 Termine blieben unverändert, weil sie einzeln geändert, abgeschlossen oder abgehakt sind. Die Ansicht ist nicht aktuell. Bitte lade die Seite neu.' },
  ]) {
    test(`${name} is said to be saved when the calendar cannot be loaded again`, { tag: '@F09' }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true, role: 'disponent' })
      api.changeRide(3, SERIES, [])
      let isDown = false
      const saved = [days, days + 1].map((day, index) => ride(50 + index, dayFromToday(day), '18:00', { nurUebersicht: false }))
      await page.route(url => /^\/api\/v1\/(ride-series|rides\/3\/series)$/.test(url.pathname), route => {
        isDown = true
        return route.fulfill({ json: { id: 5, initiativeId: 1, regel: {}, fahrten: saved, unveraendert } })
      })
      await page.route(isRides, route => isDown ? route.abort('internetdisconnected') : route.fallback())
      await page.goto('/dashboard')
      await show(page, 'Tag')
      if (unveraendert > 0) {
        await editFromPlan(page, OPEN_RIDE)
        await changeFollowing(page)
      } else {
        await openNewForm(page)
        await newForm(page).getByLabel('Datum der Fahrt').fill(dayFromToday(days))
        await newForm(page).getByLabel('Wiederholung', { exact: true }).selectOption('daily')
        await newForm(page).getByRole('button', { name: 'Entwurf speichern' }).click()
      }
      await expect(page.getByRole('dialog')).toHaveCount(0)
      const notice = page.getByRole('status').filter({ hasText: 'Die Serie wurde gespeichert.' })
      await expect(notice).toContainText(text)
      await expect(notice).toBeInViewport()
    })
  }

  // Closed while it was being saved, the form can no longer say that the server refused it.
  const refused = (page: Page) => page.getByRole('status').filter({ hasText: 'Nicht gespeichert' }).locator('> div')
  const longDay = (days: number) => standsOn(days).match(/am (.*) im/)![1]

  test('a new ride that is refused after its form was closed is not gone without a word', { tag: '@F09' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const answers: Array<() => void> = []
    await page.route(isRides, async route => {
      if (route.request().method() !== 'POST') return route.fallback()
      const isRental = route.request().postData()!.includes('rental')
      await new Promise<void>(resolve => { answers.push(resolve) })
      return isRental
        ? route.fulfill({ status: 409, json: { title: 'Mögliche Überschneidung', detail: 'Das Fahrzeug ist in diesem Zeitraum bereits belegt.', ueberschneidungen: [] } })
        : route.fulfill({ status: 400, json: 'Ein Fahrzeug muss ausgewählt werden.' })
    })
    await page.goto('/dashboard')
    for (const [days, type] of [[0, 'Standardfahrt'], [2, 'Vermietung']] as const) {
      await openNewForm(page)
      await newForm(page).getByLabel('Datum der Fahrt').fill(dayFromToday(days))
      await newForm(page).getByRole('button', { name: type }).click()
      await newForm(page).getByRole('button', { name: 'Entwurf speichern' }).click()
      await expect.poll(() => answers.length).toBe(days === 0 ? 1 : 2)
      await newForm(page).getByRole('button', { name: 'Abbrechen' }).click()
      await expect(newForm(page)).toHaveCount(0)
    }

    // The one arrives with nothing open, the other one behind the next form. Neither takes the place of the other.
    answers[0]()
    await expect(refused(page)).toHaveText([`Nicht gespeichert: Standardfahrt am ${longDay(0)}. Ein Fahrzeug muss ausgewählt werden.OK`])
    await expect(refused(page)).toBeInViewport()
    await openNewForm(page)
    answers[1]()
    await expect(refused(page)).toHaveCount(2)
    await expect(newForm(page).getByRole('alert')).toHaveCount(0)
    await newForm(page).getByRole('button', { name: 'Abbrechen' }).click()
    await expect(refused(page).last()).toContainText(`Nicht gespeichert: Vermietung am ${longDay(2)}. Das Fahrzeug ist in diesem Zeitraum bereits belegt.`)
    await expect(refused(page).last()).toBeInViewport()
    await expectMobileLayout(page)
    await refused(page).first().getByRole('button', { name: 'Hinweis schließen' }).click()
    await expect(refused(page)).toHaveCount(1)
  })

  test('a change that is refused after the form was closed is told until the form is opened again', { tag: ['@F09', '@F13'] }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    let answer = () => {}
    await page.route(url => url.pathname === '/api/v1/rides/3', async route => {
      if (route.request().method() === 'PUT') await new Promise<void>(resolve => { answer = resolve })
      return route.fallback()
    })
    await page.goto('/dashboard')
    await show(page, 'Tag')
    const saveAndClose = async (meanwhile: () => void) => {
      await editFromPlan(page, OPEN_RIDE)
      const asked = page.waitForRequest(request => request.method() === 'PUT')
      await form(page).getByRole('button', { name: 'Änderungen übernehmen' }).click()
      await asked
      await form(page).getByRole('button', { name: 'Abbrechen' }).click()
      await expect(form(page)).toHaveCount(0)
      meanwhile()
      answer()
    }

    await saveAndClose(() => api.changeRide(3, { bemerkung: 'Neu' }, [{ feld: 'Bemerkungen', alt: null, neu: null, fahrgast: null }]))
    await expect(refused(page)).toContainText(new RegExp(`Nicht gespeichert: ${OPEN_RIDE} am ${longDay(0)}, \\d\\d:\\d\\d Uhr\\. Diese Fahrt wurde inzwischen geändert\\.`))
    // The calendar shows the change of the other person.
    await expect(card(page, OPEN_RIDE)).toContainText('Neu')

    await saveAndClose(() => api.deleteRide(3))
    await expect(refused(page)).toHaveCount(1)
    await expect(refused(page)).toContainText('Diese Fahrt wurde inzwischen gelöscht.')
    await expect(card(page, OPEN_RIDE)).toHaveCount(0)
  })

  // The form was opened again before the answer to the first attempt arrived.
  test('a refused change is no longer told once the ride has been saved after all', { tag: ['@F09', '@F13'] }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    let refuse: (() => void) | null = null
    await page.route(url => url.pathname === '/api/v1/rides/3', async route => {
      if (route.request().method() !== 'PUT' || refuse) return route.fallback()
      await new Promise<void>(resolve => { refuse = resolve })
      return route.fulfill({ status: 400, json: 'Das Fahrzeug ist zu klein.' })
    })
    await page.goto('/dashboard')
    await show(page, 'Tag')
    await editFromPlan(page, OPEN_RIDE)
    await form(page).getByRole('button', { name: 'Änderungen übernehmen' }).click()
    await expect.poll(() => refuse).not.toBeNull()
    await form(page).getByRole('button', { name: 'Abbrechen' }).click()
    await editFromPlan(page, OPEN_RIDE)
    refuse!()
    await expect(refused(page)).toContainText('Das Fahrzeug ist zu klein.')

    await form(page).getByRole('button', { name: 'Änderungen übernehmen' }).click()
    await expect(form(page)).toHaveCount(0)
    await expect(refused(page)).toHaveCount(0)
  })

  // Saves the open ride twice. The first attempt is refused while the form is open for the second one.
  async function saveTwice(page: Page, first: string, second: string, meanwhile?: () => void) {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const answers: Array<() => void> = []
    await page.route(url => url.pathname === '/api/v1/rides/3', async route => {
      if (route.request().method() !== 'PUT') return route.fallback()
      const isFirst = answers.length === 0
      await new Promise<void>(resolve => { answers.push(resolve) })
      // What somebody else has changed meanwhile is refused by the mock itself.
      return isFirst && !meanwhile ? route.fulfill({ status: 400, json: 'Das Fahrzeug ist zu klein.' }) : route.fallback()
    })
    await page.goto('/dashboard')
    await show(page, 'Tag')
    const save = async (remark: string, count: number) => {
      await form(page).getByRole('textbox', { name: 'Bemerkungen' }).fill(remark)
      await form(page).getByRole('button', { name: 'Änderungen übernehmen' }).click()
      await expect.poll(() => answers.length).toBe(count)
    }
    await editFromPlan(page, OPEN_RIDE)
    await save(first, 1)
    await form(page).getByRole('button', { name: 'Abbrechen' }).click()
    meanwhile?.()
    await editFromPlan(page, OPEN_RIDE)
    answers[0]()
    await expect(refused(page)).toHaveCount(1)
    await save(second, 2)
    return answers[1]
  }

  test('a refused change is still told after another change of the ride has been saved', { tag: ['@F09', '@F13'] }, async ({ page }) => {
    const answer = await saveTwice(page, 'Rollstuhl mitnehmen', 'Bitte klingeln')
    answer()
    await expect(form(page)).toHaveCount(0)
    await expect(card(page, OPEN_RIDE)).toContainText('Bitte klingeln')
    await expect(refused(page)).toContainText('Das Fahrzeug ist zu klein.')
    await expect(refused(page)).toBeInViewport()
  })

  test('a refused change is over once it is saved, also if that form is closed too early as well', { tag: ['@F09', '@F13'] }, async ({ page }) => {
    const answer = await saveTwice(page, 'Rollstuhl mitnehmen', 'Rollstuhl mitnehmen')
    await form(page).getByRole('button', { name: 'Abbrechen' }).click()
    answer()
    await expect(card(page, OPEN_RIDE)).toContainText('Rollstuhl mitnehmen')
    await expect(refused(page)).toHaveCount(0)
  })

  // The form for the second attempt then starts with their driver.
  test('a refused change is over once it is saved, also if somebody else has changed the ride in between', { tag: ['@F09', '@F13'] }, async ({ page }) => {
    const answer = await saveTwice(page, 'Rollstuhl mitnehmen', 'Rollstuhl mitnehmen', () => {
      api.drivers.push({ ...api.drivers[0], fahrerId: 8, benutzerId: 4 })
      api.changeRide(3, { fahrerId: 8, fahrerEingetragen: true, status: 'Zugewiesen' }, [])
    })
    await expect(refused(page)).toContainText('Diese Fahrt wurde inzwischen geändert.')
    answer()
    await expect(form(page)).toHaveCount(0)
    await expect(card(page, OPEN_RIDE)).toContainText('Rollstuhl mitnehmen')
    await expect(refused(page)).toHaveCount(0)
  })

  // Two rides of the day have the same title.
  test('a refused new time names the ride as it still stands in the calendar', { tag: ['@F09', '@F13'] }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    let answer!: () => void
    const held = new Promise<void>(resolve => { answer = resolve })
    await page.route(url => url.pathname === '/api/v1/rides/3', async route => {
      if (route.request().method() !== 'PUT') return route.fallback()
      await held
      return route.fulfill({ status: 400, json: 'Das Fahrzeug ist zu klein.' })
    })
    await page.goto('/dashboard')
    await show(page, 'Tag')
    await editFromPlan(page, OPEN_RIDE)
    const time = `${await form(page).getByLabel('Abfahrt: Stunde').inputValue()}:${await form(page).getByLabel('Abfahrt: Minute').inputValue()}`
    expect(time).toMatch(/^1[56]:\d\d$/)
    await form(page).getByLabel('Abfahrt: Stunde').selectOption('14')
    await form(page).getByLabel('Datum der Fahrt').fill(dayFromToday(1))
    const asked = page.waitForRequest(request => request.method() === 'PUT')
    await form(page).getByRole('button', { name: 'Änderungen übernehmen' }).click()
    await asked
    await form(page).getByRole('button', { name: 'Abbrechen' }).click()
    answer()
    await expect(refused(page)).toContainText(`Nicht gespeichert: ${OPEN_RIDE} am ${longDay(0)}, ${time} Uhr. Das Fahrzeug ist zu klein.`)
  })

  // The server may have stored it.
  test('without a connection nobody says that the ride was not saved', { tag: '@F09' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    let answer!: () => void
    const held = new Promise<void>(resolve => { answer = resolve })
    await page.route(isRides, async route => {
      if (route.request().method() !== 'POST') return route.fallback()
      await held
      return route.abort('connectionreset')
    })
    await page.goto('/dashboard')
    await openNewForm(page)
    await newForm(page).getByRole('button', { name: 'Entwurf speichern' }).click()
    await newForm(page).getByRole('button', { name: 'Dialog schließen' }).click()
    answer()
    await expect(page.getByRole('status').filter({ hasText: `Standardfahrt am ${longDay(0)}: Keine Verbindung zum Server.` })).toBeInViewport()
    await expect(refused(page)).toHaveCount(0)
  })

  test('a ride that somebody else has deleted no longer stands in the calendar', { tag: ['@F09', '@F13'] }, async ({ page }) => {
    await openForm(page)
    await form(page).getByLabel('Datum der Fahrt').fill(dayFromToday(1))
    await saveForm(page)
    await expect(saved(page)).toContainText(standsOn(1))
    // The days before do not have it, and neither say so.
    await page.getByRole('button', { name: 'Vorheriger Zeitraum' }).click()
    await expect(plan(page)).toContainText('An diesem Tag ist keine Fahrt geplant.')
    await expect(saved(page)).toContainText(standsOn(1))

    api.deleteRide(1)
    await next(page)
    await next(page)
    await expect(plan(page)).toContainText('An diesem Tag ist keine Fahrt geplant.')
    await expect(saved(page)).toHaveCount(0)
  })

  test('another initiative starts without the message about a ride of the one before', { tag: '@F09' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'admin' })
    await page.route(isRides, route => route.request().method() === 'POST'
      ? route.fulfill({ json: ride(50, dayFromToday(1), '18:00', { nurUebersicht: false }) }) : route.fallback())
    await page.goto('/dashboard')
    await page.getByRole('button', { name: 'Fahrt', exact: true }).click()
    const form = page.getByRole('dialog', { name: 'Neue Fahrt erstellen' })
    await form.getByLabel('Datum der Fahrt').fill(dayFromToday(1))
    await form.getByRole('button', { name: 'Entwurf speichern' }).click()
    await expect(saved(page)).toContainText(standsOn(1))
    await page.getByRole('combobox', { name: /^Initiative/ }).selectOption('2')
    await expect(saved(page)).toHaveCount(0)
  })

  test('a new ride that the filter hides is not gone without a word', { tag: '@F09' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const added = ride(50, today(), '18:00', { titel: 'Neue Fahrt', status: 'Gespeichert', nurUebersicht: false })
    await page.route(isRides, route => route.request().method() === 'POST' ? route.fulfill({ json: added }) : route.fallback())
    await page.goto('/dashboard')
    await show(page, 'Tag')
    const saveDraft = async () => {
      await page.getByRole('button', { name: 'Fahrt', exact: true }).click()
      const form = page.getByRole('dialog', { name: 'Neue Fahrt erstellen' })
      await form.getByRole('button', { name: 'Entwurf speichern' }).click()
      await expect(form).toHaveCount(0)
    }

    await page.getByRole('button', { name: 'Offene Fahrten' }).click()
    await saveDraft()
    await expect(saved(page)).toContainText('Gespeichert: Unter „Offene Fahrten“ ist die Fahrt nicht zu sehen.')
    await page.getByRole('button', { name: 'Alle Fahrten' }).click()
    await expect(card(page, 'Neue Fahrt')).toBeVisible()
    await saveDraft()
    await expect(saved(page)).toHaveCount(0)
  })

  test('the buttons move a passenger, and form, plan and paper have the new order', { tag: '@F07' }, async ({ page }) => {
    await openForm(page)
    expect(await names(page)).toEqual(['Anna Testperson', 'Bernd Beispielmann-Mustermann', 'Clara Dritte'])
    await expect(form(page)).toContainText('Nach dem Speichern stehen die Fahrgäste nach Abholzeit.')
    await expect(moveButton(page, 1, 'oben')).toBeDisabled()
    await expect(moveButton(page, 3, 'unten')).toBeDisabled()

    // The focus stays on the button, so that pressing again goes on. At the end of the list nothing happens any more.
    await moveButton(page, 3, 'oben').click()
    await expect(moveButton(page, 2, 'oben')).toBeFocused()
    await expect(form(page).getByRole('status').filter({ hasText: 'Clara Dritte steht jetzt an Stelle 2 von 3.' })).toHaveCount(1)
    for (let press = 0; press < 3; press++) {
      await page.keyboard.press('Enter')
      await expect(moveButton(page, 1, 'oben')).toBeFocused()
      expect(await names(page)).toEqual(['Clara Dritte', 'Anna Testperson', 'Bernd Beispielmann-Mustermann'])
    }
    await expect(moveButton(page, 1, 'oben')).toBeInViewport({ ratio: 1 })
    await expect(form(page)).toContainText('Die neue Reihenfolge gilt nach dem Speichern')
    expect(await saveForm(page)).toEqual([[103, 1], [101, 2], [102, 3]])
    await expect(card(page, OWN_RIDE).getByRole('listitem')).toHaveText([/^1\. Clara Dritte/, /^2\. Anna Testperson/, /^3\. Bernd Beispielmann-Mustermann/])
    const print = await openPrintDialog(page)
    expect(await readPaper(page)).toMatch(/1\. Clara Dritte[\s\S]*2\. Anna Testperson[\s\S]*3\. Bernd Beispielmann-Mustermann/)
    await print.getByRole('button', { name: 'Schließen', exact: true }).click()

    // Opened again it is still there, and saving something else leaves it alone.
    await editFromPlan(page, OWN_RIDE)
    expect(await names(page)).toEqual(['Clara Dritte', 'Anna Testperson', 'Bernd Beispielmann-Mustermann'])
    await expect(form(page)).toContainText('Jemand hat die Reihenfolge von Hand geändert.')
    await form(page).getByPlaceholder('Telefonnummer', { exact: true }).first().fill('0170 999')
    expect(await saveForm(page)).toEqual([[103, null], [101, null], [102, null]])
  })

  test('another pickup time brings back the order of the pickup times', { tag: '@F07' }, async ({ page }) => {
    await openForm(page)
    await moveButton(page, 3, 'oben').click()
    await expect(form(page)).toContainText('Die neue Reihenfolge gilt nach dem Speichern, bis sich eine Abholzeit ändert oder jemand dazukommt.')
    await form(page).getByPlaceholder('Telefonnummer', { exact: true }).first().fill('0170 999')
    await expect(form(page)).toContainText('Die neue Reihenfolge gilt nach dem Speichern')

    await form(page).getByLabel('Abholung Fahrgast 1: Stunde').selectOption('10')
    await expect(form(page)).toContainText('Nach dem Speichern stehen die Fahrgäste nach Abholzeit.')
    expect((await saveForm(page)).map(([, place]) => place)).toEqual([null, null, null])
  })

  test('a double click moves a passenger once and hits nothing else', { tag: '@F07' }, async ({ page }) => {
    await openForm(page)
    const checked = form(page).getByRole('checkbox', { checked: true })
    const checkedBefore = await checked.count()
    await moveButton(page, 2, 'oben').dblclick()
    expect(await names(page)).toEqual(['Bernd Beispielmann-Mustermann', 'Anna Testperson', 'Clara Dritte'])
    await expect(checked).toHaveCount(checkedBefore)

    // What was said about the place is gone as soon as it is wrong.
    const message = form(page).getByRole('status').filter({ hasText: /steht jetzt an Stelle/ })
    await expect(message).toHaveText('Bernd Beispielmann-Mustermann steht jetzt an Stelle 1 von 3.')
    await page.waitForTimeout(500)
    await expect(moveButton(page, 1, 'oben')).toBeInViewport({ ratio: 1 })
    await form(page).getByRole('button', { name: 'Entfernen' }).nth(1).click()
    await expect(message).toHaveCount(0)
  })

  test('with the mouse a passenger can be dragged', { tag: '@F07' }, async ({ page, isMobile }) => {
    await openForm(page)
    test.skip(isMobile, 'by touch dragging would scroll, there are the buttons')
    const grips = form(page).getByTestId('passenger-grip')
    // The rows are high, so the form scrolls on the way. The browser starts dragging before that, and it only
    // accepts a drop after the mouse has moved over the row.
    const dragOver = async (from: number, target: Locator) => {
      await grips.nth(from).hover()
      const grip = (await grips.nth(from).boundingBox())!
      await page.mouse.down()
      await page.mouse.move(grip.x + 30, grip.y + 30, { steps: 3 })
      await target.hover()
      await target.hover({ position: { x: 5, y: 5 } })
      await expect(form(page).getByTestId('passenger-row').nth(from)).toHaveCSS('opacity', '0.6')
    }
    const drag = async (from: number, target: Locator) => {
      await dragOver(from, target)
      await page.mouse.up()
    }
    // A text field would take any text that is dropped on it.
    await page.evaluate(() => document.addEventListener('dragstart', event =>
      { document.body.dataset.dragged = [...event.dataTransfer!.types].join() }))
    const rows = form(page).getByTestId('passenger-row')
    await drag(0, rows.nth(1))
    expect(await names(page)).toEqual(['Bernd Beispielmann-Mustermann', 'Anna Testperson', 'Clara Dritte'])
    await drag(2, rows.nth(1))
    expect(await names(page)).toEqual(['Bernd Beispielmann-Mustermann', 'Clara Dritte', 'Anna Testperson'])
    expect(await page.evaluate(() => document.body.dataset.dragged)).toBe('application/x-fahrgast')
    // Dropped beside the list nothing moves, and nothing is written.
    const remarks = form(page).getByRole('textbox', { name: 'Bemerkungen' })
    const written = await remarks.inputValue()
    await drag(0, remarks)
    expect(await names(page)).toEqual(['Bernd Beispielmann-Mustermann', 'Clara Dritte', 'Anna Testperson'])
    await expect(remarks).toHaveValue(written)
    // In the gap above a passenger the place that is marked counts.
    await dragOver(0, rows.nth(1))
    const marked = (await rows.nth(1).boundingBox())!
    await page.mouse.move(marked.x + 5, marked.y - 6, { steps: 3 })
    await page.mouse.up()
    expect(await names(page)).toEqual(['Clara Dritte', 'Bernd Beispielmann-Mustermann', 'Anna Testperson'])

    expect(await saveForm(page)).toEqual([[103, 1], [102, 2], [101, 3]])
  })

  test('a single passenger has nothing to be moved', { tag: '@F07' }, async ({ page }) => {
    await openForm(page)
    for (const last of [3, 2]) await form(page).getByRole('button', { name: 'Entfernen' }).nth(last - 1).click()
    expect(await names(page)).toEqual(['Anna Testperson'])
    await expect(form(page).getByRole('button', { name: /^Fahrgast 1 nach/ })).toHaveCount(0)
    await expect(form(page)).not.toContainText('nach Abholzeit')
  })
})

test.describe('F10 printing the plan of a day', () => {
  test('the paper of the disposition has all rides or only the chosen ones', { tag: '@F10' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const draft = ride(40, today(), '18:00', { titel: 'Entwurf am Abend', status: 'Gespeichert' })
    await page.route(isRides, route => route.fulfill({ json: [...buildRides(), draft] }))
    await page.goto('/dashboard')
    await show(page, 'Tag')

    const dialog = await openPrintDialog(page)
    const all = await readPaper(page)
    for (const text of ['Testinitiative', '7 Fahrten', 'Stand: ', OWN_RIDE, 'Fahrer: Erika Beispiel', '1. Anna Testperson', `Fahrgäste 08:45 – 09:45 Uhr · ${OWN_RIDE}`,
      'Handy: 0151 2345678', 'Abholung 11:30 Uhr', 'Fahrt zur Tagespflege', '1 Entwurf ist nicht enthalten.', 'Enthält personenbezogene Daten.']) {
      expect(all).toContain(text)
    }
    // Neither the application nor a ride that may never take place.
    for (const text of ['Profil', 'Zugewiesen', 'Entwurf am Abend']) expect(all).not.toContain(text)

    await dialog.getByRole('radio', { name: 'Fahrer: Erika Beispiel (1)' }).check()
    const ofDriver = await readPaper(page)
    expect(ofDriver).toContain('Anna Testperson')
    expect(ofDriver).not.toContain('Fahrt zur Tagespflege')

    await dialog.getByRole('radio', { name: 'Ohne Fahrer (6)' }).check()
    const withoutDriver = await readPaper(page)
    expect(withoutDriver).toContain('Fahrt zur Tagespflege')
    expect(withoutDriver).not.toContain('Anna Testperson')
  })

  test('without personal data nobody can be recognized on the paper', { tag: '@F10' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/dashboard')
    await show(page, 'Tag')

    const dialog = await openPrintDialog(page)
    await dialog.getByRole('radio', { name: 'Fahrer: Erika Beispiel (1)' }).check()
    await dialog.getByRole('radio', { name: 'Ohne personenbezogene Daten' }).check()
    const paper = await readPaper(page)
    for (const text of ['Fahrten eines Fahrers', '08:45 – 09:45 Uhr · Standardfahrt', 'Fahrer: eingetragen', 'Fahrzeug: Bürgerbus 1', 'Fahrgäste: 2']) {
      expect(paper).toContain(text)
    }
    for (const text of ['Erika', 'Anna', 'Bernd', 'Dorfstraße', '0170', 'Klingel', 'Haustür', OWN_RIDE, 'personenbezogene']) {
      expect(paper).not.toContain(text)
    }
  })

  test('drivers print their own rides, and of the others only the overview', { tag: '@F10' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    await page.goto('/dashboard')
    await show(page, 'Tag')

    const dialog = await openPrintDialog(page)
    await expect(dialog.getByRole('radio', { name: 'Meine Fahrten (1)' })).toBeChecked()
    // Whose rides the others are is for the disposition.
    await expect(dialog.getByRole('radio', { name: /^Fahrer:/ })).toHaveCount(0)
    const own = await readPaper(page)
    expect(own).toContain('1. Anna Testperson')
    expect(own).not.toContain('Fahrt zur Tagespflege')

    await dialog.getByRole('radio', { name: 'Alle Fahrten (7)' }).check()
    const all = await readPaper(page)
    expect(all).toContain('1. Anna Testperson')
    expect(all).toContain('Fahrt zur Tagespflege')
  })

  test('what goes on paper is loaded again first', { tag: '@F10' }, async ({ page }) => {
    await page.addInitScript(() => { window.print = () => { document.title = `gedruckt ${document.title}` } })
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/dashboard')
    await show(page, 'Tag')
    await expect(card(page, OWN_RIDE)).toBeVisible()

    // Somebody else has changed the ride since the calendar was opened.
    api.changeRide(1, { startzeit: `${today()}T08:30:00` }, [])
    const dialog = await openPrintDialog(page)
    expect(await readPaper(page)).toContain('08:30 – 09:45 Uhr')
    await dialog.getByRole('button', { name: 'Drucken', exact: true }).click()
    await expect(page).toHaveTitle(/^gedruckt /)

    // Without a connection the paper is still useful, but says from when it is.
    await page.keyboard.press('Escape')
    await expect(sheet(page)).toHaveCount(0)
    await page.route(isRides, route => route.abort())
    await openPrintDialog(page)
    await expect(dialog.getByRole('alert')).toContainText('konnten nicht aktualisiert werden')
    expect(await readPaper(page)).toMatch(/Stand: \d{2}\.\d{2}\.\d{4}, \d{2}:\d{2} Uhr/)
  })

  test('a blocked vehicle is marked in the plan and on paper', { tag: ['@F10', '@F19'] }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const blockedFrom = (time: string) => [{ id: 900, fahrzeugId: 1, von: `${today()}T${time}:00`, bis: `${dayFromToday(1)}T00:00:00`, grund: 'Werkstatt' }]
    api.blockedPeriods = blockedFrom('16:00')
    await page.goto('/dashboard')
    await show(page, 'Tag')
    await expect(card(page, 'Fahrt zur Tagespflege')).toContainText('Fahrzeug gesperrt')
    await expect(plan(page).getByText('Fahrzeug gesperrt')).toHaveCount(1)
    await expectMobileLayout(page)

    // Somebody has blocked it for the rest of the day in the meantime. The reason is not for the paper.
    api.blockedPeriods = blockedFrom('12:30')
    const dialog = await openPrintDialog(page)
    const marks = async () => (await readPaper(page)).match(/Fahrzeug gesperrt/g)?.length
    expect(await marks()).toBe(5)
    await dialog.getByRole('radio', { name: 'Ohne personenbezogene Daten' }).check()
    expect(await marks()).toBe(5)
    expect(await readPaper(page)).not.toContain('Werkstatt')

    await dialog.getByRole('button', { name: 'Schließen', exact: true }).click()
    await page.route(url => url.pathname === '/api/v1/blocked-periods', route => route.fulfill({ status: 503 }))
    await openPrintDialog(page)
    await expect(dialog.getByRole('alert')).toContainText('Die Sperrzeiten konnten nicht aktualisiert werden.')
    expect(await marks()).toBe(5)
  })

  test('the print dialog does not come back by itself', { tag: '@F10' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    let fail!: () => void
    const held = new Promise<void>(resolve => { fail = resolve })
    await page.route(url => isRides(url) && url.searchParams.get('from') === dayFromToday(1), async route => {
      await held
      return route.fulfill({ status: 500 })
    })
    await page.goto('/dashboard')
    await show(page, 'Tag')
    await expect(card(page, OWN_RIDE)).toBeVisible()
    await next(page)
    await plan(page).getByRole('button', { name: 'Drucken' }).click()
    const dialog = page.getByRole('dialog', { name: 'Tagesplan drucken' })
    await expect(dialog).toBeVisible()

    fail()
    await expect(page.getByRole('alert')).toBeVisible()
    await expect(dialog).toHaveCount(0)
    await page.getByRole('button', { name: 'Vorheriger Zeitraum' }).click()
    await expect(card(page, OWN_RIDE)).toBeVisible()
    await expect(dialog).toHaveCount(0)
  })

  test('outside of the dialog the page prints as before', { tag: '@F10' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/dashboard')
    await show(page, 'Tag')
    await expect(card(page, OWN_RIDE)).toBeVisible()

    await page.emulateMedia({ media: 'print' })
    await expect(card(page, OWN_RIDE)).toBeVisible()
    await expect(sheet(page)).toHaveCount(0)
  })
})

test.describe('the own rides', () => {
  const ownRides = (page: Page) => page.getByRole('button', { name: 'Meine Fahrten', exact: true })

  // A second role adds rights and takes none away.
  for (const { roles, isOffered } of [{ roles: ['disponent', 'fahrer'], isOffered: true }, { roles: ['disponent'], isOffered: false }]) {
    test(`${isOffered ? 'can be picked out' : 'are not offered'} with the roles ${roles.join(' and ')}`, { tag: ['@F02', '@F10'] }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true, role: 'disponent' })
      await page.route(url => url.pathname === '/api/v1/users/me', route => route.fulfill({ json: { ...driver, roles, activeRole: 'disponent' } }))
      await page.goto('/dashboard')
      await show(page, 'Tag')
      await expect(card(page, OWN_RIDE)).toBeVisible()
      await expect(plan(page).getByRole('article')).not.toHaveCount(1)

      await expect(ownRides(page)).toHaveCount(isOffered ? 1 : 0)
      if (!isOffered) return
      await ownRides(page).click()
      await expect(ownRides(page)).toHaveAttribute('aria-pressed', 'true')
      await expect(plan(page).getByRole('article')).toHaveCount(1)
      await expect(card(page, OWN_RIDE)).toBeVisible()
    })
  }

  test('are not those of somebody with the same name', { tag: ['@F10', '@F18'] }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    api.drivers.push({ ...api.drivers[0], fahrerId: 8, benutzerId: 4 })
    api.changeRide(3, { fahrerId: 8, fahrerEingetragen: true, status: 'Zugewiesen', nurUebersicht: false }, [])
    await page.route(url => url.pathname === '/api/v1/users/me', route => route.fulfill({ json: { ...driver, roles: ['disponent', 'fahrer'], activeRole: 'disponent' } }))
    await page.goto('/dashboard')
    await show(page, 'Tag')
    await expect(card(page, 'Fahrt zur Tagespflege')).toContainText('Erika Beispiel')
    await card(page, 'Fahrt zur Tagespflege').getByRole('button', { name: /^Fahrt öffnen/ }).click()
    const day = page.getByRole('dialog')
    await day.getByRole('button', { name: 'Fahrer', exact: true }).click()
    const giveBackIn = (title: string) => day.getByRole('article').filter({ has: page.getByRole('heading', { name: title }) }).getByRole('button', { name: 'Abmelden' })
    await expect(giveBackIn(OWN_RIDE)).toHaveCount(1)
    await expect(giveBackIn('Fahrt zur Tagespflege')).toHaveCount(0)
    await page.keyboard.press('Escape')

    await ownRides(page).click()
    await expect(plan(page).getByRole('article')).toHaveCount(1)
    await expect(card(page, OWN_RIDE)).toBeVisible()
  })

  // Only the name of the driver comes from this list, not whose ride it is.
  test('are there without the names of the drivers, and it says that these could not be loaded', { tag: ['@F10', '@F18', '@F20'] }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    await page.route(url => url.pathname === '/api/v1/drivers', route => route.fulfill({ status: 500, json: {} }))
    await page.goto('/dashboard')

    await expect(page.getByRole('alert')).toHaveText(
      'Die Angaben zu den Fahrern konnten nicht geladen werden. Deshalb fehlen im Kalender Namen und Abwesenheiten. Bitte die Seite neu laden.')
    await expectMobileLayout(page)
    await ownRides(page).click()
    await show(page, 'Tag')
    await expect(plan(page).getByRole('article')).toHaveCount(1)
    await card(page, OWN_RIDE).getByRole('button', { name: /^Fahrt öffnen/ }).click()
    await expect(page.getByRole('dialog').getByRole('button', { name: 'Abmelden' })).toBeVisible()
  })
})

test.describe('F11 rides as a file for the own calendar', () => {
  const ownRidesButton = (page: Page) => page.getByRole('button', { name: 'Meine Fahrten in den Kalender' })
  const rideButton = (page: Page, title: string) => page.getByRole('dialog').getByRole('button', { name: `In den Kalender: ${title}` })

  async function save(page: Page, button: Locator) {
    const [download] = await Promise.all([page.waitForEvent('download'), button.click()])
    const content = await readFile(await download.path(), 'utf8')
    return { fileName: download.suggestedFilename(), rides: content.match(/(?<=UID:fahrt-)\d+/g) }
  }

  const openDay = async (page: Page, title: string) => {
    await show(page, 'Tag')
    await card(page, title).getByRole('button').first().click()
    await expect(page.getByRole('dialog')).toBeVisible()
  }

  test('drivers save all own rides, or one of them', { tag: '@F11' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    await page.goto('/dashboard')

    expect(await save(page, ownRidesButton(page))).toEqual({ fileName: 'buergerbus-meine-fahrten.ics', rides: ['1'] })
    await expect(page.getByRole('status').filter({ hasText: 'Die Kalenderdatei mit deinen Fahrten ab heute ist heruntergeladen.' })).toBeVisible()
    await expectMobileLayout(page)

    await openDay(page, OWN_RIDE)
    expect(await save(page, rideButton(page, OWN_RIDE))).toEqual({ fileName: 'buergerbus-fahrt-1.ics', rides: ['1'] })
    await expect(page.getByRole('dialog').getByRole('status')).toContainText('Die Kalenderdatei ist heruntergeladen.')
    // In the calendar of a driver the ride of somebody else would look like an own one.
    await expect(page.getByRole('dialog').getByRole('button', { name: /^In den Kalender/ })).toHaveCount(1)
    await expectMobileLayout(page)
  })

  test('without own rides nothing is saved', { tag: '@F11' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    api.changeRide(1, { fahrerId: null, fahrerEingetragen: false }, [])
    await page.goto('/dashboard')

    let hasDownload = false
    page.on('download', () => { hasDownload = true })
    await ownRidesButton(page).click()

    await expect(page.getByText('Du bist ab heute für keine Fahrt eingetragen.')).toBeVisible()
    expect(hasDownload).toBe(false)
  })

  test('the disposition saves every ride that is planned, but no draft', { tag: '@F11' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    // As from the server: the disposition gets every ride in full.
    for (const id of [2, 3, 4, 5, 6, 7]) api.changeRide(id, { nurUebersicht: false }, [])
    api.changeRide(3, { status: 'Gespeichert' }, [])
    await page.goto('/dashboard')

    await openDay(page, OWN_RIDE)
    await expect(ownRidesButton(page)).toHaveCount(0)
    await expect(page.getByRole('dialog').getByRole('button', { name: /^In den Kalender/ })).toHaveCount(6)
    await expect(rideButton(page, 'Fahrt zur Tagespflege')).toHaveCount(0)
    expect((await save(page, rideButton(page, OWN_RIDE))).rides).toEqual(['1'])
    await expectMobileLayout(page)
  })

  test('a ride that is gone is explained in the day', { tag: '@F11' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/dashboard')
    await openDay(page, OWN_RIDE)

    api.deleteRide(1)
    await rideButton(page, OWN_RIDE).click()

    await expect(page.getByRole('dialog').getByRole('alert')).toHaveText('Fahrt wurde nicht gefunden.')
    await expect(page.getByRole('dialog').getByRole('heading', { name: OWN_RIDE })).toHaveCount(0)
    // The button is gone with its ride, the focus stays in the day.
    await expect(page.getByRole('dialog')).toBeFocused()
  })

  test('a ride that somebody else drives by now is not saved', { tag: '@F11' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    await page.goto('/dashboard')
    await openDay(page, OWN_RIDE)
    let hasDownload = false
    page.on('download', () => { hasDownload = true })

    api.changeRide(1, { fahrerId: null, nurUebersicht: true, teilnehmer: [] }, [])
    await rideButton(page, OWN_RIDE).click()

    await expect(page.getByRole('dialog').getByRole('alert')).toHaveText('Du bist für diese Fahrt nicht als Fahrer eingetragen.')
    await expect(rideButton(page, OWN_RIDE)).toHaveCount(0)
    expect(hasDownload).toBe(false)
  })

  test('guests are not offered a file', { tag: '@F11' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'gast' })
    await page.goto('/dashboard')

    await expect(page.getByRole('button', { name: 'Mietanfrage stellen' })).toBeVisible()
    await expect(ownRidesButton(page)).toHaveCount(0)
  })
})
