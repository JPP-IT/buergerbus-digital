import { expect, test, type Locator, type Page, type Route } from '@playwright/test'

import { expectMobileLayout, findHorizontalOverflow, MIN_TARGET_PX } from './layout'
import {
  buildRides, colleague, dayFromToday, driver, furtherDrivers, loginRejected, mockApi, password, rentalRequest, ride, targetAddress, today, type MockApi,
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

// As a notice names a ride of today: several of a day can have the same title.
const rideOfToday = (title: string, time: string) =>
  `${title} am ${new Intl.DateTimeFormat('de-DE', { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' }).format(new Date(`${today()}T12:00:00`))}, ${time} Uhr`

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

  const isCalendar = (url: URL) => url.pathname.endsWith('/DashboardPage.tsx')

  test('the calendar is loaded before somebody signs in', { tag: '@P6' }, async ({ page }) => {
    api = await mockApi(page)
    const calendar = page.waitForResponse(response => isCalendar(new URL(response.url())))
    await page.goto('/')

    await expect(page.getByRole('heading', { name: 'Login' })).toBeVisible()
    expect((await calendar).ok()).toBe(true)
    await expect(page).not.toHaveURL(/\/dashboard$/)
  })

  // How often the page itself was loaded.
  function countPages(page: Page) {
    const count = { pages: 0 }
    page.on('request', request => { if (request.isNavigationRequest()) count.pages += 1 })
    return count
  }

  // Like a browser that remembers a file it could not load until the page is loaded again. Not all of them do.
  for (const start of ['/', '/dashboard']) {
    test(`the calendar appears although it could not be loaded ahead: ${start}`, { tag: '@P6' }, async ({ page }) => {
      api = await mockApi(page, { signedIn: start === '/dashboard' })
      const count = countPages(page)
      await page.route(isCalendar, route => count.pages < 2 ? route.abort() : route.fallback())
      const failed = page.waitForEvent('requestfailed', request => isCalendar(new URL(request.url())))
      await page.goto(start)
      await failed

      if (start === '/') {
        await page.getByLabel('E-Mail-Adresse').fill(driver.email)
        await page.getByLabel('Passwort', { exact: true }).fill(password)
        await page.getByRole('button', { name: 'Login', exact: true }).click()
      }

      await expect(page.getByRole('button', { name: 'Tag', exact: true })).toBeVisible()
      await expect(page).toHaveURL(/\/dashboard$/)
    })
  }

  test('a calendar that never loads does not reload the page over and over', { tag: '@P6' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    await page.route(isCalendar, route => route.abort())
    const count = countPages(page)
    await page.goto('/dashboard')

    await expect(page.getByRole('alert')).toContainText('Die Seite konnte nicht geladen werden')
    expect(count.pages).toBe(2)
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

  // As it was stored: setting a password keeps blanks at the ends as well.
  test('the password reaches the server exactly as typed', { tag: '@F01' }, async ({ page }) => {
    api = await mockApi(page)
    await page.goto('/')
    await page.getByLabel('E-Mail-Adresse').fill(driver.email)
    await page.getByLabel('Passwort', { exact: true }).fill(' lila Kaktus ')

    const sent = page.waitForRequest(request => request.url().endsWith('/api/v1/auth/login'))
    await page.getByRole('button', { name: 'Login', exact: true }).click()

    expect((await sent).postDataJSON()).toEqual({ email: driver.email, password: ' lila Kaktus ' })
  })
})

test.describe('F01 several tabs and outages', () => {
  const calendar = (tab: Page) => tab.getByRole('button', { name: 'Tag', exact: true })
  const loginButton = (tab: Page) => tab.getByRole('button', { name: 'Login', exact: true })

  // All tabs of a browser share one login.
  async function openTwoTabs(page: Page) {
    api = await mockApi(page, { signedIn: true })
    const other = await page.context().newPage()
    await mockApi(other, { signedIn: true })
    for (const tab of [page, other]) {
      await tab.goto('/dashboard')
      await expect(calendar(tab)).toBeVisible()
    }
    return other
  }

  test('working in one tab keeps the unused one signed in, until nobody works anymore', { tag: '@F01' }, async ({ page }) => {
    await page.clock.install()
    const unused = await openTwoTabs(page)

    await page.clock.fastForward('20:00')
    await page.keyboard.press('Shift')
    await page.clock.fastForward('15:00')
    await expect(calendar(unused)).toBeVisible()
    await page.keyboard.press('Shift')
    await expect(calendar(page)).toBeVisible()

    await page.clock.fastForward('31:00')
    await expect(loginButton(unused)).toBeVisible()
    await expect(loginButton(page)).toBeVisible()
  })

  test('signing out ends the other tabs at once', { tag: '@F01' }, async ({ page }) => {
    const other = await openTwoTabs(page)

    await page.getByRole('button', { name: 'Navigation öffnen' }).click()
    await page.getByRole('button', { name: 'Abmelden' }).click()

    await expect(loginButton(other)).toBeVisible()
    await expect(other.getByText('Die Anmeldung wurde in einem anderen Tab beendet.')).toBeVisible()
  })

  // An access token with only what the browser reads.
  const tokenOf = (id: number) => `x.${Buffer.from(JSON.stringify({
    'http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier': String(id), name: 'Jörg Test',
  })).toString('base64url')}.x`

  // Somebody else signed in to the same browser. What this tab shows still belongs to the person before.
  test('a tab does not save in the name of somebody else', { tag: '@F01' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    let current = tokenOf(driver.id)
    let saves = 0
    await page.route(url => url.pathname === '/api/v1/auth/refresh', route => route.fulfill({ json: { token: current } }))
    await page.route(url => url.pathname === `/api/v1/users/${driver.id}`, route => {
      if (route.request().headers().authorization !== `Bearer ${current}`) return route.fulfill({ status: 401 })
      saves += 1
      return route.fulfill({ json: driver })
    })
    await page.goto('/profil')
    await expect(page.getByLabel('E-Mail-Adresse')).toHaveValue(driver.email)

    await page.getByRole('button', { name: 'Speichern', exact: true }).click()
    await expect.poll(() => saves).toBe(1)
    current = tokenOf(driver.id + 1)
    await page.getByRole('button', { name: 'Speichern', exact: true }).click()

    await expect(loginButton(page)).toBeVisible()
    expect(saves).toBe(1)
  })

  test('a short outage signs nobody out', { tag: '@F01' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    let outage = false
    let saves = 0
    await page.route(url => url.pathname === '/api/v1/auth/refresh', route =>
      outage ? route.fulfill({ status: 500 }) : route.fulfill({ json: { token: 'test-token' } }))
    await page.route(url => url.pathname === `/api/v1/users/${driver.id}`, route => {
      if (outage) return route.fulfill({ status: 401 })
      saves += 1
      return route.fulfill({ json: driver })
    })
    await page.goto('/profil')
    const phone = page.getByLabel('Telefonnummer')
    await phone.fill('+49 000 123')

    outage = true
    await page.getByRole('button', { name: 'Speichern', exact: true }).click()
    await expect(page.getByText('Bitte versuche es in ein paar Minuten noch einmal.')).toBeVisible()
    await expect(phone).toHaveValue('+49 000 123')

    outage = false
    await page.getByRole('button', { name: 'Speichern', exact: true }).click()
    await expect.poll(() => saves).toBe(1)
  })

  // Without signing out: the first tab is loaded again during an outage and asks for a new login.
  test('somebody else signing in ends the tabs of the person before', { tag: '@F01' }, async ({ page }) => {
    const other = await openTwoTabs(page)
    const next = { ...driver, id: driver.id + 1, email: 'naechste@example.invalid' }
    await page.route(url => url.pathname === '/api/v1/auth/refresh', route => route.fulfill({ status: 503 }))
    await page.route(url => url.pathname === '/api/v1/auth/login', route =>
      route.fulfill({ json: { success: true, message: '', user: next, token: 'next-token' } }))
    await page.reload()
    await page.getByLabel('E-Mail-Adresse').fill(next.email)
    await page.getByLabel('Passwort', { exact: true }).fill(password)
    await loginButton(page).click()
    await expect(calendar(page)).toBeVisible()

    await expect(loginButton(other)).toBeVisible()
  })

  // The settings are loaded once more before they are saved, and saved also when that fails.
  test('settings are not saved in the name of somebody else', { tag: '@F01' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    const settings = {
      temporaryParticipantRetentionDays: 30, inactivePassengerRetentionDays: 365, enableDriverAssignmentEmails: true,
      enableSelfRegistrationEmails: true, defaultRideDurationMinutes: 60, showDashboardNotifications: true,
      maxEmailAttempts: 5, emailHistoryRetentionDays: 90, maxEmailsPerMinute: 30, enableEmailHistoryCleanup: true,
      auditLogRetentionDays: 365, notificationRetentionDays: 90, updatedAtUtc: '2026-12-01T00:00:00Z',
    }
    let current = tokenOf(driver.id)
    let saves = 0
    await page.route(url => url.pathname === '/api/v1/auth/refresh', route => route.fulfill({ json: { token: current } }))
    await page.route(url => url.pathname === '/api/v1/users/me', route =>
      route.fulfill({ json: { ...driver, roles: ['admin'], activeRole: 'admin' } }))
    await page.route(url => url.pathname === '/api/v1/admin/settings', route => {
      if (route.request().headers().authorization !== `Bearer ${current}`) return route.fulfill({ status: 401 })
      if (route.request().method() === 'PUT') saves += 1
      return route.fulfill({ json: settings })
    })
    await page.goto('/admin/einstellungen')
    await page.getByLabel('Standardfahrtdauer (Minuten)').fill('90')

    current = tokenOf(driver.id + 1)
    await page.getByRole('button', { name: 'Speichern', exact: true }).click()

    await expect(loginButton(page)).toBeVisible()
    await page.waitForTimeout(500)
    expect(saves).toBe(0)
  })

  test('signing out ends a tab that is still loading its profile', { tag: '@F01' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    const other = await page.context().newPage()
    await mockApi(other, { signedIn: true })
    await page.goto('/dashboard')
    await expect(calendar(page)).toBeVisible()
    let answer!: () => void
    const allowed = new Promise<void>(resolve => { answer = resolve })
    await other.route(url => url.pathname === '/api/v1/users/me', async route => { await allowed; return route.fulfill({ status: 500 }) })
    const asked = other.waitForRequest(request => new URL(request.url()).pathname === '/api/v1/users/me')
    await other.goto('/dashboard')
    await asked

    await page.getByRole('button', { name: 'Navigation öffnen' }).click()
    await page.getByRole('button', { name: 'Abmelden' }).click()
    await expect(loginButton(other)).toBeVisible()

    const late = other.waitForResponse(response => new URL(response.url()).pathname === '/api/v1/users/me')
    answer()
    await settled(other, late)
    await expect(other.getByText('Die Anmeldung wurde in einem anderen Tab beendet.')).toBeVisible()
  })

  test('signing out without the server also ends a tab that is still renewing its login', { tag: '@F01' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    const other = await page.context().newPage()
    await mockApi(other, { signedIn: true })
    await page.goto('/dashboard')
    await expect(calendar(page)).toBeVisible()
    let answer!: () => void
    const allowed = new Promise<void>(resolve => { answer = resolve })
    await other.route(url => url.pathname === '/api/v1/auth/refresh', async route => { await allowed; return route.fallback() })
    const asked = other.waitForRequest(request => new URL(request.url()).pathname === '/api/v1/auth/refresh')
    await other.goto('/dashboard')
    await asked

    await page.route(url => url.pathname === '/api/v1/auth/logout', route => route.fulfill({ status: 500 }))
    await page.getByRole('button', { name: 'Navigation öffnen' }).click()
    await page.getByRole('button', { name: 'Abmelden' }).click()
    await expect(page.getByText('Das Abmelden ist noch nicht abgeschlossen.')).toBeVisible()
    answer()

    await expect(loginButton(other)).toBeVisible()
  })

  test('a failed reload of the profile signs nobody out and leaves no message behind', { tag: '@F01' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    const go = (path: string) => page.evaluate(target => {
      history.pushState({}, '', target)
      dispatchEvent(new PopStateEvent('popstate'))
    }, path)
    await page.goto('/profil')
    await expect(page.getByLabel('E-Mail-Adresse')).toHaveValue(driver.email)
    await page.route(url => url.pathname === '/api/v1/users/me', route => route.fulfill({ status: 500 }), { times: 1 })

    const reload = page.waitForResponse(response => new URL(response.url()).pathname === '/api/v1/users/me')
    await page.getByRole('button', { name: 'Speichern', exact: true }).click()
    await settled(page, reload)
    await expect(page.getByText('Profil wurde gespeichert.')).toBeVisible()

    await go('/dashboard')
    await expect(calendar(page)).toBeVisible()
    await go('/profil')
    await expect(page.getByLabel('E-Mail-Adresse')).toHaveValue(driver.email)
    await expect(page.getByText('Profil konnte nicht geladen werden.')).toBeHidden()
  })

  for (const days of [2, 40]) {
    test(`a clock that was ${days} days ahead does not keep anybody signed in`, { tag: '@F01' }, async ({ page }) => {
      await page.clock.install()
      api = await mockApi(page, { signedIn: true })
      await page.addInitScript(ahead => localStorage.setItem('bb:last-activity', String(Date.now() + ahead)), days * 24 * 60 * 60 * 1000)
      await page.goto('/dashboard')
      await expect(calendar(page)).toBeVisible()

      await page.keyboard.press('Shift')
      await page.clock.fastForward('31:00')

      await expect(loginButton(page)).toBeVisible()
    })
  }

  test('the first input after a long sleep of the computer asks for a new login', { tag: '@F01' }, async ({ page }) => {
    await page.clock.install()
    api = await mockApi(page, { signedIn: true })
    await page.goto('/dashboard')
    await expect(calendar(page)).toBeVisible()
    await page.keyboard.press('Shift')

    // Only the clock moves on, no timer runs.
    await page.clock.setSystemTime(new Date(Date.now() + 14 * 60 * 60 * 1000))
    await page.keyboard.press('Shift')

    await expect(loginButton(page)).toBeVisible()
  })

  test('coming back the next day does not count as a long break', { tag: '@F01' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    await page.addInitScript(() => localStorage.setItem('bb:last-activity', String(Date.now() - 14 * 60 * 60 * 1000)))
    await page.goto('/dashboard')
    await expect(calendar(page)).toBeVisible()

    await page.keyboard.press('Shift')

    await page.waitForTimeout(300)
    await expect(calendar(page)).toBeVisible()
  })
})

test.describe('F15 password pages', () => {
  // The same page opens for every invitation: eye buttons and the way back are large enough to tap.
  test('setting a new password fits the screen', { tag: '@F15' }, async ({ page }) => {
    api = await mockApi(page)
    await page.goto('/reset-password#token=test-token')

    const password = page.getByLabel('Neues Passwort', { exact: true })
    await password.fill('lila Kaktus Dachboden')
    await page.getByRole('button', { name: 'Passwort anzeigen' }).click()
    await expect(password).toHaveAttribute('type', 'text')
    await expect(page.getByRole('link', { name: 'Zurück zum Login' })).toBeVisible()
    await expectMobileLayout(page)
  })

  // Mails sent before the token moved behind "#" are still in the mailbox.
  for (const link of ['/konto-aktivieren#token=a_b-c', '/konto-aktivieren?token=a_b-c']) {
    test(`the token of ${link} reaches the server only when the password is set`, { tag: '@F01' }, async ({ page }) => {
      api = await mockApi(page)
      const requests: string[] = []
      page.on('request', request => requests.push(request.url()))
      await page.route(url => url.pathname === '/api/v1/auth/reset-password', route =>
        route.fulfill({ json: { message: 'ok' } }))
      await page.goto(link)
      await page.getByLabel('Neues Passwort', { exact: true }).fill('lila Kaktus Dachboden')
      await page.getByLabel('Passwort wiederholen', { exact: true }).fill('lila Kaktus Dachboden')

      const sent = page.waitForRequest(request => request.url().endsWith('/api/v1/auth/reset-password'))
      await page.getByRole('button', { name: 'Konto aktivieren' }).click()

      expect((await sent).postDataJSON()).toEqual({ token: 'a_b-c', newPassword: 'lila Kaktus Dachboden' })
      if (link.includes('#')) expect(requests.filter(url => url.split('#')[0].includes('a_b-c'))).toEqual([])
    })
  }

  test('a new password needs eight characters and counts exactly as typed', { tag: '@F01' }, async ({ page }) => {
    api = await mockApi(page)
    await page.route(url => url.pathname === '/api/v1/auth/reset-password', route =>
      route.fulfill({ json: { message: 'ok' } }))
    await page.goto('/reset-password#token=test-token')
    const typePassword = async (value: string) => {
      await page.getByLabel('Neues Passwort', { exact: true }).fill(value)
      await page.getByLabel('Passwort wiederholen', { exact: true }).fill(value)
    }
    await expect(page.getByText('mindestens 8 Zeichen')).toBeVisible()

    await typePassword('kq7#Tz4')
    await page.getByRole('button', { name: 'Passwort speichern' }).click()
    await expect(page.getByText('Das Passwort muss mindestens 8 Zeichen lang sein.')).toBeVisible()

    // The server names the reason, and the page keeps the link for the next try.
    const tooEasy = 'Dieses Passwort ist leicht zu erraten.'
    await page.route(url => url.pathname === '/api/v1/auth/reset-password', route => route.fulfill({ status: 400, json: tooEasy }), { times: 1 })
    await typePassword('Passwort1!')
    await page.getByRole('button', { name: 'Passwort speichern' }).click()
    await expect(page.getByText(tooEasy)).toBeVisible()

    await typePassword(' lila Kaktus ')
    const sent = page.waitForRequest(request => request.url().endsWith('/api/v1/auth/reset-password'))
    await page.getByRole('button', { name: 'Passwort speichern' }).click()
    expect((await sent).postDataJSON()).toEqual({ token: 'test-token', newPassword: ' lila Kaktus ' })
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
    const timeline = page.getByRole('region', { name: 'Zeitleiste' })
    await expect(timeline.getByRole('button', { name: new RegExp(OWN_RIDE) })).toBeVisible()
    // The day opens shortly before the first ride (08:45), not at midnight.
    await expect(page.getByText('08:00', { exact: true })).toBeInViewport()
    await expect(page.getByText('01:00', { exact: true })).not.toBeInViewport()
    await expectMobileLayout(page)
  })

  test('a long link in a notice stays on the screen', { tag: '@F15' }, async ({ page }) => {
    const link = 'https://example.invalid/hinweise/fahrplan/winter/eine-sehr-lange-adresse-ohne-leerzeichen-die-nicht-umbricht'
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

test.describe('F19 blocked vehicles', () => {
  const vehicle = 'Bürgerbus 1 (XX-BB 101)'
  const wholeDay = (day: string, grund: string | null = 'Werkstatt') => ({ id: 900, fahrzeugId: 1, von: `${day}T00:00:00`, bis: `${nextDay(day)}T00:00:00`, grund })
  const shortDate = (day: string) => day.split('-').reverse().join('.')

  function nextDay(day: string) {
    const [year, month, date] = day.split('-').map(Number)
    return new Date(Date.UTC(year, month - 1, date + 1)).toISOString().slice(0, 10)
  }

  // The tab of the only vehicle.
  async function openBlockedPeriods(page: Page) {
    await page.route(url => /^\/api\/v1\/vehicles\/1\/(maintenance|damages)$/.test(url.pathname), route => route.fulfill({ json: [] }))
    await page.route(url => url.pathname === '/api/v1/initiatives/options', route => route.fulfill({ json: [{ id: 1, name: 'Testinitiative' }] }))
    await page.goto('/fahrzeuginfos')
    await page.getByRole('checkbox').or(page.getByRole('button', { name: 'Details' })).filter({ visible: true }).first().click()
    await page.getByRole('button', { name: /bearbeiten/i }).filter({ visible: true }).first().click()
    const dialog = page.getByRole('dialog', { name: 'Fahrzeugdaten bearbeiten' })
    await dialog.getByRole('button', { name: 'Sperrzeiten' }).click()
    // The page behind it is none of the core views of F15.
    await page.addStyleTag({ content: 'main > :not(:has([role=dialog])) { visibility: hidden }' })
    return dialog
  }

  test('the disposition blocks a vehicle, changes and deletes the period', { tag: '@F19' }, async ({ page }) => {
    const [first, last] = [dayFromToday(1), dayFromToday(2)]
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const dialog = await openBlockedPeriods(page)
    const list = dialog.getByRole('region', { name: 'Eingetragene Sperrzeiten' })
    await expect(list).toContainText('Keine Sperrzeiten eingetragen.')
    await expectMobileLayout(page)

    await dialog.getByLabel('Gesperrt von').fill(first)
    await expect(dialog.getByLabel('Letzter Tag')).toHaveValue(first)
    await dialog.getByLabel('Letzter Tag').fill(last)
    await dialog.getByRole('button', { name: 'Sperrzeit eintragen' }).click()
    await expect(dialog.getByRole('alert')).toHaveText('Bitte gib an, warum das Fahrzeug gesperrt ist.')
    await dialog.getByLabel('Grund').fill('Werkstatt')
    await dialog.getByRole('button', { name: 'Sperrzeit eintragen' }).click()

    await expect(list.getByRole('status')).toHaveText('Die Sperrzeit wurde eingetragen.')
    await expect(list.getByRole('listitem')).toContainText(`${shortDate(last)}, ganztägig`)
    await expect(list).toBeFocused()
    expect(api.blockedPeriods).toEqual([{ ...wholeDay(first), bis: `${nextDay(last)}T00:00:00` }])
    await expectMobileLayout(page)

    await list.getByRole('button', { name: 'Bearbeiten' }).click()
    await expect(dialog.getByLabel('Letzter Tag')).toHaveValue(last)
    await dialog.getByRole('checkbox', { name: 'Ganztägig' }).uncheck()
    await dialog.getByLabel('Uhrzeit von: Stunde').selectOption('09')
    await dialog.getByLabel('Uhrzeit bis: Stunde').selectOption('12')
    await expectMobileLayout(page)
    await dialog.getByRole('button', { name: 'Änderungen speichern' }).click()
    await expect(list.getByRole('listitem')).toContainText('09:00 Uhr bis')
    expect(api.blockedPeriods).toMatchObject([{ von: `${first}T09:00:00`, bis: `${last}T12:00:00`, grund: 'Werkstatt' }])

    // Escape answers the question and keeps the vehicle open.
    await list.getByRole('button', { name: 'Löschen' }).click()
    const question = page.getByRole('dialog', { name: 'Sperrzeit löschen' })
    await expect(question).toBeVisible()
    await page.keyboard.press('Escape')
    await expect(question).toBeHidden()
    await expect(dialog).toBeVisible()
    await list.getByRole('button', { name: 'Löschen' }).click()
    // The browser may draw the next frame before the question is gone.
    await page.evaluate(() => { window.requestAnimationFrame = callback => { callback(performance.now()); return 0 } })
    await question.getByRole('button', { name: 'Sperrzeit löschen' }).click()
    await expect(list).toContainText('Keine Sperrzeiten eingetragen.')
    await expect(list).toBeFocused()
    expect(api.blockedPeriods).toEqual([])
  })

  test('the Tab key stays in the dialog of a vehicle, whatever tab is open', { tag: ['@F15', '@F19'] }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const dialog = await openBlockedPeriods(page)
    const close = dialog.getByRole('button', { name: 'Dialog schließen' })

    for (const tab of ['Stammdaten', 'Wartungen', 'Schäden', 'Sperrzeiten']) {
      await dialog.getByRole('button', { name: tab, exact: true }).click()
      await close.focus()
      await page.keyboard.press('Shift+Tab')
      await expect(close).not.toBeFocused()
      await expect(dialog.locator(':focus')).toBeVisible()
      await page.keyboard.press('Tab')
      await expect(close).toBeFocused()
    }
  })

  test('rides planned with the vehicle are named before it is blocked', { tag: '@F19' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const dialog = await openBlockedPeriods(page)
    await dialog.getByLabel('Gesperrt von').fill(today())
    await dialog.getByLabel('Grund').fill('Werkstatt')
    await dialog.getByRole('button', { name: 'Sperrzeit eintragen' }).click()

    const alert = dialog.getByRole('alert')
    await expect(alert).toContainText('In diesem Zeitraum ist das Fahrzeug schon eingeplant.')
    await expect(alert.getByRole('listitem')).toHaveCount(buildRides().length)
    await expect(alert).toContainText(`Fahrt „${OWN_RIDE}“`)
    // Only the list of the rides scrolls, so that the question and the button are in sight.
    await expect(alert.getByRole('paragraph').first()).toBeInViewport({ ratio: 1 })
    await expect(dialog.getByRole('button', { name: 'Trotzdem speichern' })).toBeInViewport({ ratio: 1 })
    await alert.getByRole('group', { name: 'Eingeplante Fahrten' }).focus()
    await page.keyboard.press('End')
    await expect(alert.getByRole('listitem').last()).toBeInViewport({ ratio: 0.9 })
    expect(api.blockedPeriods).toEqual([])
    await expectMobileLayout(page)

    // Another period asks again.
    await dialog.getByRole('checkbox', { name: 'Ganztägig' }).uncheck()
    await expect(alert).toHaveCount(0)
    await dialog.getByRole('checkbox', { name: 'Ganztägig' }).check()
    await dialog.getByRole('button', { name: 'Sperrzeit eintragen' }).click()
    await dialog.getByRole('button', { name: 'Trotzdem speichern' }).click()
    await expect(dialog.getByRole('status')).toHaveText('Die Sperrzeit wurde eingetragen.')
    expect(api.blockedPeriods).toEqual([wholeDay(today())])
  })

  test('nothing can be changed while a blocked period is being saved', { tag: '@F19' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    api.blockedPeriods = [wholeDay(dayFromToday(5))]
    let answer = () => {}
    const isAnswered = new Promise<void>(resolve => { answer = resolve })
    await page.route(url => url.pathname === '/api/v1/vehicles/1/blocked-periods', async route => { await isAnswered; await route.fallback() })
    const dialog = await openBlockedPeriods(page)
    await dialog.getByLabel('Gesperrt von').fill(today())
    // Sent with the keyboard from a field.
    await dialog.getByLabel('Grund').fill('Werkstatt')
    await dialog.getByLabel('Grund').press('Enter')

    await expect(dialog.getByLabel('Letzter Tag')).toBeDisabled()
    await expect(dialog.getByRole('button', { name: 'Bearbeiten' })).toBeDisabled()
    await expect(dialog.getByRole('button', { name: 'Löschen' })).toBeDisabled()
    await expect(dialog.getByRole('button', { name: 'Sperrzeit eintragen' })).toBeFocused()
    // Closed before the answer, nobody would see the question.
    const around = [dialog.getByRole('button', { name: 'Dialog schließen' }), dialog.getByRole('button', { name: 'Stammdaten' })]
    for (const button of around) await expect(button).toBeDisabled()
    answer()
    await expect(dialog.getByRole('button', { name: 'Trotzdem speichern' })).toBeFocused()
    for (const button of around) await expect(button).toBeEnabled()
    await expect(dialog.getByLabel('Letzter Tag')).toBeEnabled()
    await expect(dialog.getByRole('button', { name: 'Bearbeiten' })).toBeEnabled()
  })

  test('a look at another tab leaves the entries', { tag: '@F19' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const dialog = await openBlockedPeriods(page)
    await dialog.getByLabel('Grund').fill('Werkstatt')
    await dialog.getByRole('button', { name: 'Wartungen' }).click()
    await expect(dialog.getByLabel('Gesperrt von')).toBeHidden()
    await dialog.getByRole('button', { name: 'Sperrzeiten' }).click()
    await expect(dialog.getByLabel('Grund')).toHaveValue('Werkstatt')
  })

  test('a blocked vehicle is marked in the calendar and in the day', { tag: '@F19' }, async ({ page }) => {
    const width = page.viewportSize()!.width
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    api.blockedPeriods = [{ ...wholeDay(today()), von: `${today()}T13:00:00` }]
    await page.goto('/dashboard')

    // On a phone the month shows only a sign, from 640 px the vehicle.
    const day = page.getByRole('button', { name: `${dayLabel(today())}, 7 Fahrten. Gesperrt: Bürgerbus 1 (ab 13:00 Uhr)` })
    await expect(day).toBeVisible()
    if (width >= 640) await expect(day.getByText('Bürgerbus 1', { exact: true })).toBeVisible()
    else await expect(day.locator('svg').filter({ visible: true })).toBeVisible()
    await expect(page.getByText('Fahrzeug gesperrt', { exact: true })).toBeVisible()
    await expectMobileLayout(page)

    await page.getByRole('button', { name: 'Woche', exact: true }).click()
    await expect(page.getByText(width < 1024 ? 'ab 13:00 Uhr, Werkstatt' : 'gesperrt ab 13:00 Uhr').filter({ visible: true })).toBeVisible()
    await expectMobileLayout(page)

    await page.getByRole('button', { name: 'Tag', exact: true }).click()
    await expect(page.getByRole('region', { name: 'Gesperrte Fahrzeuge' })).toHaveText(`${vehicle} gesperrt: ab 13:00 Uhr, Werkstatt`)
    await expectMobileLayout(page)

    // The day marks the rides that last until then or start later, at 12:15, 14:00 and 16:30, and no other one.
    await page.getByRole('region', { name: 'Zeitleiste' }).getByRole('button', { name: new RegExp(OPEN_RIDE) }).click()
    const dialog = page.getByRole('dialog')
    await expect(dialog.getByRole('region', { name: 'Gesperrte Fahrzeuge' })).toContainText(vehicle)
    await expect(dialog.getByRole('article').filter({ hasText: 'Fahrzeug gesperrt' })).toHaveCount(3)
    await expect(dialog.getByRole('article').filter({ hasText: OPEN_RIDE })).toContainText('Fahrzeug gesperrt')
    await expectMobileLayout(page)
  })

  test('a blocked vehicle is marked when it is chosen for a ride', { tag: '@F19' }, async ({ page }) => {
    const day = dayFromToday(1)
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    api.blockedPeriods = [{ ...wholeDay(day), von: `${day}T13:00:00` }]
    await page.goto('/dashboard')
    await (await openToday(page)).getByRole('button', { name: 'Neue Fahrt erstellen' }).click()

    const form = page.getByRole('dialog', { name: 'Neue Fahrt erstellen' })
    const chosen = form.getByLabel('Fahrzeug', { exact: true }).locator('option:checked')
    await expect(chosen).toHaveText('XX-BB 101 – Bürgerbus 1 – 8 Plätze')
    await form.getByLabel('Datum der Fahrt').fill(day)
    await expect(chosen).toHaveText('XX-BB 101 – Bürgerbus 1 – 8 Plätze – zeitweise gesperrt')
    const hint = form.getByRole('status').filter({ hasText: 'Das Fahrzeug ist gesperrt:' })
    await expect(hint).toContainText('(Werkstatt)')
    expect.soft(await findHorizontalOverflow(page)).toEqual([])

    // Only at the time of the ride.
    await form.getByLabel('Abfahrt: Stunde').selectOption('09')
    await expect(hint).toHaveCount(0)
    await form.getByLabel('Abfahrt: Stunde').selectOption('15')
    await expect(chosen).toHaveText('XX-BB 101 – Bürgerbus 1 – 8 Plätze – gesperrt')
    await expect(hint).toBeVisible()

    // The day stays the same.
    await form.getByRole('button', { name: 'Vermietung' }).click()
    await expect(form.getByLabel('Datum von')).toHaveValue(day)
    await expect(form.getByLabel('Fahrzeug', { exact: true }).locator('option:checked')).toContainText('gesperrt')
    await expect(hint).toBeVisible()
    expect.soft(await findHorizontalOverflow(page)).toEqual([])
    await form.getByLabel('Datum von').fill(dayFromToday(3))
    await form.getByLabel('Datum bis').fill(dayFromToday(3))
    await expect(hint).toHaveCount(0)
  })

  test('the disposition sees it before accepting a rental', { tag: '@F19' }, async ({ page }) => {
    const day = dayFromToday(5)
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    api.rentalRequests = [rentalRequest(1, day)]
    api.blockedPeriods = [wholeDay(day)]
    await page.goto('/mietanfragen')
    await page.getByRole('button', { name: 'Annehmen' }).click()

    const dialog = page.getByRole('dialog', { name: 'Mietanfrage annehmen' })
    await expect(dialog.getByRole('status')).toContainText('ganztägig (Werkstatt)')
    await expect(dialog.getByLabel('Fahrzeug').locator('option:checked')).toHaveText(`${vehicle}, 8 Plätze, gesperrt`)
    await expectMobileLayout(page)
  })

  test('a driver sees that the vehicle is blocked, not why', { tag: '@F19' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    api.blockedPeriods = [wholeDay(today())]
    await page.goto('/dashboard')

    const day = await openToday(page)
    await expect(day.getByRole('region', { name: 'Gesperrte Fahrzeuge' })).toHaveText(`${vehicle} gesperrt: ganztägig`)
    await expect(day.getByRole('article').filter({ hasText: OWN_RIDE })).toContainText('Fahrzeug gesperrt')
    await expectMobileLayout(page)
  })

  test('says so when the blocked periods could not be loaded', { tag: '@F19' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    let isDown = true
    await page.route(url => url.pathname === '/api/v1/blocked-periods', route => (isDown ? route.fulfill({ status: 503 }) : route.fallback()))
    await page.goto('/dashboard')
    await expect(page.getByRole('alert')).toContainText('Die Sperrzeiten konnten nicht geladen werden.')
    await expectMobileLayout(page)

    const dialog = await openBlockedPeriods(page)
    await expect(dialog.getByRole('alert')).toContainText('Die Sperrzeiten konnten nicht geladen werden.')
    isDown = false
    await dialog.getByRole('button', { name: 'Erneut laden' }).click()
    await expect(dialog.getByText('Keine Sperrzeiten eingetragen.')).toBeVisible()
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

  // F18: planned elsewhere at that time, the driver is asked first and can take the ride anyway.
  test('a driver is asked before taking a second ride at the same time', { tag: '@F18' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    const day = today()
    api.changeRide(3, { startzeit: `${day}T09:00:00`, geplantesEnde: `${day}T10:00:00` }, [])
    api.absences.push({ id: 1, fahrerId: 7, von: `${day}T09:30:00`, bis: `${day}T12:00:00`, art: 'Fortbildung' })
    await page.goto('/dashboard')

    const dialog = await openToday(page)
    const openRide = dialog.getByRole('article').filter({ hasText: OPEN_RIDE })
    const takeRide = openRide.getByRole('button', { name: 'Anmelden' })
    await takeRide.click()

    const question = dialog.getByRole('alert')
    await expect(question).toContainText('Mögliche Überschneidung: Du bist in diesem Zeitraum bereits eingeplant.')
    await expect(question.getByRole('listitem')).toHaveText([
      /^Du bist am .* von 08:45 bis 09:45 Uhr schon für eine andere Fahrt eingeplant\.$/, /^Du bist am .* abwesend \(Fortbildung\)\.$/,
    ])
    await expect(question).toContainText(`Du bist noch nicht angemeldet: ${OPEN_RIDE}.`)
    await expect(question.getByRole('button', { name: 'Trotzdem anmelden' })).toBeInViewport()
    await expectMobileLayout(page)

    // Not taken. The focus does not get lost with the button, so Escape still closes the day.
    await question.getByRole('button', { name: 'Abbrechen' }).press('Enter')
    await expect(question).toHaveCount(0)
    await expect(takeRide).toBeVisible()
    await expect(dialog).toBeFocused()

    await takeRide.click()
    await question.getByRole('button', { name: 'Trotzdem anmelden' }).click()
    await expect(openRide.getByRole('button', { name: 'Abmelden' })).toBeVisible()
    await expect(question).toHaveCount(0)
    await expect(dialog.getByRole('status').filter({ hasText: 'Du fährst am' })).toContainText(OPEN_RIDE)
  })

  // Everything the page shows from now on, also what is gone at once.
  async function recordTexts(page: Page) {
    await page.evaluate(() => {
      const recorded = window as unknown as { shownTexts: string }
      recorded.shownTexts = ''
      new MutationObserver(changes => {
        for (const { addedNodes, removedNodes, oldValue, target } of changes) {
          recorded.shownTexts += [...addedNodes, ...removedNodes, target].map(node => node.textContent).join('\n') + (oldValue ?? '')
        }
      }).observe(document.body, { childList: true, subtree: true, characterData: true, characterDataOldValue: true })
    })
    return () => page.evaluate(() => (window as unknown as { shownTexts: string }).shownTexts)
  }

  for (const isLate of [false, true]) {
    test(`a driver never sees the buttons of the disposition, not even for a moment${isLate ? ', when the rides come late' : ''}`, { tag: ['@F15', '@F18'] }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true })
      let answer = () => {}
      const isAnswered = new Promise<void>(resolve => { answer = resolve })
      if (isLate) await page.route(url => url.pathname === '/api/v1/rides', async route => { await isAnswered; await route.fallback() })
      await page.goto('/dashboard')
      if (!isLate) {
        // After a day without rides the next one starts anew. A day of the same month, so that the calendar shows it.
        await expect(page.getByRole('button', { name: new RegExp(`${dayLabel(today())}, \\d+ Fahrten`) })).toBeVisible()
        await page.getByRole('button', { name: new RegExp(dayLabel(dayFromToday(today().endsWith('-01') ? 1 : -1))) }).first().click()
        await expect(page.getByRole('dialog')).toContainText('Keine Fahrten an diesem Tag')
        await page.keyboard.press('Escape')
      }
      const getShownTexts = await recordTexts(page)
      const dialog = await openToday(page)
      answer()

      await expect(dialog.getByRole('article').filter({ hasText: OPEN_RIDE }).getByRole('button', { name: 'Anmelden' })).toBeVisible()
      const shown = await getShownTexts()
      expect(shown).toContain('Anmelden')
      expect(shown).not.toMatch(/Löschen|Bearbeiten/)
    })
  }

  // F18: where the disposition assigns the rides, a driver is offered nothing that the server would refuse.
  test('a driver is told that the disposition assigns the rides', { tag: '@F18' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    api.driversMayTakeRides = false
    await page.goto('/dashboard')

    const dialog = await openToday(page)
    await expect(dialog.getByText('Die Fahrten teilt in deiner Initiative die Disposition ein.')).toBeVisible()
    await expect(dialog.getByRole('article').filter({ hasText: OPEN_RIDE })).toBeVisible()
    await expect(dialog.getByRole('button', { name: /^(Anmelden|Abmelden)$/ })).toHaveCount(0)
    await expectMobileLayout(page)
  })

  test('a driver hears it when the setting changes while the day is open', { tag: '@F18' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    await page.goto('/dashboard')
    const dialog = await openToday(page)
    const takeRide = dialog.getByRole('article').filter({ hasText: OPEN_RIDE }).getByRole('button', { name: 'Anmelden' })
    await expect(takeRide).toBeVisible()

    api.driversMayTakeRides = false
    await takeRide.click()

    await expect(dialog.getByRole('alert')).toContainText('In deiner Initiative teilt die Disposition die Fahrten ein.')
    await expect(takeRide).toBeVisible()
  })

  test('the setting holds as soon as a day is opened', { tag: '@F18' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    await page.goto('/dashboard')
    const dialog = await openToday(page)
    const takeRide = dialog.getByRole('article').filter({ hasText: OPEN_RIDE }).getByRole('button', { name: 'Anmelden' })
    const assigned = dialog.getByText('Die Fahrten teilt in deiner Initiative die Disposition ein.')
    await expect(takeRide).toBeVisible()

    api.driversMayTakeRides = false
    await page.keyboard.press('Escape')
    await openToday(page)
    await expect(assigned).toBeVisible()
    await expect(takeRide).toHaveCount(0)

    api.driversMayTakeRides = true
    await page.keyboard.press('Escape')
    await openToday(page)
    await expect(takeRide).toBeVisible()
    await expect(assigned).toHaveCount(0)
  })

  // The answer to the day that has just been opened comes late.
  test('a driver at a button or a question is told when it no longer applies', { tag: '@F18' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    api.changeRide(3, { startzeit: `${today()}T09:00:00`, geplantesEnde: `${today()}T10:00:00` }, [])
    await page.goto('/dashboard')
    const dialog = await openToday(page)
    const takeRide = dialog.getByRole('article').filter({ hasText: OPEN_RIDE }).getByRole('button', { name: 'Anmelden' })
    const assigned = dialog.getByText('Die Fahrten teilt in deiner Initiative die Disposition ein.')
    await expect(takeRide).toBeVisible()
    await page.keyboard.press('Escape')

    let answer = () => {}
    const isSetting = (url: URL) => url.pathname === '/api/v1/initiatives/1/settings'
    const holdSetting = () => page.route(isSetting, async route => {
      await new Promise<void>(resolve => { answer = resolve })
      await route.fulfill({ json: { fahrerDuerfenUebernehmen: false } })
    }, { times: 1 })

    // The button with the focus goes away: the focus stays in the day, so Escape still closes it.
    await holdSetting()
    let asked = page.waitForRequest(request => isSetting(new URL(request.url())))
    await openToday(page)
    await asked
    await takeRide.focus()
    answer()
    await expect(assigned).toBeVisible()
    await expect(takeRide).toHaveCount(0)
    await expect(dialog).toBeFocused()
    await page.keyboard.press('Escape')
    await expect(dialog).toHaveCount(0)

    // The server still allows it here, so the buttons are back.
    await openToday(page)
    await expect(takeRide).toBeVisible()
    await page.keyboard.press('Escape')

    // Nothing is said to be taken that is not: the server is asked and refuses.
    await holdSetting()
    asked = page.waitForRequest(request => isSetting(new URL(request.url())))
    await openToday(page)
    await asked
    await takeRide.click()
    const question = dialog.getByRole('alert')
    await expect(question).toContainText('Mögliche Überschneidung')
    api.driversMayTakeRides = false
    answer()
    await expect(assigned).toBeVisible()
    await expect(dialog).toBeFocused()
    await question.getByRole('button', { name: 'Trotzdem anmelden' }).click()
    await expect(question).toContainText('In deiner Initiative teilt die Disposition die Fahrten ein.')
    await expect(question.getByRole('button', { name: 'Trotzdem anmelden' })).toHaveCount(0)
    await expect(dialog.getByText('Du fährst am')).toHaveCount(0)
    await expect(dialog).toBeFocused()
  })

  test('the disposition decides whether drivers take rides themselves', { tag: '@F18' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/fahrerinfos')
    const setting = page.getByRole('checkbox', { name: 'Fahrer dürfen offene Fahrten selbst übernehmen und wieder abgeben' })
    await expect(setting).toBeChecked()

    await setting.press('Space')
    await expect(page.getByText('Gespeichert. Fahrten teilt jetzt nur noch die Disposition ein.')).toBeVisible()
    await expect(setting).toBeFocused()
    expect(api.driversMayTakeRides).toBe(false)
    await expectMobileLayout(page)

    await page.reload()
    await expect(setting).toBeEnabled()
    await expect(setting).not.toBeChecked()

    // Not saved: the box shows again what applies, and the page says so.
    await page.route(url => url.pathname === '/api/v1/initiatives/1/settings', route => route.fulfill({ status: 500 }))
    await setting.click()
    await expect(page.getByRole('alert')).toContainText('Die Einstellung konnte nicht gespeichert werden.')
    await expect(setting).not.toBeChecked()
  })

  test('after a lost answer the setting shows what the server has', { tag: '@F18' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.route(url => url.pathname === '/api/v1/initiatives/1/settings', route => {
      if (route.request().method() !== 'PUT') return route.fallback()
      api.driversMayTakeRides = false
      return route.abort('connectionreset')
    })
    await page.goto('/fahrerinfos')
    const setting = page.getByRole('checkbox', { name: 'Fahrer dürfen offene Fahrten selbst übernehmen und wieder abgeben' })
    // While it is loading the box is empty, and there would be nothing to uncheck.
    await expect(setting).toBeChecked()

    await setting.uncheck()

    // It is saved. "Try again" would allow it once more.
    await expect(page.getByText('Gespeichert. Fahrten teilt jetzt nur noch die Disposition ein.')).toBeVisible()
    await expect(page.getByRole('alert')).toHaveCount(0)
    await expect(setting).not.toBeChecked()
  })

  // The ride leaves the list, and the pressed button with it.
  test('a driver goes on with the keyboard after taking a ride out of the open ones', { tag: '@F18' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    await page.goto('/dashboard')
    await page.getByRole('button', { name: 'Offene Fahrten', exact: true }).click()

    const dialog = await openToday(page)
    const openRide = dialog.getByRole('article').filter({ hasText: OPEN_RIDE })
    await openRide.getByRole('button', { name: 'Anmelden' }).press('Enter')

    await expect(dialog.getByRole('status').filter({ hasText: 'Du fährst am' })).toContainText(OPEN_RIDE)
    await expect(openRide).toHaveCount(0)
    await expect(dialog).toBeFocused()
    await page.keyboard.press('Escape')
    await expect(dialog).toHaveCount(0)
  })

  // Large letters, as set in the phone. The day may scroll, but the buttons must not lie below the screen for good.
  for (const percent of [150, 200, 300]) {
    test(`the question about an overlap can be answered with letters at ${percent} %`, { tag: ['@F18', '@F20'] }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true })
      api.changeRide(3, { startzeit: `${today()}T09:00:00`, geplantesEnde: `${today()}T10:00:00` }, [])
      await page.goto('/dashboard')
      await page.addStyleTag({ content: `html { font-size: ${percent}% }` })

      const dialog = await openToday(page)
      await dialog.getByRole('article').filter({ hasText: OPEN_RIDE }).getByRole('button', { name: 'Anmelden' }).click()
      const question = dialog.getByRole('alert')
      await expect(question.getByText('Mögliche Überschneidung')).toBeInViewport()
      for (const name of ['Abbrechen', 'Trotzdem anmelden']) {
        const button = question.getByRole('button', { name })
        await button.scrollIntoViewIfNeeded()
        // The browser also scrolls a box that hides what does not fit. A finger does not.
        expect(await button.evaluate(element => {
          for (let box = element.parentElement; box; box = box.parentElement) {
            if (box.scrollTop > 0 && getComputedStyle(box).overflowY === 'hidden') return 'scrolled where a finger cannot'
          }
          return 'reached'
        })).toBe('reached')
        await expect(button).toBeInViewport({ ratio: 0.9 })
      }
      await question.getByRole('button', { name: 'Trotzdem anmelden' }).click()
      await expect(dialog.getByRole('status').filter({ hasText: 'Du fährst am' })).toContainText(OPEN_RIDE)
    })
  }

  // The answer comes after the day was closed: the calendar says that the ride was not taken.
  test('a refusal that arrives after the day was closed stands in the calendar', { tag: ['@F18', '@F13'] }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    api.changeRide(3, { startzeit: `${today()}T09:00:00`, geplantesEnde: `${today()}T10:00:00` }, [])
    let answer = () => {}
    await page.route('**/self-registration*', async route => {
      await new Promise<void>(resolve => { answer = resolve })
      await route.fallback()
    })
    await page.goto('/dashboard')

    const takeAndClose = async (meanwhile = () => {}) => {
      const dialog = await openToday(page)
      const asked = page.waitForRequest('**/self-registration*')
      await dialog.getByRole('article').filter({ hasText: OPEN_RIDE }).getByRole('button', { name: 'Anmelden' }).click()
      await asked
      await page.keyboard.press('Escape')
      await expect(dialog).toHaveCount(0)
      meanwhile()
      answer()
    }

    await takeAndClose()
    const notice = page.getByRole('status').filter({ hasText: OPEN_RIDE })
    await expect(notice).toContainText(`Du bist noch nicht angemeldet: ${rideOfToday(OPEN_RIDE, '09:00')}. Du bist in diesem Zeitraum bereits eingeplant.`)
    await expect(notice).toBeInViewport()
    await expectMobileLayout(page)
    await page.getByRole('button', { name: 'Hinweis schließen' }).click()

    // Any other refusal as well.
    await takeAndClose(() => api.changeRide(3, { titel: 'Neuer Titel' }, [{ feld: 'Titel', alt: null, neu: 'Neuer Titel', fahrgast: null }]))
    await expect(notice).toContainText(`${rideOfToday(OPEN_RIDE, '09:00')}: Diese Fahrt wurde inzwischen geändert.`)
  })

  // Whoever ticks off the last passengers and puts the phone away would not know that a tick is missing.
  test('ticks that are refused after the day was closed stand in the calendar, each on its own', { tag: ['@F15', '@F13'] }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    let answer = () => {}
    const isAnswered = new Promise<void>(resolve => { answer = resolve })
    let isRefused = true
    await page.route('**/participants/*/completion*', async route => {
      if (!isRefused) return route.fallback()
      await isAnswered
      await route.abort('internetdisconnected')
    })
    await page.goto('/dashboard')
    const dialog = page.getByRole('dialog')
    const tick = async (...names: string[]) => {
      await openToday(page)
      await dialog.getByRole('button', { name: `Fahrgäste anzeigen: ${OWN_RIDE}` }).click()
      for (const name of names) await dialog.getByRole('checkbox', { name }).click()
    }

    const names = ['Anna Testperson', 'Bernd Beispielmann-Mustermann']
    const asked = names.map((_, index) => page.waitForRequest(`**/participants/${101 + index}/completion*`))
    await tick(...names)
    await Promise.all(asked)
    await page.keyboard.press('Escape')
    await expect(dialog).toHaveCount(0)
    answer()
    const notices = page.getByRole('status').filter({ hasText: OWN_RIDE }).locator('> div')
    await expect(notices).toHaveCount(2)
    for (const name of names) {
      await expect(notices.filter({ hasText: `${rideOfToday(OWN_RIDE, '08:45')}, Haken bei ${name}: Keine Verbindung zum Server.` })).toBeInViewport()
    }
    await expectMobileLayout(page)

    // Ticked in the second attempt, only the other one is still missing.
    isRefused = false
    await tick(names[0])
    await expect(dialog.getByRole('checkbox', { name: names[0] })).toBeChecked()
    await page.keyboard.press('Escape')
    await expect(notices).toHaveCount(1)
    await expect(notices).toContainText(names[1])
  })

  test('a lost answer to a tick is no refusal', { tag: ['@F15', '@F13'] }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    let answer = () => {}
    await page.route('**/participants/*/completion*', async route => {
      await new Promise<void>(resolve => { answer = resolve })
      const [own] = buildRides()
      const teilnehmer = own.teilnehmer.map(item => ({ ...item, istAbgehakt: item.id === 101 }))
      api.changeRide(1, { teilnehmer }, [])
      await route.abort('connectionreset')
    })
    await page.goto('/dashboard')
    const dialog = await openToday(page)
    await dialog.getByRole('button', { name: `Fahrgäste anzeigen: ${OWN_RIDE}` }).click()
    const asked = page.waitForRequest('**/participants/*/completion*')
    await dialog.getByRole('checkbox', { name: 'Anna Testperson' }).click()
    await asked
    await page.keyboard.press('Escape')
    await expect(dialog).toHaveCount(0)
    const reloaded = page.waitForResponse(response => new URL(response.url()).pathname === '/api/v1/rides')
    answer()
    await settled(page, reloaded)
    await expect(page.getByRole('status').filter({ hasText: OWN_RIDE })).toHaveCount(0)
  })

  // Taken in the second attempt: "Du bist noch nicht angemeldet" would now be wrong. Other messages stay.
  test('the refusal leaves the calendar once the ride is taken', { tag: ['@F18', '@F13'] }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    api.changeRide(3, { startzeit: `${today()}T09:00:00`, geplantesEnde: `${today()}T10:00:00` }, [])
    let answer = () => {}
    let isHeld = true
    await page.route('**/self-registration*', async route => {
      if (isHeld) await new Promise<void>(resolve => { answer = resolve })
      await route.fallback()
    })
    await page.goto('/dashboard')

    const dialog = await openToday(page)
    const openRide = dialog.getByRole('article').filter({ hasText: OPEN_RIDE })
    const asked = page.waitForRequest('**/self-registration*')
    await openRide.getByRole('button', { name: 'Anmelden' }).click()
    await asked
    await page.keyboard.press('Escape')
    await expect(dialog).toHaveCount(0)
    answer()
    const notice = page.getByRole('status').filter({ hasText: 'Du bist noch nicht angemeldet' })
    await expect(notice).toContainText(OPEN_RIDE)

    // Asked again, the driver leaves it at that: still not taken, so the message stays.
    isHeld = false
    await openToday(page)
    await openRide.getByRole('button', { name: 'Anmelden' }).click()
    await dialog.getByRole('alert').getByRole('button', { name: 'Abbrechen' }).click()
    await page.keyboard.press('Escape')
    await expect(notice).toContainText(OPEN_RIDE)

    await openToday(page)
    await openRide.getByRole('button', { name: 'Anmelden' }).click()
    await dialog.getByRole('alert').getByRole('button', { name: 'Trotzdem anmelden' }).click()
    await expect(openRide.getByRole('button', { name: 'Abmelden' })).toBeVisible()
    await page.keyboard.press('Escape')
    await expect(dialog).toHaveCount(0)
    await expect(notice).toHaveCount(0)
  })

  // Somebody who plans and drives. The day shows a ride either for the one or for the other.
  async function openAsPlannerWhoDrives(page: Page) {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    // The server sends the disposition every ride in full.
    api.changeRide(3, { startzeit: `${today()}T09:00:00`, geplantesEnde: `${today()}T10:00:00`, nurUebersicht: false }, [])
    await page.route(url => url.pathname === '/api/v1/users/me', route => route.fulfill({ json: { ...driver, roles: ['disponent', 'fahrer'], activeRole: 'disponent' } }))
    const dialog = page.getByRole('dialog')
    return {
      dialog,
      openRideAs: async (role: 'Dispo' | 'Fahrer', title = OPEN_RIDE) => {
        const day = await openToday(page)
        await day.getByRole('button', { name: role, exact: true }).click()
        return day.getByRole('article').filter({ hasText: title })
      },
      // The answer only comes after the day was closed.
      clickAndClose: async (button: Locator, path: string, respond: (route: Route) => Promise<void> = route => route.fallback()) => {
        let answer = () => {}
        const closed = new Promise<void>(resolve => { answer = resolve })
        await page.route(path, async route => {
          await closed
          await respond(route)
        }, { times: 1 })
        const asked = page.waitForRequest(path)
        await button.click()
        await asked
        await page.keyboard.press('Escape')
        await expect(dialog).toHaveCount(0)
        answer()
      },
    }
  }

  test('after a day without rides the disposition comes first again', { tag: '@F18' }, async ({ page }) => {
    const { dialog, openRideAs } = await openAsPlannerWhoDrives(page)
    await page.goto('/dashboard')
    const ownRide = await openRideAs('Fahrer')
    await expect(ownRide.getByRole('button', { name: 'Anmelden' })).toBeVisible()
    await page.keyboard.press('Escape')
    // A day of the same month, so that the calendar shows it.
    await page.getByRole('button', { name: new RegExp(dayLabel(dayFromToday(today().endsWith('-01') ? 1 : -1))) }).first().click()
    await expect(dialog).toContainText('Keine Fahrten an diesem Tag')
    await page.keyboard.press('Escape')
    await openToday(page)
    await expect(ownRide.getByRole('button', { name: 'Bearbeiten' })).toBeVisible()
    await expect(ownRide.getByRole('button', { name: 'Anmelden' })).toHaveCount(0)
  })

  // The server lets nobody take a ride of another initiative or give it back. There, a driver of the same name has the ride.
  test('an admin who drives takes rides of the own initiative only', { tag: '@F18' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'admin' })
    api.changeRide(3, { nurUebersicht: false }, [])
    await page.route(url => url.pathname === '/api/v1/users/me', route => route.fulfill({ json: { ...driver, roles: ['admin', 'fahrer'], activeRole: 'admin' } }))
    await page.goto('/dashboard')
    const dialog = page.getByRole('dialog')
    const [take, giveBack] = ['Anmelden', 'Abmelden'].map(name => dialog.getByRole('button', { name, exact: true }))
    const assigned = dialog.getByText('Die Fahrten teilt in deiner Initiative die Disposition ein.')
    const openAsDriver = async () => {
      await openToday(page)
      await dialog.getByRole('button', { name: 'Fahrer', exact: true }).click()
      await expect(dialog.getByRole('article').filter({ hasText: OPEN_RIDE })).toBeVisible()
    }
    await openAsDriver()
    await expect(take).not.toHaveCount(0)
    await expect(giveBack).not.toHaveCount(0)
    await page.keyboard.press('Escape')

    const initiative = page.getByRole('combobox', { name: /^Initiative/ })
    await initiative.selectOption('Nachbarinitiative Oberdorf')
    await openAsDriver()
    await expect(take).toHaveCount(0)
    await expect(giveBack).toHaveCount(0)
    await page.keyboard.press('Escape')

    // Who assigns the rides in the own initiative says nothing about the other one.
    api.driversMayTakeRides = false
    const settings = page.waitForResponse('**/initiatives/1/settings')
    await openAsDriver()
    await (await settings).finished()
    await expect(assigned).toHaveCount(0)
    await page.keyboard.press('Escape')
    await initiative.selectOption('Testinitiative')
    await openAsDriver()
    await expect(assigned).toBeVisible()
  })

  async function refuseAfterClosing(page: Page, title = OPEN_RIDE) {
    const planner = await openAsPlannerWhoDrives(page)
    api.changeRide(3, { titel: title }, [])
    await page.goto('/dashboard')
    await planner.clickAndClose((await planner.openRideAs('Fahrer', title)).getByRole('button', { name: 'Anmelden' }), '**/self-registration*')
    const notice = page.getByRole('status').filter({ hasText: 'Du bist noch nicht angemeldet' })
    await expect(notice).toContainText(title)
    return { ...planner, notice }
  }

  test('the refusal leaves the calendar once the driver is entered in the form', { tag: ['@F18', '@F13'] }, async ({ page }) => {
    const { openRideAs, notice } = await refuseAfterClosing(page)
    const form = page.getByRole('dialog', { name: 'Fahrt bearbeiten' })

    // Only looked at: still true.
    await (await openRideAs('Dispo')).getByRole('button', { name: 'Bearbeiten' }).click()
    await form.getByRole('button', { name: 'Abbrechen' }).click()
    await expect(form).toHaveCount(0)
    await expect(notice).toContainText(OPEN_RIDE)

    await (await openRideAs('Dispo')).getByRole('button', { name: 'Bearbeiten' }).click()
    await form.getByLabel('Fahrer (max. 1)').fill('Erika')
    await form.getByRole('option', { name: /^Erika Beispiel/ }).click()
    await form.getByRole('button', { name: 'Änderungen übernehmen' }).click()
    await expect(form).toHaveCount(0)
    await expect(notice).toHaveCount(0)
  })

  test('the refusal leaves the calendar once it shows the ride as the own one, also if it is over', { tag: ['@F18', '@F13'] }, async ({ page }) => {
    const { openRideAs, notice } = await refuseAfterClosing(page)

    api.changeRide(3, { fahrerId: 7, fahrerEingetragen: true, status: 'Abgeschlossen' }, [])
    await (await openRideAs('Dispo')).getByRole('button', { name: 'Bearbeiten' }).click()
    await page.getByRole('dialog', { name: 'Fahrt bearbeiten' }).getByRole('button', { name: 'Abbrechen' }).click()
    await expect(page.getByRole('dialog')).toHaveCount(0)
    await expect(notice).toHaveCount(0)
  })

  test('the refusal leaves the calendar although the rides could not be loaded again', { tag: ['@F18', '@F13'] }, async ({ page }) => {
    const { dialog, openRideAs, notice } = await refuseAfterClosing(page)

    await (await openRideAs('Fahrer')).getByRole('button', { name: 'Anmelden' }).click()
    await page.route(url => url.pathname === '/api/v1/rides', route => route.fulfill({ status: 500 }))
    await dialog.getByRole('alert').getByRole('button', { name: 'Trotzdem anmelden' }).click()
    await expect(dialog.getByRole('alert')).toContainText('Gespeichert, aber die Ansicht ist nicht aktuell.')
    await page.keyboard.press('Escape')
    await expect(dialog).toHaveCount(0)
    await expect(notice).toHaveCount(0)
  })

  for (const deletedBy of ['the planner', 'somebody else', 'somebody else during the question', 'somebody else before saving the file']) {
    test(`the refusal leaves the calendar with the ride, deleted by ${deletedBy}`, { tag: ['@F18', '@F13'] }, async ({ page }) => {
      const { dialog, openRideAs, notice } = await refuseAfterClosing(page)
      const openRide = await openRideAs('Dispo')
      const confirm = dialog.getByRole('button', { name: 'Endgültig löschen' })

      if (deletedBy === 'somebody else' || deletedBy.endsWith('file')) api.deleteRide(3)
      await openRide.getByRole('button', { name: deletedBy.endsWith('file') ? 'In den Kalender' : 'Löschen' }).click()
      if (deletedBy === 'the planner' || deletedBy.endsWith('question')) {
        await expect(confirm).toBeVisible()
        if (deletedBy !== 'the planner') api.deleteRide(3)
        await confirm.click()
      }
      if (deletedBy !== 'the planner') await expect(dialog.getByRole('alert')).toContainText(/wurde (inzwischen gelöscht|nicht gefunden)/)
      await expect(openRide).toHaveCount(0)
      // Until then Escape does nothing.
      await expect(confirm).toHaveCount(0)
      await page.keyboard.press('Escape')
      await expect(dialog).toHaveCount(0)
      await expect(notice).toHaveCount(0)
    })
  }

  test('a refused "Abmelden" stands in the calendar as long as the ride is the own one', { tag: ['@F18', '@F13'] }, async ({ page }) => {
    const { openRideAs, clickAndClose } = await openAsPlannerWhoDrives(page)
    await page.goto('/dashboard')
    await clickAndClose((await openRideAs('Fahrer', OWN_RIDE)).getByRole('button', { name: 'Abmelden' }), '**/self-registration*', route => {
      api.changeRide(1, { bemerkung: 'Neu' }, [])
      return route.fallback()
    })
    const notice = page.getByRole('status').filter({ hasText: `${rideOfToday(OWN_RIDE, '08:45')}: Diese Fahrt wurde inzwischen geändert.` })
    await expect(notice).toBeVisible()

    await (await openRideAs('Dispo', OWN_RIDE)).getByRole('button', { name: 'Bearbeiten' }).click()
    const form = page.getByRole('dialog', { name: 'Fahrt bearbeiten' })
    await form.getByLabel('Fahrer (max. 1)').fill('')
    await form.getByRole('button', { name: 'Änderungen übernehmen' }).click()
    await expect(form).toHaveCount(0)
    await expect(notice).toHaveCount(0)
  })

  // The server has stored it, only its answer got lost. The calendar shows that.
  test('a lost answer to "Abmelden" is no refusal', { tag: ['@F18', '@F13'] }, async ({ page }) => {
    const { openRideAs, clickAndClose } = await openAsPlannerWhoDrives(page)
    await page.goto('/dashboard')
    const button = (await openRideAs('Fahrer', OWN_RIDE)).getByRole('button', { name: 'Abmelden' })
    const reloaded = page.waitForResponse(response => new URL(response.url()).pathname === '/api/v1/rides')
    await clickAndClose(button, '**/self-registration*', route => {
      api.changeRide(1, { fahrerId: null, fahrerEingetragen: false, status: 'Offen' }, [])
      return route.abort('connectionreset')
    })
    await settled(page, reloaded)
    await expect(page.getByRole('status').filter({ hasText: OWN_RIDE })).toHaveCount(0)
  })

  // Whoever wanted the file has to know that there is none, whatever has happened to the ride meanwhile.
  test('a failed calendar file has a notice of its own until there is one', { tag: ['@F18', '@F11'] }, async ({ page }) => {
    const { dialog, openRideAs, clickAndClose, notice } = await refuseAfterClosing(page)
    const fileButton = async () => (await openRideAs('Dispo')).getByRole('button', { name: `In den Kalender: ${OPEN_RIDE}` })
    const fileNotice = page.getByRole('status').filter({ hasText: `${rideOfToday(OPEN_RIDE, '09:00')}: Die Kalenderdatei` })

    await clickAndClose(await fileButton(), '**/rides/3/calendar', route => route.fulfill({ status: 500 }))
    await expect(fileNotice).toBeVisible()
    await expect(notice).toBeVisible()

    // A colleague has entered them. That is what the one notice was about, but not the other.
    await clickAndClose(await fileButton(), '**/rides/3/calendar', route => {
      api.changeRide(3, { fahrerId: 7, fahrerEingetragen: true, status: 'Zugewiesen' }, [])
      return route.fulfill({ status: 500 })
    })
    await expect(notice).toHaveCount(0)
    await expect(fileNotice).toBeVisible()

    const downloaded = page.waitForEvent('download')
    await (await fileButton()).click()
    await downloaded
    await expect(dialog.getByRole('status').filter({ hasText: 'Die Kalenderdatei ist heruntergeladen.' })).toBeVisible()
    await page.keyboard.press('Escape')
    await expect(dialog).toHaveCount(0)
    await expect(fileNotice).toHaveCount(0)
  })

  // Today's date has begun or somebody is ticked off: then the server keeps it, and the refusal is still true.
  for (const isKept of [false, true]) {
    test(`the refusal ${isKept ? 'stays with a date that stays' : 'leaves the calendar with the date'} when the series is deleted`, { tag: ['@F18', '@F09'] }, async ({ page }) => {
      const { dialog, openRideAs, notice } = await refuseAfterClosing(page)
      api.changeRide(3, { serieId: 5, serie: { regel: 'Woechentlich', intervall: 1, wochentage: [1], ende: null, anzahl: 3 } }, [])
      await page.route(url => url.pathname === '/api/v1/rides/3/series', route => {
        if (!isKept) api.deleteRide(3)
        return route.fulfill({ json: { geloescht: isKept ? 0 : 1, behalten: isKept ? 1 : 0 } })
      })

      await (await openRideAs('Dispo')).getByRole('button', { name: 'Löschen' }).click()
      const wholeSeries = dialog.getByRole('button', { name: 'Ganze Serie' })
      await wholeSeries.click()
      await expect(wholeSeries).toHaveCount(0)
      await page.keyboard.press('Escape')
      await expect(dialog).toHaveCount(0)
      await expect(notice).toHaveCount(isKept ? 1 : 0)
    })
  }

  // With large letters "OK" goes below the text, which would only have room for one or two letters beside it.
  for (const percent of [100, 200, 300]) {
    test(`a notice above the calendar can be read with letters at ${percent} %`, { tag: ['@F18', '@F20'] }, async ({ page }) => {
      const { notice } = await refuseAfterClosing(page, 'Weihnachtsmarktbesichtigungsfahrtgemeinschaft')
      await page.addStyleTag({ content: `html { font-size: ${percent}% }` })

      const [text, button] = [notice.locator('p'), notice.getByRole('button', { name: 'Hinweis schließen' })]
      const room = await notice.locator('> div').evaluate(element => element.clientWidth - 2 * parseFloat(getComputedStyle(element).paddingLeft))
      const [textBox, buttonBox] = [(await text.boundingBox())!, (await button.boundingBox())!]
      expect(textBox.width).toBeGreaterThan(room * 0.7)
      expect(await text.evaluate(element => element.scrollWidth - element.clientWidth)).toBe(0)
      expect(textBox.x + textBox.width).toBeLessThanOrEqual(page.viewportSize()!.width)
      // Beside or below, but not on top of the text.
      expect(buttonBox.x >= textBox.x + textBox.width - 1 || buttonBox.y >= textBox.y + textBox.height - 1).toBe(true)
      await button.click()
      await expect(notice).toHaveCount(0)
    })
  }

  // Neither answer may hide the other one.
  test('a driver who goes on quickly hears about every overlap', { tag: '@F18' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    const longWord = 'Weihnachtsmarktbesichtigungsfahrtgemeinschaft'
    api.changeRide(2, { titel: longWord }, [])
    api.absences.push({ id: 1, fahrerId: 7, von: `${today()}T13:00:00`, bis: `${today()}T20:00:00`, art: 'Fortbildung' })
    let answer = () => {}
    const isAnswered = new Promise<void>(resolve => { answer = resolve })
    await page.route(url => url.pathname.endsWith('/self-registration'), async route => { await isAnswered; await route.fallback() })
    await page.goto('/dashboard')

    const titles = [longWord, OPEN_RIDE]
    const dialog = page.getByRole('dialog')
    for (const title of titles) {
      await openToday(page)
      await dialog.getByRole('article').filter({ hasText: title }).getByRole('button', { name: 'Anmelden' }).click()
      await page.keyboard.press('Escape')
      await expect(dialog).toHaveCount(0)
    }
    await openToday(page)
    // A refusal is told after the rides have been loaded again. Both come while the day is open.
    let reloads = 0
    page.on('requestfinished', request => { if (new URL(request.url()).pathname === '/api/v1/rides') reloads += 1 })
    answer()
    await expect.poll(() => reloads).toBe(2)
    await page.keyboard.press('Escape')

    const notices = page.getByRole('status').filter({ hasText: 'noch nicht angemeldet' }).locator('> div')
    await expect(notices).toHaveCount(2)
    for (const title of titles) await expect(notices.filter({ hasText: title })).toBeInViewport()
    expect(await notices.locator('p').evaluateAll(texts => texts.map(text => text.scrollWidth - text.clientWidth))).toEqual([0, 0])
    await expectMobileLayout(page)
    // Without the kind of the absence. Each notice goes on its own.
    await expect(notices.filter({ hasText: 'Fortbildung' })).toHaveCount(0)
    await notices.filter({ hasText: OPEN_RIDE }).getByRole('button', { name: 'Hinweis schließen' }).click()
    await expect(notices).toHaveCount(1)
  })

  // Large letters on small phones and sideways: the header alone may fill the screen. The rides and, after the
  // answer, the way back to the top must be within reach of a finger.
  for (const { width, height, percent } of [
    { width: 360, height: 740, percent: 200 },
    { width: 320, height: 568, percent: 150 },
    { width: 320, height: 568, percent: 200 },
    { width: 667, height: 331, percent: 200 },
  ]) {
    test(`the day stays within reach at ${width}x${height} with letters at ${percent} %`, { tag: ['@F18', '@F20'] }, async ({ page }) => {
      await page.setViewportSize({ width, height })
      api = await mockApi(page, { signedIn: true })
      api.changeRide(3, { startzeit: `${today()}T09:00:00`, geplantesEnde: `${today()}T10:00:00` }, [])
      await page.goto('/dashboard')
      await page.addStyleTag({ content: `html { font-size: ${percent}% }` })

      const dialog = await openToday(page)
      const close = dialog.getByRole('button', { name: 'Dialog schließen' })
      const takeRide = dialog.getByRole('article').filter({ hasText: OPEN_RIDE }).getByRole('button', { name: 'Anmelden' })
      const question = dialog.getByRole('alert')
      // A box that hides what does not fit can be scrolled by the browser, but not by a finger.
      const expectWithinReach = async (button: Locator) => {
        const isStuck = () => dialog.evaluate(day => day.scrollTop > 0 && getComputedStyle(day).overflowY === 'hidden')
        expect(await isStuck(), 'the day is scrolled and cannot be scrolled back').toBe(false)
        await button.scrollIntoViewIfNeeded()
        expect(await isStuck(), 'a finger cannot scroll there').toBe(false)
        await expect(button).toBeInViewport({ ratio: 0.9 })
      }

      await expectWithinReach(takeRide)
      await takeRide.click()
      await expectWithinReach(question.getByRole('button', { name: 'Abbrechen' }))
      await question.getByRole('button', { name: 'Abbrechen' }).click()
      await expect(question).toHaveCount(0)
      await expectWithinReach(close)

      await expectWithinReach(takeRide)
      await takeRide.click()
      await expectWithinReach(question.getByRole('button', { name: 'Trotzdem anmelden' }))
      await question.getByRole('button', { name: 'Trotzdem anmelden' }).click()
      await expect(dialog.getByRole('status').filter({ hasText: 'Du fährst am' })).toContainText(OPEN_RIDE)
      await expectWithinReach(close)
      await close.click()
      await expect(dialog).toHaveCount(0)
    })
  }

  // The day may be scrolled down to the ride: the question still covers what is on the screen. It can be higher than
  // the screen itself. What is asked stays above the buttons then.
  for (const { width, height, percent } of [
    { width: 360, height: 740, percent: 100 },
    { width: 360, height: 740, percent: 200 },
    { width: 320, height: 568, percent: 200 },
    { width: 667, height: 331, percent: 200 },
  ]) {
    test(`the question whether to delete a ride stands on the screen at ${width}x${height} with letters at ${percent} %`, { tag: '@F20' }, async ({ page }) => {
      await page.setViewportSize({ width, height })
      api = await mockApi(page, { signedIn: true, role: 'disponent' })
      await page.goto('/dashboard')
      await page.addStyleTag({ content: `html { font-size: ${percent}% }` })

      const dialog = await openToday(page)
      const remove = dialog.getByRole('article').filter({ hasText: OPEN_RIDE }).getByRole('button', { name: 'Löschen' })
      await remove.scrollIntoViewIfNeeded()
      await dialog.evaluate(day => day.scrollTo({ top: day.scrollHeight, behavior: 'instant' }))
      await remove.click()

      const question = dialog.getByRole('heading', { name: 'Fahrt wirklich löschen?' })
      const isOnTop = (button: Locator) => button.evaluate(element => {
        const { x, y, width, height } = element.getBoundingClientRect()
        return element.contains(document.elementFromPoint(x + width / 2, y + height / 2))
      })
      await expect(question).toBeInViewport({ ratio: 1 })
      const covered = await dialog.getByRole('button', { name: 'Dialog schließen' }).or(remove).evaluateAll(buttons => buttons.every(button => {
        const { x, y, width, height } = button.getBoundingClientRect()
        const [middleX, middleY] = [x + width / 2, y + height / 2]
        if (middleY < 0 || middleY > innerHeight) return true
        return !button.contains(document.elementFromPoint(middleX, middleY))
      }))
      expect(covered, 'nothing of the day can be pressed behind the question').toBe(true)
      // At the very top of its box, and with all of the box in reach nothing is hidden behind it.
      const { above, hidden } = await question.evaluate(heading => {
        const [box, own] = [heading.parentElement!, heading.getBoundingClientRect()]
        const isHigher = box.scrollHeight > box.clientHeight
        return { above: own.top - box.getBoundingClientRect().top, hidden: isHigher ? 0 : own.bottom - heading.nextElementSibling!.getBoundingClientRect().top }
      })
      expect(above, 'nothing shows above the question').toBeLessThanOrEqual(1)
      expect(hidden, 'nothing is hidden behind the question').toBeLessThanOrEqual(0)
      for (const name of ['Abbrechen', 'Endgültig löschen', 'Abbrechen']) {
        const button = dialog.getByRole('button', { name })
        await button.focus()
        await expect(button).toBeInViewport({ ratio: 0.9 })
        expect(await isOnTop(button), `${name} is not behind the question`).toBe(true)
        await expect(question).toBeInViewport({ ratio: 1 })
      }
      await dialog.getByRole('button', { name: 'Abbrechen' }).click()
      await expect(remove).toBeInViewport()
    })
  }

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

  test('the form of a ride says when the vehicles could not be loaded', { tag: '@F09' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.route(url => url.pathname === '/api/v1/vehicles', route => route.fulfill({ status: 500 }))
    await page.goto('/dashboard')
    await (await openToday(page)).getByRole('button', { name: 'Neue Fahrt erstellen' }).click()
    const form = page.getByRole('dialog', { name: 'Neue Fahrt erstellen' })
    for (const type of ['Standardfahrt', 'Vermietung']) {
      await form.getByRole('button', { name: type }).click()
      await expect(form.getByRole('button', { pressed: true })).toHaveText([type])
      await expect(form.getByRole('alert')).toHaveText('Die Fahrzeuge konnten nicht geladen werden. Bitte die Seite neu laden.')
      await expect(form.getByText('Kein Fahrzeug verfügbar.')).toHaveCount(0)
    }
    await expectMobileLayout(page)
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
    await expect(form.getByText('Die Fahrzeuge werden geladen …')).toBeVisible()
    await expect(form.getByText('Kein Fahrzeug verfügbar.')).toHaveCount(0)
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

test('the arrows for the order of the passengers are large enough for a finger', { tag: '@F07' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true, role: 'disponent' })
  await page.goto('/dashboard')
  const day = await openToday(page)
  await day.getByRole('article').filter({ has: page.getByRole('heading', { name: OWN_RIDE }) }).getByRole('button', { name: 'Bearbeiten' }).click()

  const form = page.getByRole('dialog', { name: 'Fahrt bearbeiten' })
  const arrows = form.getByRole('button', { name: /^Fahrgast \d nach (oben|unten)$/ })
  await expect(arrows).toHaveCount(4)
  for (const arrow of await arrows.all()) {
    const { width, height } = (await arrow.boundingBox())!
    expect(Math.min(width, height)).toBeGreaterThanOrEqual(44)
  }
  // By touch dragging would scroll.
  await expect(form.getByTestId('passenger-grip')).toHaveCount(2)
  await expect(form.getByTestId('passenger-grip').first()).toBeHidden()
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
    const saved = articleOf(await openToday(page), OWN_RIDE)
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
        : new URL(response.url()).pathname === '/api/v1/rides' && response.url().includes('initiativeId=1'))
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

  test('an initiative with accounts cannot be deleted', { tag: '@F14' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    const reason = 'Dieser Initiative sind noch 2 Konten ohne Admin-Rolle zugeordnet.'
    const affected = { users: 2, vehicles: 0, maintenanceRecords: 0, damageReports: 0, rides: 0, passengers: 0, rideSegments: 0, notices: 0, rentalRequests: 0, blockedPeriods: 0 }
    await page.route(url => url.pathname === '/api/v1/users/me', route =>
      route.fulfill({ json: { ...driver, activeRole: 'admin', roles: ['admin'] } }))
    await page.route(url => url.pathname === '/api/v1/admin/initiatives', route =>
      route.fulfill({ json: [{ id: 2, name: 'Zweite Initiative', beschreibung: null, angelegtAm: '2026-11-05T00:00:00Z', geaendertAm: null }] }))
    await page.route(url => url.pathname === '/api/v1/admin/initiatives/2/delete-preview', route =>
      route.fulfill({ json: { initiativeId: 2, initiativeName: 'Zweite Initiative', canDelete: false, isDefault: false, reason, affected } }))
    await page.goto('/initiativen')

    await page.getByRole('button', { name: 'Löschen', exact: true }).click()
    const dialog = page.getByRole('dialog', { name: 'Initiative löschen' })
    await expect(dialog.getByText(reason)).toBeVisible()
    await expect(dialog.getByRole('button', { name: 'Löschen', exact: true })).toBeDisabled()
  })

  // The button to save is always in sight, the field of the initiative is far away from the beginning or the end.
  for (const [kind, path] of [['vehicles', '/fahrzeuginfos'], ['passengers', '/fahrgastinfos']] as const) {
    test(`the reason why ${kind} cannot move to another initiative is in sight`, { tag: '@F14' }, async ({ page }) => {
      const reason = 'Das ist noch für 1 Fahrt der bisherigen Initiative eingeplant. Bitte ändere zuerst diese Fahrt, dann ist der Wechsel der Initiative möglich.'
      api = await mockApi(page, { signedIn: true, role: 'admin' })
      await page.route(url => ['/api/v1/admin/initiatives', '/api/v1/initiatives/options'].includes(url.pathname), route =>
        route.fulfill({ json: [{ id: 1, name: 'Testinitiative' }, { id: 2, name: 'Zweite Initiative' }] }))
      await page.route(url => /^\/api\/v1\/vehicles\/1\/\w+$/.test(url.pathname), route => route.fulfill({ json: [] }))
      await page.route(url => url.pathname === '/api/v1/passengers', route =>
        route.fulfill({ json: [{ id: 1, vorname: 'Anna', nachname: 'Musterfrau', aktiv: true, initiativeId: 1, initiativeName: 'Testinitiative' }] }))
      await page.route(url => new RegExp(`^/api/v1/${kind}/\\d+$`).test(url.pathname), route =>
        route.request().method() === 'PUT' ? route.fulfill({ status: 409, json: reason }) : route.fallback())
      await page.goto(path)

      await page.getByRole('checkbox').or(page.getByRole('button', { name: 'Details' })).filter({ visible: true }).first().click()
      await page.getByRole('button', { name: /bearbeiten/i }).filter({ visible: true }).first().click()
      const dialog = page.getByRole('dialog', { name: /bearbeiten/i })
      await dialog.getByRole('combobox').filter({ hasText: 'Zweite Initiative' }).selectOption({ label: 'Zweite Initiative' })
      await dialog.getByRole('button', { name: /speichern/i }).click()

      await expect(dialog.getByRole('alert')).toHaveText(reason)
      await expect(dialog.getByRole('alert')).toBeInViewport({ ratio: 1 })
    })
  }

  // Of two quick changes the second one starts before the first one is answered.
  for (const accepted of [null, 2, 3]) {
    test(`the list shows the initiative that was saved, of two quick changes ${accepted === null ? 'none' : accepted === 2 ? 'the first' : 'the second'}`, { tag: '@F14' }, async ({ page }) => {
      const reason = 'Diese Person ist noch für 1 Fahrt der bisherigen Initiative eingeplant.'
      const initiatives = [1, 2, 3].map(id => ({ id, name: `Initiative ${id}` }))
      const user = { ...driver, initiative: initiatives[0], accountStatus: 'active' }
      api = await mockApi(page, { signedIn: true, role: 'admin' })
      await page.route(url => url.pathname === '/api/v1/initiatives/options', route => route.fulfill({ json: initiatives }))
      await page.route(url => url.pathname === '/api/v1/roles', route => route.fulfill({ json: [{ id: 1, name: 'Fahrer' }] }))
      await page.route(url => url.pathname === '/api/v1/users', route =>
        route.fulfill({ json: { items: [user], page: 1, pageSize: 10, totalItems: 1, totalPages: 1 } }))
      const asked: number[] = []
      let goOn = () => {}
      const allowed = new Promise<void>(resolve => { goOn = resolve })
      await page.route(url => url.pathname === `/api/v1/users/${user.id}/initiative`, async route => {
        const { initiativeId } = route.request().postDataJSON() as { initiativeId: number }
        asked.push(initiativeId)
        await allowed
        // The answer to the first change takes longer.
        if (initiativeId === 2) await new Promise(resolve => setTimeout(resolve, 200))
        await route.fulfill(initiativeId === accepted ? { json: initiatives[initiativeId - 1] } : { status: 409, json: reason })
      })
      await page.goto('/rollenverteilung')

      const initiative = page.getByRole('combobox').filter({ hasText: 'Initiative 3', visible: true })
      await initiative.selectOption('2')
      await initiative.selectOption('3')
      const last = page.waitForResponse(response => response.url().endsWith('/initiative') && response.request().postDataJSON().initiativeId === 3)
      goOn()
      await settled(page, last)

      await expect(page.getByText(reason)).toBeInViewport({ ratio: 1 })
      await expect(initiative).toHaveValue(String(accepted ?? 1))
      expect(asked).toEqual([2, 3])
    })
  }

  test('tapping twice adds a passenger only once', { tag: '@F02' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    let added = 0
    await page.route(url => url.pathname === '/api/v1/passengers', async route => {
      if (route.request().method() !== 'POST') return route.fallback()
      added++
      await new Promise(resolve => setTimeout(resolve, 300))
      return route.fulfill({ json: { ...route.request().postDataJSON(), id: added, initiativeId: 1, initiativeName: 'Testinitiative' } })
    })
    await page.goto('/fahrgastinfos')
    await page.getByRole('button', { name: /hinzufügen/i }).click()
    const dialog = page.getByRole('dialog', { name: 'Fahrgast hinzufügen' })
    await dialog.getByRole('textbox').nth(0).fill('Anna')
    await dialog.getByRole('textbox').nth(1).fill('Musterfrau')
    await dialog.getByRole('button', { name: 'Fahrgast anlegen' }).dblclick()
    await dialog.getByRole('textbox').nth(1).press('Enter')

    await expect(dialog).toBeHidden()
    expect(added).toBe(1)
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

  // The server names the kind of a link in words.
  test('a saved link of the footer can be changed', { tag: '@F01' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    const link = {
      id: 'a1', label: 'Impressum', linkType: 'InternalPage', sitePageId: 'p1', sitePageSlug: 'impressum', externalUrl: null,
      sortOrder: 1, isActive: true, openInNewTab: false, createdAt: '2026-11-05T00:00:00', updatedAt: '2026-11-05T00:00:00', updatedByUserId: null,
    }
    let sent: Record<string, unknown> = {}
    await page.route(url => url.pathname === '/api/v1/users/me', route =>
      route.fulfill({ json: { ...driver, activeRole: 'admin', roles: ['admin'] } }))
    await page.route(url => url.pathname === '/api/v1/admin/pages', route =>
      route.fulfill({ json: { pages: [{ id: 'p1', slug: 'impressum', title: 'Impressum', content: 'Test', isPublished: true }] } }))
    await page.route(url => url.pathname === '/api/v1/admin/footer-links', route => route.fulfill({ json: { links: [link] } }))
    await page.route(url => url.pathname === `/api/v1/admin/footer-links/${link.id}`, route => {
      sent = route.request().postDataJSON()
      return route.fulfill({ json: { ...link, ...sent } })
    })
    await page.goto('/admin/footer-links')

    await expect(page.getByText('/pages/impressum')).toBeVisible()
    await page.getByRole('button', { name: 'Bearbeiten' }).click()
    await expect(page.getByLabel('Interne Seite', { exact: true })).toHaveValue('p1')
    await page.getByRole('textbox', { name: 'Label' }).fill('Impressum und Kontakt')
    await page.getByRole('button', { name: /speichern/i }).click()

    await expect(page.getByText('Footer-Link wurde aktualisiert.')).toBeVisible()
    expect(sent).toMatchObject({ label: 'Impressum und Kontakt', linkType: 'InternalPage', sitePageId: 'p1', externalUrl: null })
  })

  // Without an answer the cookie still counts, so the next visit must not sign the person in again.
  for (const failure of ['offline', 'server error'] as const) {
    test(`signing out stays signed out and is made up for later: ${failure}`, { tag: '@F01' }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true })
      let attempts = 0
      await page.route(url => url.pathname === '/api/v1/auth/logout', route => {
        attempts += 1
        if (attempts > 2) return route.fallback()
        return failure === 'offline' ? route.abort('internetdisconnected') : route.fulfill({ status: 500 })
      })
      await page.goto('/dashboard')
      await page.getByRole('button', { name: 'Navigation öffnen' }).click()
      await page.getByRole('button', { name: 'Abmelden' }).click()
      await expect(page.getByText('Das Abmelden ist noch nicht abgeschlossen.')).toBeVisible()

      await page.goto('/dashboard')
      await expect(page.getByRole('button', { name: 'Login', exact: true })).toBeVisible()
      await expect(page.getByText('Das Abmelden ist noch nicht abgeschlossen.')).toBeVisible()
      expect(attempts).toBe(2)

      await page.goto('/dashboard')
      await expect(page.getByRole('button', { name: 'Login', exact: true })).toBeVisible()
      await expect(page.getByText('Das Abmelden ist noch nicht abgeschlossen.')).toBeHidden()
      expect(attempts).toBe(3)

      await page.getByLabel('E-Mail-Adresse').fill(driver.email)
      await page.getByLabel('Passwort', { exact: true }).fill(password)
      await page.getByRole('button', { name: 'Login', exact: true }).click()
      await expect(page.getByRole('button', { name: 'Tag', exact: true })).toBeVisible()
      await page.reload()
      await expect(page.getByRole('button', { name: 'Tag', exact: true })).toBeVisible()
      expect(attempts).toBe(3)
    })
  }

  test('the next person to sign in makes up for the logout first', { tag: '@F01' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    const calls: string[] = []
    page.on('request', request => {
      const name = new URL(request.url()).pathname.split('/api/v1/auth/')[1]
      if (name === 'logout' || name === 'login') calls.push(name)
    })
    await page.route(url => url.pathname === '/api/v1/auth/logout', route => route.abort('internetdisconnected'), { times: 1 })
    await page.goto('/dashboard')
    await page.getByRole('button', { name: 'Navigation öffnen' }).click()
    await page.getByRole('button', { name: 'Abmelden' }).click()
    await expect(page.getByText('Das Abmelden ist noch nicht abgeschlossen.')).toBeVisible()

    await page.getByLabel('E-Mail-Adresse').fill(driver.email)
    await page.getByLabel('Passwort', { exact: true }).fill(password)
    await page.getByRole('button', { name: 'Login', exact: true }).click()
    await expect(page.getByRole('button', { name: 'Tag', exact: true })).toBeVisible()
    await page.reload()

    await expect(page.getByRole('button', { name: 'Tag', exact: true })).toBeVisible()
    expect(calls).toEqual(['logout', 'logout', 'login'])
  })

  // Signed out while the profile is still loading: the late answer does not replace who signed in since.
  test('a late answer of an earlier session does not change who is signed in', { tag: '@F15' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    const earlier = { ...driver, id: 4, email: 'vorher@example.invalid' }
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
    const timeline = page.getByRole('region', { name: 'Zeitleiste' })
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
    const timeline = page.getByRole('region', { name: 'Zeitleiste' })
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
    const loaded = page.waitForResponse(`**/api/v1/users/${driver.id}`)
    await open.click()

    const dialog = page.getByRole('dialog', { name: 'Profil von Erika Beispiel bearbeiten' })
    await expect(dialog.getByLabel('Straße und Hausnummer')).toHaveValue(driver.strasse)
    const { fahrer: { version } } = await (await loaded).json() as { fahrer: { version: string } }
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
    await expect(dialog.getByRole('alert')).toBeInViewport({ ratio: 1 })
    await expect(dialog.getByLabel('Ort')).toHaveValue('Neustadt')
    await expectMobileLayout(page)

    const sent = page.waitForRequest(request => request.method() === 'PUT')
    await phone.fill('0987 654321')
    await dialog.getByRole('button', { name: 'Speichern', exact: true }).click()
    // Nothing else, so that the disposition cannot change the account by mistake.
    expect((await sent).postDataJSON()).toEqual({
      telefonnummer: '0987 654321', strasse: driver.strasse, postleitzahl: driver.postleitzahl, ort: 'Neustadt', bemerkung: 'Nur dienstags', version,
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
      expect.poll(() => page.getByRole('checkbox', { name: /auswählen$/ }).evaluateAll(boxes => boxes.map(box => box.getAttribute('aria-label')))).toEqual(names)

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
    // The button cannot take the focus back.
    await expect(page.getByText('0 von 1 angezeigt')).toBeFocused()
  })

  for (const { kind, save, path } of [
    { kind: 'Abwesenheit', save: 'Abwesenheit speichern', path: '/api/v1/drivers/7/absences' },
    { kind: 'Dienstzeit', save: 'Dienstzeit speichern', path: '/api/v1/drivers/7/duty-times' },
  ]) {
    test(`nothing changes in the form while it is being saved, ${kind}`, { tag: '@F04' }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true })
      let answer = () => {}
      const isAnswered = new Promise<void>(resolve => { answer = resolve })
      await page.route(url => url.pathname === path, async route => {
        if (route.request().method() === 'POST') await isAnswered
        await route.fallback()
      })
      await page.goto('/profil')
      const form = page.getByRole('form', { name: `${kind} eintragen` })
      await page.getByRole('button', { name: `${kind} eintragen` }).click()
      if (kind === 'Abwesenheit') {
        await form.getByLabel('Art').selectOption('Urlaub')
        await form.getByLabel('Datum von').fill(dayFromToday(3))
      } else {
        await form.getByRole('button', { name: 'Samstag' }).click()
        await form.getByLabel('Uhrzeit von: Stunde').selectOption('09')
        await form.getByLabel('Uhrzeit bis: Stunde').selectOption('17')
      }
      await form.getByRole('button', { name: save }).click()

      const sending = form.getByRole('button', { name: 'Wird gespeichert …' })
      await expect(sending).toBeFocused()
      await expect(form.getByRole('button', { name: 'Abbrechen' })).toBeDisabled()
      await expect(kind === 'Abwesenheit' ? form.getByLabel('Art') : form.getByLabel('Uhrzeit von: Stunde')).toBeDisabled()
      answer()
      await expect(page.getByRole('button', { name: `${kind} eintragen` })).toBeFocused()
    })

    test(`the window of a driver stays until the answer is there, ${kind}`, { tag: ['@F04', '@F20'] }, async ({ page }) => {
      api = await mockApi(page, { signedIn: true, role: 'disponent' })
      let answer = () => {}
      const isAnswered = new Promise<void>(resolve => { answer = resolve })
      await page.route(url => url.pathname === path, async route => {
        if (route.request().method() !== 'POST') return route.fallback()
        await isAnswered
        return route.fulfill({ status: 409, json: 'Das überschneidet sich mit einem anderen Eintrag.' })
      })
      await page.goto('/fahrerinfos')
      await page.getByRole('checkbox', { name: 'Erika Beispiel auswählen' }).check()
      await page.getByRole('button', { name: `${kind}en`, exact: true }).click()
      const dialog = page.getByRole('dialog', { name: `${kind}en von Erika Beispiel` })
      const close = dialog.getByRole('button', { name: 'Dialog schließen' })
      await dialog.getByRole('button', { name: `${kind} eintragen` }).click()
      if (kind === 'Abwesenheit') {
        await dialog.getByLabel('Art').selectOption('Urlaub')
        await dialog.getByLabel('Datum von').fill(dayFromToday(3))
      } else {
        await dialog.getByRole('button', { name: 'Samstag' }).click()
        await dialog.getByLabel('Uhrzeit von: Stunde').selectOption('09')
        await dialog.getByLabel('Uhrzeit bis: Stunde').selectOption('17')
      }
      await dialog.getByRole('button', { name: save }).click()

      // Closed now, the refusal would be told to nobody.
      await expect(close).toBeDisabled()
      answer()
      await expect(dialog.getByRole('alert')).toHaveText('Das überschneidet sich mit einem anderen Eintrag.')
      await close.click()
      await expect(dialog).toHaveCount(0)
    })
  }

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
    const choice = form.getByRole('option', { name: /^Erika Beispiel/ })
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

  test('the signs for absent drivers and a blocked vehicle fit into one day of the month', { tag: ['@F04', '@F19'] }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    api.drivers.push(...furtherDrivers)
    const wholeDay = { von: `${today()}T00:00:00`, bis: `${dayFromToday(1)}T00:00:00` }
    api.absences = [7, furtherDrivers[0].fahrerId].map((fahrerId, index) => ({ id: index + 1, fahrerId, ...wholeDay, art: 'Urlaub' }))
    api.blockedPeriods = [{ id: 900, fahrzeugId: 1, ...wholeDay, grund: 'Werkstatt' }]
    await page.goto('/dashboard')

    const day = page.getByRole('button', { name: /, abwesend: .+\. Gesperrt: Bürgerbus 1 \(ganztägig\)$/ })
    await expect(day.getByTitle(/^Abwesend/)).toHaveText('2')
    const { x, width } = (await day.boundingBox())!
    const signs = await day.locator('svg').filter({ visible: true }).all()
    expect(signs).toHaveLength(2)
    for (const sign of signs) {
      const box = (await sign.boundingBox())!
      expect.soft(box.x).toBeGreaterThanOrEqual(x)
      expect.soft(box.x + box.width).toBeLessThanOrEqual(x + width - 2)
    }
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
    api.occupancy = [
      { fahrzeugId: 1, von: `${day}T09:30:00`, bis: `${day}T10:30:00` },
      ...[18, 19, 20, 21].map(hour => ({ fahrzeugId: 1, von: `${day}T${hour}:00:00`, bis: `${day}T${hour}:30:00` })),
    ]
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
    await expect(form.getByRole('status').getByRole('listitem')).toHaveCount(5)
    await expect(form.getByRole('status')).toContainText(taken)
    await expect(send).toBeEnabled()

    await fillPeriod(form, day)
    await expect(form.getByRole('alert')).toContainText('Das Fahrzeug ist in dieser Zeit schon belegt:')
    await expect(form.getByRole('alert')).toContainText(taken)
    await expect(send).toBeDisabled()
    // The times are still there to look for a gap.
    await expect(form.getByRole('group', { name: 'Belegte Zeiten' }).getByRole('listitem')).toHaveCount(5)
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
      rentalRequest(3, dayFromToday(7), { status: 'Entfallen', bearbeitetAm: `${today()}T08:00:00Z` }),
      rentalRequest(1, dayFromToday(5), { status: 'Abgelehnt', antwort: 'An diesem Tag ist die Werkstatt dran.', bearbeitetAm: `${today()}T07:00:00Z` }),
    ]
    await page.goto('/dashboard')

    await page.getByRole('button', { name: 'Navigation öffnen' }).click()
    await page.getByRole('button', { name: 'Meine Mietanfragen' }).click()
    await expect(page).toHaveURL(/\/mietanfragen$/)
    await expect(page.getByRole('heading', { name: 'Offen (1)' })).toBeVisible()
    await expect(page.getByRole('article').last()).toContainText('An diesem Tag ist die Werkstatt dran.')
    // Accepted, and later taken out of the calendar.
    const cancelled = page.getByRole('article').filter({ hasText: 'findet aber nicht mehr statt' })
    await expect(cancelled.getByText('Entfallen', { exact: true })).toBeVisible()
    await expect(cancelled.getByText('Angenommen', { exact: true })).toHaveCount(0)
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

  test('vehicles that could not be loaded can be loaded again', { tag: '@F16' }, async ({ page }) => {
    const failed = 'Der Server ist gerade nicht erreichbar.'
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    api.rentalRequests = [rentalRequest(1, dayFromToday(5))]
    let isFailing = true
    await page.route(url => url.pathname === '/api/v1/vehicles', route => isFailing ? route.fulfill({ status: 503, json: { detail: failed } }) : route.fallback())
    await page.goto('/mietanfragen')

    await page.getByRole('button', { name: 'Annehmen' }).click()
    const dialog = page.getByRole('dialog', { name: 'Mietanfrage annehmen' })
    await expect(dialog.getByRole('alert')).toContainText(failed)
    // Another time does not bring the vehicles, so the message stays.
    await dialog.getByLabel('Uhrzeit von: Stunde').selectOption('11')
    await expect(dialog.getByRole('alert')).toContainText(failed)
    await expect(dialog.getByRole('button', { name: 'Anfrage annehmen' })).toBeDisabled()
    await expectMobileLayout(page)

    isFailing = false
    await dialog.getByRole('button', { name: 'Erneut versuchen' }).click()
    await expect(dialog.getByLabel('Fahrzeug')).toHaveValue('1')
    await expect(dialog.getByRole('alert')).toHaveCount(0)
    await expect(dialog.getByLabel('Uhrzeit von: Stunde')).toHaveValue('11')
    await expect(dialog).toBeFocused()
  })

  test('nothing can be changed while the decision is being sent', { tag: '@F16' }, async ({ page }) => {
    const day = dayFromToday(5)
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    api.rentalRequests = [rentalRequest(1, day)]
    api.occupancy = [{ fahrzeugId: 1, von: `${day}T10:00:00`, bis: `${day}T11:00:00` }]
    let answer = () => {}
    const isAnswered = new Promise<void>(resolve => { answer = resolve })
    await page.route(url => url.pathname.endsWith('/accept'), async route => { await isAnswered; await route.fallback() })
    await page.goto('/mietanfragen')

    await page.getByRole('button', { name: 'Annehmen' }).click()
    const dialog = page.getByRole('dialog', { name: 'Mietanfrage annehmen' })
    const hour = dialog.getByLabel('Uhrzeit von: Stunde')
    await expect(dialog.getByRole('button', { name: 'Anfrage annehmen' })).toBeEnabled()
    // Sent with the keyboard from a field.
    await dialog.getByLabel('Datum von').press('Enter')

    await expect(hour).toBeDisabled()
    await expect(dialog.getByRole('button', { name: 'Wird gesendet …' })).toBeFocused()
    await expect(dialog.getByRole('button', { name: 'Abbrechen' })).toBeDisabled()
    await expect(dialog.getByRole('button', { name: 'Dialog schließen' })).toBeDisabled()
    answer()
    await expect(dialog.getByRole('button', { name: 'Trotzdem annehmen' })).toBeFocused()
    await expect(hour).toBeEnabled()
  })

  test('the disposition rejects a request with a reason', { tag: '@F16' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    // More than fit on the screen.
    const others = [1, 2, 3, 4].map(id => rentalRequest(id, dayFromToday(5), { mieter: `Verein ${id}` }))
    api.rentalRequests = [...others, rentalRequest(5, dayFromToday(6))]
    await page.goto('/mietanfragen')

    const card = page.getByRole('article', { name: /^Sportverein Musterstadt/ })
    await card.getByRole('button', { name: 'Ablehnen' }).click()
    const dialog = page.getByRole('dialog', { name: 'Mietanfrage ablehnen' })
    await dialog.getByLabel('Nachricht an den Gast').fill('An diesem Tag ist die Werkstatt dran.')
    await expectMobileLayout(page)
    await dialog.getByRole('button', { name: 'Anfrage ablehnen' }).click()

    await expect(dialog).toBeHidden()
    // The page was scrolled down to the request. The confirmation comes into sight and takes the focus.
    const notice = page.getByRole('status').filter({ hasText: 'Die Anfrage von Sportverein Musterstadt ist abgelehnt.' })
    await expect(notice).toBeFocused()
    await expect(notice).toBeInViewport({ ratio: 1 })
    await expect(card).toContainText('An diesem Tag ist die Werkstatt dran.')
    await expect(card.getByRole('button', { name: 'Ablehnen' })).toHaveCount(0)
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

test.describe('F03 target addresses', () => {
  // A table from the tablet on, cards on a phone.
  const names = (page: Page) => page.getByRole('main').evaluate(main =>
    [...main.querySelectorAll('article h2, tbody td:nth-child(2)')].filter(entry => entry.checkVisibility()).map(entry => entry.textContent))
  const entry = (page: Page, name: string) => page.getByLabel(new RegExp(`^${name} (auswählen|ausgewählt)$`)).filter({ visible: true })

  test('the disposition adds, changes and deletes a target address', { tag: '@F03' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    api.targetAddresses = [
      targetAddress(1, 'Gemeinschaftspraxis am Marktplatz Dr. Musterfrau', { hinweise: 'Eingang über den Hof.\nDer Aufzug ist rechts neben der Apotheke.' }),
      targetAddress(2, 'Zentrum für Rehabilitation'),
    ]
    await page.goto('/dashboard')

    // Right below the passengers.
    await page.getByRole('button', { name: 'Navigation öffnen' }).click()
    const menu = page.getByRole('dialog', { name: 'Navigation' })
    const items = await menu.getByRole('button').allTextContents()
    expect(items[items.indexOf('Fahrgastinfos') + 1]).toBe('Zieladressen')
    await menu.getByRole('button', { name: 'Zieladressen' }).click()
    await expect(page).toHaveURL(/\/zieladressen$/)
    await expect(page.getByRole('heading', { name: 'Zieladressen' })).toBeVisible()
    await expect(entry(page, 'Zentrum für Rehabilitation')).toBeVisible()
    await expect(page.getByLabel('Initiative filtern')).toHaveCount(0)
    await expect(page.getByRole('button', { name: 'Bearbeiten' })).toBeDisabled()
    await expectMobileLayout(page)

    await page.getByPlaceholder(/^Suche nach/).fill('Rehabilitation')
    await expect.poll(() => names(page)).toEqual(['Zentrum für Rehabilitation'])
    await page.getByRole('button', { name: 'Zieladresse hinzufügen' }).click()
    const add = page.getByRole('dialog', { name: 'Zieladresse hinzufügen' })
    await expect(add.getByLabel('Initiative')).toHaveCount(0)
    await add.getByLabel('Bezeichnung').fill('Ärztehaus')
    await add.getByRole('button', { name: 'Zieladresse anlegen' }).click()
    await expect(add.getByRole('alert')).toHaveText('Bitte gib eine Adresse an.')
    await expectMobileLayout(page)
    await add.getByLabel('Adresse').fill('Ringstraße 3, 12345 Musterstadt')
    await add.getByRole('button', { name: 'Zieladresse anlegen' }).click()

    // The new one is in sight and selected, although the search did not match it.
    await expect(add).toBeHidden()
    await expect.poll(() => names(page)).toEqual(['Ärztehaus', 'Gemeinschaftspraxis am Marktplatz Dr. Musterfrau', 'Zentrum für Rehabilitation'])
    await page.getByRole('button', { name: 'Bearbeiten' }).click()
    const edit = page.getByRole('dialog', { name: 'Zieladresse bearbeiten' })
    await expect(edit.getByLabel('Adresse')).toHaveValue('Ringstraße 3, 12345 Musterstadt')
    await edit.getByLabel('Bezeichnung').fill('Ärztehaus Nord')
    await edit.getByLabel('Hinweise').fill('Zweiter Stock')
    await edit.getByRole('button', { name: 'Änderungen speichern' }).click()
    await expect(edit).toBeHidden()
    await expect(entry(page, 'Ärztehaus Nord')).toBeVisible()
    await expect(page.getByText('Zweiter Stock').filter({ visible: true })).toBeVisible()

    await page.getByRole('button', { name: 'Zieladresse löschen' }).click()
    const question = page.getByRole('dialog', { name: 'Zieladresse löschen' })
    await expect(question).toContainText('„Ärztehaus Nord“')
    await question.getByRole('button', { name: 'Abbrechen' }).click()
    expect(api.targetAddresses).toHaveLength(3)
    await page.getByRole('button', { name: 'Zieladresse löschen' }).click()
    await question.getByRole('button', { name: 'Zieladresse löschen' }).click()
    await expect.poll(() => names(page)).toEqual(['Gemeinschaftspraxis am Marktplatz Dr. Musterfrau', 'Zentrum für Rehabilitation'])
    await expect(page.getByRole('button', { name: 'Zieladresse löschen' })).toBeDisabled()
    expect(api.targetAddresses.map(({ id }) => id)).toEqual([1, 2])
  })

  test('an admin sorts, filters by initiative and chooses the initiative', { tag: '@F03' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'admin' })
    const neighbour = { initiativeId: 2, initiativeName: 'Nachbarinitiative Oberdorf' }
    api.targetAddresses = [targetAddress(1, 'Bahnhof'), targetAddress(2, 'Ärztehaus', neighbour), targetAddress(3, 'Zahnarzt', neighbour)]
    await page.goto('/zieladressen')

    await expect.poll(() => names(page)).toEqual(['Ärztehaus', 'Bahnhof', 'Zahnarzt'])
    await page.getByLabel('Bezeichnung sortieren').selectOption('Z-A')
    await expect.poll(() => names(page)).toEqual(['Zahnarzt', 'Bahnhof', 'Ärztehaus'])
    await entry(page, 'Bahnhof').click()
    await expect(page.getByRole('button', { name: 'Zieladresse löschen' })).toBeEnabled()
    await page.getByLabel('Initiative filtern').selectOption('Nachbarinitiative Oberdorf')
    await expect.poll(() => names(page)).toEqual(['Zahnarzt', 'Ärztehaus'])
    // The selected one is out of sight, so nothing can happen to it.
    await expect(page.getByRole('button', { name: 'Zieladresse löschen' })).toBeDisabled()
    await expectMobileLayout(page)

    await page.getByRole('button', { name: 'Zieladresse hinzufügen' }).click()
    const add = page.getByRole('dialog', { name: 'Zieladresse hinzufügen' })
    await expect(add.getByLabel('Initiative')).toHaveValue('2')
    await add.getByLabel('Bezeichnung').fill('Rathaus')
    await add.getByLabel('Adresse').fill('Marktplatz 1, 12345 Musterstadt')
    await add.getByLabel('Initiative').selectOption('Testinitiative')
    await expectMobileLayout(page)
    await add.getByRole('button', { name: 'Zieladresse anlegen' }).click()

    await expect(page.getByLabel('Initiative filtern')).toHaveValue('')
    await expect.poll(() => names(page)).toEqual(['Zahnarzt', 'Rathaus', 'Bahnhof', 'Ärztehaus'])
    expect(api.targetAddresses.at(-1)).toMatchObject({ bezeichnung: 'Rathaus', initiativeId: 1 })
  })

  test('a target address deleted by somebody else disappears', { tag: '@F03' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    api.targetAddresses = [targetAddress(1, 'Bahnhof')]
    await page.goto('/zieladressen')
    await entry(page, 'Bahnhof').click()
    api.targetAddresses = []

    // Editing says so and keeps the entries.
    await page.getByRole('button', { name: 'Bearbeiten' }).click()
    const edit = page.getByRole('dialog', { name: 'Zieladresse bearbeiten' })
    await edit.getByLabel('Hinweise').fill('Gleis 1')
    await edit.getByRole('button', { name: 'Änderungen speichern' }).click()
    await expect(edit.getByRole('alert')).toHaveText('Diese Zieladresse gibt es nicht mehr.')
    await expect(edit.getByLabel('Hinweise')).toHaveValue('Gleis 1')
    await edit.getByRole('button', { name: 'Abbrechen' }).click()

    await page.getByRole('button', { name: 'Zieladresse löschen' }).click()
    await page.getByRole('dialog').getByRole('button', { name: 'Zieladresse löschen' }).click()
    await expect(page.getByRole('alert')).toHaveText('Diese Zieladresse gibt es nicht mehr.')
    await expect(page.getByText('Noch keine Zieladresse vorhanden.').filter({ visible: true })).toBeVisible()
  })

  test('a deletion that fails says so next to the buttons', { tag: '@F03' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    api.targetAddresses = ['Ärztehaus', 'Bahnhof', 'Klinik', 'Rathaus', 'Zahnarzt'].map((name, index) => targetAddress(index + 1, name, { hinweise: 'Eingang über den Hof.' }))
    await page.route(url => url.pathname === '/api/v1/target-addresses/5', route => route.fulfill({ status: 500, json: 'Das Löschen ist fehlgeschlagen.' }))
    await page.goto('/zieladressen')
    await entry(page, 'Zahnarzt').click()
    await page.getByRole('button', { name: 'Zieladresse löschen' }).click()
    await page.getByRole('dialog').getByRole('button', { name: 'Zieladresse löschen' }).click()

    await expect(page.getByRole('dialog')).toBeHidden()
    await expect(page.getByRole('alert')).toBeInViewport({ ratio: 0.99 })
    await expect(entry(page, 'Zahnarzt')).toBeVisible()
    await expectMobileLayout(page)

    // It is about the deletion, so it goes when something else has worked.
    await entry(page, 'Bahnhof').click()
    await page.getByRole('button', { name: 'Bearbeiten' }).click()
    await page.getByRole('button', { name: 'Änderungen speichern' }).click()
    await expect(page.getByRole('dialog')).toBeHidden()
    await expect(page.getByRole('alert')).toHaveCount(0)
  })

  test('a driver has no target addresses', { tag: '@F03' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    await page.goto('/zieladressen')

    await expect(page).toHaveURL(/\/dashboard$/)
    await page.getByRole('button', { name: 'Navigation öffnen' }).click()
    await expect(page.getByRole('button', { name: 'Abmelden' })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Zieladressen' })).toHaveCount(0)
  })
})

test.describe('F03 target addresses in a ride', () => {
  const station = 'Bahnhofstraße 45, 12345 Musterstadt'
  const doctors = 'Marktplatz 3, 12345 Musterstadt'

  async function openNewRide(page: Page) {
    await page.goto('/dashboard')
    const day = await openToday(page)
    await day.getByRole('button', { name: 'Neue Fahrt erstellen' }).click()
    return page.getByRole('dialog', { name: 'Neue Fahrt erstellen' })
  }

  test('a standard ride offers them and takes any other address as well', { tag: '@F03' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    api.targetAddresses = [targetAddress(1, 'Bahnhof'), targetAddress(2, 'Ärztehaus am Markt', { adresse: doctors })]
    const form = await openNewRide(page)
    const field = form.getByPlaceholder('Zieladresse', { exact: true })
    const suggestions = form.getByRole('listbox', { name: 'Gespeicherte Zieladressen' }).getByRole('option')

    // An empty field offers all of them, typing narrows them down by name or address.
    await expect(suggestions).toHaveCount(0)
    await field.click()
    await expect(suggestions).toHaveText([`Ärztehaus am Markt${doctors}`, `Bahnhof${station}`])
    expect(await findHorizontalOverflow(page)).toEqual([])
    expect((await suggestions.first().boundingBox())!.height).toBeGreaterThanOrEqual(MIN_TARGET_PX)
    await field.fill('ärzte')
    await expect(suggestions).toHaveCount(1)
    await suggestions.click()
    await expect(field).toHaveValue(doctors)
    await expect(field).toBeFocused()
    await expect(suggestions).toHaveCount(0)

    // With the keyboard. Escape only closes the suggestions.
    await field.fill('')
    await expect(suggestions).toHaveCount(2)
    await page.keyboard.press('Escape')
    await expect(suggestions).toHaveCount(0)
    await expect(form).toBeVisible()
    await field.fill('musterstadt')
    await page.keyboard.press('ArrowDown')
    await page.keyboard.press('ArrowDown')
    await expect(suggestions.nth(1)).toHaveAttribute('aria-selected', 'true')
    await page.keyboard.press('Enter')
    await expect(field).toHaveValue(station)

    // The way back starts where the way there ends, and its fields offer them too.
    await form.getByRole('checkbox', { name: 'Rückfahrt in dieser Fahrt' }).check()
    await expect(form.getByLabel('Abholort Rückfahrt')).toHaveValue(station)
    await form.getByLabel('Ziel Rückfahrt').fill('Markt')
    await suggestions.click()
    await expect(form.getByLabel('Ziel Rückfahrt')).toHaveValue(doctors)

    // What was typed stays, also when it fits to a suggestion that was not chosen.
    await field.fill('Bahnhof')
    await expect(suggestions).toHaveCount(1)
    await page.keyboard.press('Enter')
    await page.keyboard.press('Tab')
    await expect(suggestions).toHaveCount(0)
    await expect(field).toHaveValue('Bahnhof')
    await field.fill('Eigener Weg 7, 12345 Musterstadt')
    await expect(suggestions).toHaveCount(0)
    await form.getByPlaceholder('Hinweise').click()
    await expect(field).toHaveValue('Eigener Weg 7, 12345 Musterstadt')
  })

  test('a theme ride offers those of the initiative an admin has selected', { tag: '@F03' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'admin' })
    api.targetAddresses = [targetAddress(1, 'Bahnhof'), targetAddress(2, 'Ärztehaus am Markt', { adresse: doctors, initiativeId: 2 })]
    const form = await openNewRide(page)
    await form.getByRole('button', { name: 'Themenfahrt' }).click()
    const field = form.getByLabel('Zieladresse', { exact: true })
    const suggestions = form.getByRole('listbox', { name: 'Gespeicherte Zieladressen' }).getByRole('option')

    // Both are to be seen, also where the field is at the lower edge of the form.
    await field.click()
    await expect(suggestions).toHaveText([`Bahnhof${station}`])
    await expect(suggestions).toBeInViewport({ ratio: 0.99 })
    await expect(field).toBeInViewport({ ratio: 0.99 })
    await suggestions.click()
    await expect(field).toHaveValue(station)
    await field.fill('Weihnachtsmarkt Oberdorf')
    await expect(suggestions).toHaveCount(0)
    await expect(field).toHaveValue('Weihnachtsmarkt Oberdorf')
  })

  test('Tab goes on to the next field, however many there are', { tag: '@F03' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    api.targetAddresses = ['Ärztehaus', 'Bahnhof', 'Klinik', 'Rathaus', 'Schwimmbad', 'Zahnarzt'].map((name, index) => targetAddress(index + 1, name))
    const form = await openNewRide(page)
    const field = form.getByPlaceholder('Zieladresse', { exact: true })
    const list = form.getByRole('listbox', { name: 'Gespeicherte Zieladressen' })

    await field.click()
    // A browser stops at an area that scrolls, unless it is told not to.
    expect(await list.evaluate(element => element.scrollHeight > element.clientHeight)).toBe(true)
    await page.keyboard.press('Tab')
    await expect(form.getByPlaceholder('Hinweise')).toBeFocused()
    await page.keyboard.type('Klingel defekt')
    await expect(form.getByPlaceholder('Hinweise')).toHaveValue('Klingel defekt')
    await page.keyboard.press('Shift+Tab')
    await expect(field).toBeFocused()
    await expect(list).toBeVisible()
    await page.keyboard.press('Shift+Tab')
    await expect(form.getByPlaceholder('Abholadresse')).toBeFocused()
  })

  test('a double click into the field does not choose anything', { tag: '@F03' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    api.targetAddresses = ['Ärztehaus', 'Bahnhof', 'Klinik', 'Rathaus', 'Schwimmbad', 'Zahnarzt'].map((name, index) => targetAddress(index + 1, name))
    const form = await openNewRide(page)
    await form.getByRole('button', { name: 'Themenfahrt' }).click()
    const field = form.getByLabel('Zieladresse', { exact: true })
    const list = form.getByRole('listbox', { name: 'Gespeicherte Zieladressen' })
    // At the lower edge of the form, so that it has to scroll for the suggestions.
    await field.evaluate(element => element.scrollIntoView({ block: 'end' }))

    const { x, y, width, height } = (await field.boundingBox())!
    await page.mouse.dblclick(x + width / 2, y + height / 2, { delay: 40 })
    await expect(list).toBeInViewport({ ratio: 0.5 })
    await expect(field).toBeInViewport({ ratio: 0.99 })
    await expect(field).toHaveValue('')
  })

  test('without the target addresses every address can still be typed', { tag: '@F03' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.route(url => url.pathname === '/api/v1/target-addresses', route => route.fulfill({ status: 500, json: {} }))
    const form = await openNewRide(page)
    const field = form.getByPlaceholder('Zieladresse', { exact: true })
    await field.fill(station)
    await expect(field).toHaveValue(station)
    await expect(form.getByRole('alert')).toHaveCount(0)
  })
})

