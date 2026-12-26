import { expect, test, type Page, type Route } from '@playwright/test'

import { mockApi, type MockApi } from './mockApi'

// F20: every page has files of its own. After an update the old ones are gone, and without a connection none arrive.

let api: MockApi

test.afterEach(() => {
  expect(api.unhandled, 'every request of the page is answered by the mock').toEqual([])
})

const isFile = (name: string) => (url: URL) => url.pathname.endsWith(`/${name}.tsx`)
const heading = (page: Page, name: string) => page.getByRole('heading', { name, exact: true })
const missing = (page: Page) => page.getByRole('alert').filter({ hasText: 'Die Seite konnte nicht geladen werden' })

// How often the page itself was loaded.
function countPages(page: Page) {
  const count = { pages: 0 }
  page.on('request', request => { if (request.isNavigationRequest()) count.pages += 1 })
  return count
}

async function openCalendar(page: Page) {
  api = await mockApi(page, { signedIn: true, role: 'disponent' })
  await page.goto('/dashboard')
  await expect(page.getByRole('button', { name: 'Tag', exact: true })).toBeVisible()
}

async function choose(page: Page, name: string) {
  await page.getByRole('button', { name: 'Navigation öffnen' }).click()
  await page.getByRole('dialog', { name: 'Navigation' }).getByRole('button', { name }).click()
}

test('a page whose file is missing appears after the page has loaded itself again', { tag: '@F20' }, async ({ page }) => {
  const count = countPages(page)
  await page.route(isFile('FahrgastinfosPage'), route => count.pages < 2 ? route.abort() : route.fallback())
  await openCalendar(page)
  await choose(page, 'Fahrgastinfos')

  await expect(heading(page, 'Fahrgastinfos')).toBeVisible()
  await expect(page).toHaveURL(/\/fahrgastinfos$/)
  expect(count.pages).toBe(2)
})

test('the login appears although its file is missing', { tag: '@F20' }, async ({ page }) => {
  const count = countPages(page)
  await page.route(isFile('LoginPage'), route => count.pages < 2 ? route.abort() : route.fallback())
  await openCalendar(page)
  await choose(page, 'Abmelden')

  await expect(heading(page, 'Login')).toBeVisible()
  expect(count.pages).toBe(2)
})

test('a page that never loads says so and leaves the way to the others open', { tag: '@F20' }, async ({ page }) => {
  const count = countPages(page)
  let isBack = false
  await page.route(isFile('FahrgastinfosPage'), route => isBack ? route.fallback() : route.abort())
  await openCalendar(page)
  await choose(page, 'Fahrgastinfos')

  await expect(missing(page)).toBeVisible()
  expect(count.pages).toBe(2)

  await choose(page, 'Zieladressen')
  await expect(heading(page, 'Zieladressen')).toBeVisible()
  await expect(missing(page)).toHaveCount(0)

  // Another page that loads does not allow this one to reload itself again.
  await choose(page, 'Fahrgastinfos')
  await expect(missing(page)).toBeVisible()
  const reload = missing(page).getByRole('button', { name: 'Neu laden' })
  await Promise.all([page.waitForEvent('requestfailed', request => isFile('FahrgastinfosPage')(new URL(request.url()))), reload.click()])
  await expect(missing(page)).toBeVisible()
  expect(count.pages).toBe(3)

  isBack = true
  await reload.click()
  await expect(heading(page, 'Fahrgastinfos')).toBeVisible()
  expect(count.pages).toBe(4)
})

test('without a login the message has no menu', { tag: '@F20' }, async ({ page }) => {
  api = await mockApi(page)
  await page.route(isFile('ForgotPasswordPage'), route => route.abort())
  await page.goto('/passwort-vergessen')

  await expect(missing(page).getByRole('button', { name: 'Neu laden' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Navigation öffnen' })).toHaveCount(0)
})

// While the server is being updated, or without a connection, the page itself would not arrive either.
for (const [state, answer] of [
  ['no connection', route => route.abort()],
  ['a server that is being updated', route => route.fulfill({ status: 502, body: '' })],
] satisfies [string, (route: Route) => Promise<void>][]) {
  test(`with ${state} the page stays and says what is missing`, { tag: '@F20' }, async ({ page }) => {
    const count = countPages(page)
    await openCalendar(page)
    let isGone = true
    await page.route(url => !url.pathname.startsWith('/api/'), route => isGone ? answer(route) : route.fallback())
    await choose(page, 'Fahrgastinfos')

    await expect(missing(page)).toBeVisible()
    await expect(page.getByRole('button', { name: 'Navigation öffnen' })).toBeVisible()
    expect(count.pages).toBe(1)

    isGone = false
    await missing(page).getByRole('button', { name: 'Neu laden' }).click()
    await expect(heading(page, 'Fahrgastinfos')).toBeVisible()
  })
}

test('a login that ends while the message stands leads to the login', { tag: '@F20' }, async ({ page }) => {
  await page.route(isFile('FahrgastinfosPage'), route => route.abort())
  await openCalendar(page)
  await choose(page, 'Fahrgastinfos')
  await expect(missing(page)).toBeVisible()

  // The way another tab tells that somebody has logged out there.
  await page.evaluate(() => window.dispatchEvent(new StorageEvent('storage', { key: 'bb:logout-pending', newValue: 'true' })))
  await expect(heading(page, 'Login')).toBeVisible()
  await expect(page.getByText('Die Anmeldung wurde in einem anderen Tab beendet.')).toBeVisible()
})

// Whoever has gone on to another page may be typing there.
test('a page that fails too late does not take away what was entered elsewhere', { tag: '@F20' }, async ({ page }) => {
  const count = countPages(page)
  let giveUp = () => {}
  const givenUp = new Promise<void>(resolve => { giveUp = resolve })
  await page.route(isFile('FahrgastinfosPage'), async route => { await givenUp; await route.abort() })
  await openCalendar(page)
  const asked = page.waitForRequest(request => isFile('FahrgastinfosPage')(new URL(request.url())))
  await choose(page, 'Fahrgastinfos')
  await asked
  await choose(page, 'Zieladressen')
  await expect(heading(page, 'Zieladressen')).toBeVisible()
  const search = page.getByLabel('Zieladressen suchen')
  await search.fill('Markt')

  const failed = page.waitForEvent('requestfailed', request => isFile('FahrgastinfosPage')(new URL(request.url())))
  giveUp()
  await failed
  await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))))
  await expect(search).toHaveValue('Markt')
  expect(count.pages).toBe(1)
})