test.describe('F03 no addresses or persons from the device', () => {
  // Every field about a person or an address with its autocomplete value, plus the id or name a browser would remember it by.
  const deviceFields = (container: Page | Locator) => container.locator('input:enabled').evaluateAll(inputs => inputs.flatMap(element => {
    const input = element as HTMLInputElement
    const before = input.previousElementSibling
    const label = (input.labels?.[0]?.firstChild?.textContent || input.placeholder || (before instanceof HTMLLabelElement ? before.textContent : '') || '').replace(/[\s*]+$/, '')
    if (!/^(name|vorname|nachname|fahrer |verantwortliche|e-mail|adresse|abhol(adresse|ort)|ziel|telefon|festnetz|handy|straße|postleitzahl|ort$)/i.test(label)) return []
    return [[label, input.getAttribute('autocomplete'), input.id || input.name].filter(Boolean).join(' | ')]
  }))
  const protectedFields = (...labels: string[]) => labels.map(label => `${label} | none`)
  const phones = ['Telefonnummer', 'Festnetznummer', 'Handynummer']
  const PASSENGER = 'Name des Fahrgasts (Vor- und Nachname)'

  test('neither in a ride nor for a passenger or a target address', { tag: '@F03' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/dashboard')
    await (await openToday(page)).getByRole('button', { name: 'Neue Fahrt erstellen' }).click()
    const ride = page.getByRole('dialog', { name: 'Neue Fahrt erstellen' })
    await ride.getByRole('checkbox', { name: 'Rückfahrt in dieser Fahrt' }).check()
    expect(await deviceFields(ride)).toEqual(protectedFields('Fahrer (max. 1)', PASSENGER, ...phones, 'Abholadresse', 'Zieladresse', 'Abholort Rückfahrt', 'Ziel Rückfahrt'))
    await ride.getByRole('button', { name: 'Themenfahrt' }).click()
    await expect(ride.getByLabel('Zieladresse', { exact: true })).toBeVisible()
    expect((await deviceFields(ride)).slice(0, 7)).toEqual(protectedFields('Zieladresse', 'Fahrer (max. 1)', PASSENGER, ...phones, 'Abholadresse'))
    await ride.getByRole('button', { name: 'Vermietung' }).click()
    expect(await deviceFields(ride)).toEqual(protectedFields('Name'))

    await page.goto('/fahrgastinfos')
    await page.getByRole('button', { name: 'Fahrgast hinzufügen' }).click()
    expect(await deviceFields(page.getByRole('dialog'))).toEqual(protectedFields('Vorname', 'Nachname', 'Adresse', 'E-Mail', ...phones))

    await page.goto('/zieladressen')
    await page.getByRole('button', { name: 'Zieladresse hinzufügen' }).click()
    expect(await deviceFields(page.getByRole('dialog'))).toEqual(protectedFields('Adresse'))
  })

  const profileFields = protectedFields('Vorname', 'Nachname', 'Telefonnummer', 'Straße', 'Postleitzahl', 'Ort')

  test('nor in the own profile', { tag: '@F03' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    await page.goto('/profil')
    await expect(page.getByLabel('Straße')).toBeVisible()
    expect(await deviceFields(page)).toEqual(profileFields)
  })

  test('nor in a rental request', { tag: '@F03' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'gast' })
    await page.goto('/mietanfragen')
    await page.getByRole('button', { name: 'Mietanfrage stellen' }).click()
    expect(await deviceFields(page.getByRole('dialog'))).toEqual(protectedFields('Name oder Verein', 'Verantwortliche Person', 'Telefon für Rückfragen'))
  })

  test('nor for the place of a maintenance', { tag: '@F03' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.route(url => /^\/api\/v1\/vehicles\/1\/(maintenance|damages)$/.test(url.pathname), route => route.fulfill({ json: [] }))
    await page.route(url => url.pathname === '/api/v1/initiatives/options', route => route.fulfill({ json: [{ id: 1, name: 'Testinitiative' }] }))
    await page.goto('/fahrzeuginfos')
    await page.getByRole('checkbox').or(page.getByRole('button', { name: 'Details' })).filter({ visible: true }).first().click()
    await page.getByRole('button', { name: /bearbeiten/i }).filter({ visible: true }).first().click()
    const dialog = page.getByRole('dialog', { name: 'Fahrzeugdaten bearbeiten' })
    await dialog.getByRole('button', { name: 'Wartungen' }).click()
    await expect(dialog.getByRole('button', { name: 'Wartung anlegen' })).toBeVisible()
    expect(await deviceFields(dialog)).toEqual(protectedFields('Ort'))
  })

  test('nor in the profile of somebody else', { tag: '@F03' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'admin' })
    await page.route(url => url.pathname === '/api/v1/users/8', route => route.fulfill({ json: { ...driver, id: 8 } }))
    await page.goto('/users/8/profile')
    await page.getByRole('button', { name: 'Profil bearbeiten' }).click()
    expect(await deviceFields(page)).toEqual(profileFields)
  })

  test('nor for a driver whose data the disposition changes', { tag: ['@F03', '@F04'] }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await page.goto('/fahrerinfos')
    await page.getByRole('checkbox', { name: 'Erika Beispiel auswählen' }).check()
    await page.getByRole('button', { name: 'Bearbeiten', exact: true }).click()
    const dialog = page.getByRole('dialog', { name: 'Profil von Erika Beispiel bearbeiten' })
    await expect(dialog.getByLabel('Straße und Hausnummer')).toBeVisible()
    expect(await deviceFields(dialog)).toEqual(protectedFields('Telefonnummer', 'Straße und Hausnummer', 'Postleitzahl', 'Ort'))
  })

  test('nor for a new user', { tag: '@F03' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'admin' })
    const lists: Record<string, unknown> = {
      '/api/v1/users': { items: [], page: 1, pageSize: 25, totalItems: 0, totalPages: 0 }, '/api/v1/roles': [], '/api/v1/initiatives/options': [],
    }
    await page.route(url => url.pathname in lists, route => route.fulfill({ json: lists[new URL(route.request().url()).pathname] }))
    await page.goto('/rollenverteilung')
    await page.getByRole('button', { name: 'Benutzer anlegen' }).click()
    expect(await deviceFields(page.getByRole('dialog', { name: 'Benutzer anlegen' }))).toEqual(protectedFields('Name', 'E-Mail'))
  })
})
