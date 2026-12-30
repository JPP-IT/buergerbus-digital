import { expect, test, type BrowserContext, type Page, type Route } from '@playwright/test'

import { expectMobileLayout } from './layout'
import { mockApi, type MockApi } from './mockApi'
import { expectReadable } from './readability'

// F14: "Impressum" and "Datenschutz" can be opened from everywhere, signed in and on the pages for an account.

let api: MockApi

test.afterEach(() => {
  expect(api.unhandled, 'every request of the page is answered by the mock').toEqual([])
})

const isFooter = (url: URL) => url.pathname === '/api/v1/public/footer'

// The text of the public pages. A tab that a link opens is not covered by the mock of the page.
async function servePages(target: Page | BrowserContext) {
  await target.route(url => url.pathname.startsWith('/api/v1/public/pages/'), route => {
    const slug = new URL(route.request().url()).pathname.split('/').at(-1)
    return slug === 'fehlt'
      ? route.fulfill({ status: 404 })
      : route.fulfill({ json: { slug, title: slug === 'impressum' ? 'Impressum' : 'Datenschutz', content: 'Testtext der Seite.' } })
  })
}

async function openMenu(page: Page) {
  await page.getByRole('button', { name: 'Navigation öffnen' }).click()
  return page.getByRole('dialog', { name: 'Navigation' })
}

const calendar = (page: Page) => page.getByRole('button', { name: 'Tag', exact: true })

// The shortest menu and the longest one.
for (const [role, start] of [['gast', '/dashboard'], ['admin', '/zieladressen']] as const) {
  test(`the menu leads to the page and back into the application: ${role}`, { tag: '@F14' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role })
    await servePages(page)
    await page.goto(start)

    const menu = await openMenu(page)
    await expect(menu.getByRole('link')).toHaveText(['Impressum', 'Datenschutz'])
    for (const link of await menu.getByRole('link').all()) await expect(link).toBeInViewport({ ratio: 1 })
    await expectMobileLayout(page)

    await menu.getByRole('button', { name: 'Abmelden' }).focus()
    await page.keyboard.press('Tab')
    await page.keyboard.press('Tab')
    await expect(menu.getByRole('link', { name: 'Datenschutz' })).toBeFocused()
    await page.keyboard.press('Enter')

    await expect(page).toHaveURL(/\/pages\/datenschutz$/)
    await expect(page.getByRole('heading', { name: 'Datenschutz' })).toBeVisible()
    await expectMobileLayout(page)
    await page.getByRole('link', { name: 'Zurück zur Anwendung' }).click()
    await expect(page).toHaveURL(/\/dashboard$/)
    await expect(calendar(page)).toBeVisible()
  })
}

test('opening the menu again does not ask for the links again', { tag: '@F14' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true })
  let asked = 0
  page.on('request', request => { if (isFooter(new URL(request.url()))) asked += 1 })
  await page.goto('/dashboard')
  let menu = await openMenu(page)
  await expect(menu.getByRole('link', { name: 'Impressum' })).toBeVisible()
  const first = asked

  await menu.getByRole('button', { name: 'Navigation schließen' }).click()
  menu = await openMenu(page)
  await expect(menu.getByRole('link', { name: 'Impressum' })).toBeVisible()
  await menu.getByRole('button', { name: 'Fahrzeuginfos' }).click()
  await expect(page.getByRole('heading', { name: 'Fahrzeugverwaltung' })).toBeVisible()
  menu = await openMenu(page)
  await expect(menu.getByRole('link', { name: 'Impressum' })).toBeVisible()

  expect(asked).toBe(first)
})

// A phone held sideways: the whole menu scrolls instead of squeezing the list between its head and the links.
test('every entry and every link can be reached on a low screen', { tag: ['@F14', '@F15'] }, async ({ page }) => {
  await page.setViewportSize({ width: 640, height: 280 })
  api = await mockApi(page, { signedIn: true, role: 'admin' })
  const labels = ['Impressum', 'Datenschutz', 'Barrierefreiheit', 'Nutzungsbedingungen', 'Kontakt']
  await page.route(isFooter, route => route.fulfill({
    json: { links: labels.map((label, sortOrder) => ({ label, url: `/pages/${label.toLowerCase()}`, isExternal: false, openInNewTab: false, sortOrder })) },
  }))
  await page.goto('/zieladressen')
  const menu = await openMenu(page)
  await expect(menu.getByRole('link')).toHaveText(labels)

  for (const entry of [menu.getByRole('link', { name: 'Kontakt' }), menu.getByRole('button', { name: 'Einstellungen' }), menu.getByRole('button', { name: 'Zieladressen' })]) {
    await entry.scrollIntoViewIfNeeded()
    await expect(entry).toBeInViewport({ ratio: 1 })
  }
})

test('a menu opened before the links are there waits for the answer it already asked for', { tag: '@F14' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true })
  let asked = 0
  let goOn = () => {}
  const allowed = new Promise<void>(resolve => { goOn = resolve })
  await page.route(isFooter, async route => {
    asked += 1
    await allowed
    return route.fallback()
  })
  await page.goto('/dashboard')
  const menu = await openMenu(page)
  await expect(menu.getByRole('button', { name: 'Abmelden' })).toBeVisible()
  goOn()

  await expect(menu.getByRole('link', { name: 'Impressum' })).toBeVisible()
  expect(asked).toBe(1)
})

test('the menu works without the links and shows them once they can be loaded', { tag: '@F14' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true })
  let isDown = true
  await page.route(isFooter, route => isDown ? route.fulfill({ status: 500, json: 'Interner Fehler' }) : route.fallback())
  const failed = page.waitForResponse(response => isFooter(new URL(response.url())))
  await page.goto('/dashboard')
  await failed

  let menu = await openMenu(page)
  await expect(menu.getByRole('button', { name: 'Abmelden' })).toBeVisible()
  await expect(menu.getByRole('link')).toHaveCount(0)
  await expect(page.getByText(/Interner Fehler|Footer/)).toHaveCount(0)
  await expectMobileLayout(page)

  isDown = false
  await menu.getByRole('button', { name: 'Fahrzeuginfos' }).click()
  await expect(page.getByRole('heading', { name: 'Fahrzeugverwaltung' })).toBeVisible()
  menu = await openMenu(page)
  await expect(menu.getByRole('link', { name: 'Impressum' })).toBeVisible()
})

// What an admin has just changed is in the menu at once. A page that belongs in the footer needs no link of its own.
test('changed links and pages are in the menu without loading the application again', { tag: '@F14' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true, role: 'admin' })
  const link = {
    id: 'a1', label: 'Impressum', linkType: 'InternalPage', sitePageId: 'p1', sitePageSlug: 'impressum', externalUrl: null,
    sortOrder: 1, isActive: true, openInNewTab: false, createdAt: '2026-11-05T00:00:00', updatedAt: '2026-11-05T00:00:00', updatedByUserId: null,
  }
  const pages = [{ id: 'p1', slug: 'impressum', title: 'Impressum', content: 'Test', isPublished: true, showInFooter: true, footerSortOrder: 1 }]
  await page.route(isFooter, route => route.fulfill({ json: { links: pages.map(({ slug, title }, index) =>
    ({ label: index === 0 ? link.label : title, url: `/pages/${slug}`, isExternal: false, openInNewTab: false, sortOrder: index })) } }))
  await page.route(url => url.pathname === '/api/v1/admin/pages', route => {
    if (route.request().method() === 'GET') return route.fulfill({ json: { pages } })
    pages.push({ ...route.request().postDataJSON(), id: 'p2' })
    return route.fulfill({ status: 201, json: pages[1] })
  })
  await page.route(url => url.pathname === '/api/v1/admin/pages/p1', route => route.fulfill({ json: Object.assign(pages[0], route.request().postDataJSON()) }))
  await page.route(url => url.pathname === '/api/v1/admin/footer-links', route => route.fulfill({ json: { links: [link] } }))
  await page.route(url => url.pathname === '/api/v1/admin/footer-links/a1', route => route.fulfill({ json: Object.assign(link, route.request().postDataJSON()) }))
  const linksInMenu = async (expected: string[]) => {
    const menu = await openMenu(page)
    await expect.poll(() => menu.getByRole('link').evaluateAll(links => links.map(entry => `${entry.textContent} ${entry.getAttribute('href')}`))).toEqual(expected)
    await menu.getByRole('button', { name: 'Navigation schließen' }).click()
  }

  await page.goto('/admin/footer-links')
  await linksInMenu(['Impressum /pages/impressum'])
  await page.getByRole('button', { name: 'Bearbeiten' }).click()
  await page.getByRole('textbox', { name: 'Label' }).fill('Impressum und Kontakt')
  await page.getByRole('button', { name: /speichern/i }).click()
  await expect(page.getByText('Footer-Link wurde aktualisiert.')).toBeVisible()
  await linksInMenu(['Impressum und Kontakt /pages/impressum'])

  await page.evaluate(() => {
    history.pushState({}, '', '/admin/seiten')
    dispatchEvent(new PopStateEvent('popstate'))
  })
  // Until the page has loaded, the one before stays, which has a button "Bearbeiten" too.
  await expect(page.getByRole('heading', { name: 'Seiten', exact: true })).toBeVisible()
  await page.getByRole('button', { name: 'Bearbeiten' }).click()
  await page.getByRole('textbox', { name: 'Slug' }).fill('anbieter')
  await page.getByRole('button', { name: /speichern/i }).click()
  await expect(page.getByText('Seite wurde aktualisiert.')).toBeVisible()
  await linksInMenu(['Impressum und Kontakt /pages/anbieter'])

  await page.getByRole('button', { name: 'Formular leeren' }).click()
  await page.getByRole('textbox', { name: 'Titel' }).fill('Datenschutz')
  await page.getByRole('textbox', { name: 'Slug' }).fill('datenschutz')
  await page.getByRole('textbox', { name: 'Inhalt' }).fill('Test')
  await page.getByRole('button', { name: /speichern/i }).click()
  await expect(page.getByText('Seite wurde erstellt.')).toBeVisible()
  await linksInMenu(['Impressum und Kontakt /pages/anbieter', 'Datenschutz /pages/datenschutz'])
})

// Otherwise the next click saves the same once more.
for (const { what, path, start, stored, fill, answer, empty } of [
  {
    what: 'link', start: 'Neuer Link', stored: { links: [{ id: 'alt', label: 'Vorhanden', linkType: 'ExternalUrl', url: 'https://alt.example.test/', openInNewTab: false, sortOrder: 1, isActive: true }] }, path: '/admin/footer-links', answer: 'Footer-Link wurde erstellt.',
    fill: async (page: Page) => {
      await page.getByLabel('Label').fill('Kontakt')
      await page.getByLabel('Link-Typ').selectOption('ExternalUrl')
      await page.getByLabel('Externe URL').fill('https://verein.example.test/')
      await page.getByRole('checkbox', { name: 'Im neuen Tab öffnen' }).check()
    },
    empty: async (page: Page) => {
      await expect(page.getByLabel('Label')).toHaveValue('')
      await expect(page.getByLabel('Link-Typ')).toHaveValue('InternalPage')
      await expect(page.getByRole('checkbox', { name: 'Im neuen Tab öffnen' })).not.toBeChecked()
    },
  },
  {
    what: 'page', start: 'Neue Seite', stored: { pages: [{ id: 'alt', title: 'Vorhanden', slug: 'vorhanden', content: 'Alt', isPublished: false }] }, path: '/admin/seiten', answer: 'Seite wurde erstellt.',
    fill: async (page: Page) => {
      await page.getByLabel('Titel').fill('Kontakt')
      await page.getByLabel('Slug').fill('kontakt')
      await page.getByLabel('Inhalt').fill('Testtext')
      await page.getByRole('checkbox', { name: 'Veröffentlicht' }).check()
    },
    empty: async (page: Page) => {
      for (const label of ['Titel', 'Slug', 'Inhalt']) await expect(page.getByLabel(label)).toHaveValue('')
      await expect(page.getByRole('checkbox', { name: 'Veröffentlicht' })).not.toBeChecked()
    },
  },
]) {
  test(`the form for a new ${what} is empty again after it was saved, and not after it was refused`, { tag: '@F14' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'admin' })
    let isRefused = true
    await page.route(url => /^\/api\/v1\/admin\/(pages|footer-links)$/.test(url.pathname), route => {
      if (route.request().method() === 'GET') return route.fulfill({ json: { pages: [], links: [] } })
      return isRefused ? route.fulfill({ status: 400, json: 'Das geht so nicht.' }) : route.fulfill({ status: 201, json: { ...route.request().postDataJSON() as object, id: 'neu' } })
    })
    await page.goto(path)
    await fill(page)
    await page.getByRole('button', { name: 'Speichern', exact: true }).click()
    await expect(page.getByRole('alert')).toHaveText('Das geht so nicht.')
    await expect(page.getByRole('textbox').first()).toHaveValue('Kontakt')

    isRefused = false
    await page.getByRole('button', { name: 'Speichern', exact: true }).click()
    await expect(page.getByText(answer)).toBeVisible()
    await empty(page)
  })

  // What is typed until then would be gone with the answer.
  test(`the form for a new ${what} waits for the answer`, { tag: '@F14' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'admin' })
    let answerNow = () => {}
    await page.route(url => /^\/api\/v1\/admin\/(pages|footer-links)$/.test(url.pathname), async route => {
      if (route.request().method() === 'GET') return route.fulfill({ json: { pages: [], links: [], ...stored } })
      await new Promise<void>(resolve => { answerNow = resolve })
      return route.fulfill({ status: 201, json: { ...route.request().postDataJSON() as object, id: 'neu' } })
    })
    await page.goto(path)
    await fill(page)
    const sent = page.waitForRequest(request => request.method() === 'POST')
    await page.getByRole('button', { name: 'Speichern', exact: true }).click()
    await sent
    for (const field of await page.getByRole('textbox').all()) await expect(field).toBeDisabled()
    await expect(page.getByRole('checkbox').first()).toBeDisabled()
    // These put something else into the form.
    for (const name of ['Formular leeren', start, 'Bearbeiten']) await expect(page.getByRole('button', { name, exact: true })).toBeDisabled()

    answerNow()
    await expect(page.getByText(answer)).toBeVisible()
    await empty(page)
    await expect(page.getByRole('textbox').first()).toBeEnabled()
  })
}

// As PublicPage shows it.
test('the form of a page says how its text is shown', { tag: '@F14' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true, role: 'admin' })
  await page.route(url => url.pathname === '/api/v1/admin/pages', route => route.fulfill({ json: { pages: [] } }))
  await page.goto('/admin/seiten')

  await expect(page.getByText('Reiner Text, Zeilenumbrüche bleiben erhalten.')).toBeVisible()
  await expect(page.getByText(/Markdown/)).toHaveCount(0)
})

const external = [
  { label: 'Trägerverein', url: 'https://verein.example.invalid/', isExternal: true, openInNewTab: false, sortOrder: 2 },
  { label: 'Hilfe', url: 'https://hilfe.example.invalid/', isExternal: true, openInNewTab: true, sortOrder: 1 },
]
const serveExternal = (route: Route) => route.fulfill({ json: { links: external } })

test('links to other websites open in the menu as they were set up', { tag: '@F14' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true })
  await page.route(isFooter, serveExternal)
  await page.goto('/dashboard')

  const menu = await openMenu(page)
  await expect(menu.getByRole('link')).toHaveText(['Hilfe', 'Trägerverein'])
  await expect(menu.getByRole('link', { name: 'Hilfe' })).toHaveAttribute('target', '_blank')
  await expect(menu.getByRole('link', { name: 'Hilfe' })).toHaveAttribute('rel', 'noopener noreferrer')
  await expect(menu.getByRole('link', { name: 'Trägerverein' })).not.toHaveAttribute('target')
})

test('the page for a forgotten password has the links as well', { tag: '@F14' }, async ({ page }) => {
  api = await mockApi(page)
  await servePages(page)
  await page.goto('/passwort-vergessen')
  await expect(page.getByRole('link', { name: 'Impressum' })).toBeVisible()
  await expectMobileLayout(page)

  await page.getByRole('link', { name: 'Impressum' }).click()
  await expect(page.getByRole('heading', { name: 'Impressum' })).toBeVisible()
  await page.getByRole('link', { name: 'Zurück zum Login' }).click()
  await expect(page.getByRole('heading', { name: 'Login' })).toBeVisible()
})

// The address holds a link that works only once, so it must neither get lost nor reach anybody.
for (const path of ['/reset-password#token=a_b-c', '/konto-aktivieren#token=a_b-c', '/konto-aktivieren?token=a_b-c']) {
  test(`${path} stays open and is not passed on`, { tag: '@F14' }, async ({ page, context }) => {
    api = await mockApi(page)
    await servePages(context)
    await context.route(url => url.pathname === '/api/v1/auth/refresh', route => route.fulfill({ status: 401 }))
    await page.goto(path)
    const field = page.getByLabel('Neues Passwort', { exact: true })
    await field.fill('lila Kaktus Dachboden')
    await expect(page.getByRole('link', { name: 'Datenschutz' })).toBeVisible()
    await expectMobileLayout(page)

    const opened = context.waitForEvent('page')
    const asked = context.waitForEvent('request', request => new URL(request.url()).pathname === '/pages/datenschutz')
    await page.getByRole('link', { name: 'Datenschutz' }).click()
    const tab = await opened

    await expect(tab.getByRole('heading', { name: 'Datenschutz' })).toBeVisible()
    expect((await (await asked).allHeaders()).referer).toBeUndefined()
    expect(await tab.evaluate(() => [document.referrer, window.opener])).toEqual(['', null])
    await tab.close()
    expect(page.url().endsWith(path)).toBe(true)
    await expect(field).toHaveValue('lila Kaktus Dachboden')
  })
}

test('links to other websites also leave a page with a one-time link open', { tag: '@F14' }, async ({ page }) => {
  api = await mockApi(page)
  await page.route(isFooter, serveExternal)
  await page.goto('/reset-password#token=a_b-c')

  for (const name of ['Hilfe', 'Trägerverein']) {
    await expect(page.getByRole('link', { name })).toHaveAttribute('target', '_blank')
    await expect(page.getByRole('link', { name })).toHaveAttribute('rel', 'noopener noreferrer')
  }
})

for (const path of ['/passwort-vergessen', '/reset-password#token=a_b-c', '/konto-aktivieren#token=a_b-c']) {
  test(`${path} works without the links`, { tag: '@F14' }, async ({ page }) => {
    api = await mockApi(page)
    await page.route(isFooter, route => route.fulfill({ status: 500, json: 'Interner Fehler' }))
    const failed = page.waitForResponse(response => isFooter(new URL(response.url())))
    await page.goto(path)
    await failed

    await expect(page.getByRole('link')).toHaveText(['Zurück zum Login'])
    await expect(page.getByText(/Interner Fehler|Footer/)).toHaveCount(0)
    await expect(page.getByRole('button', { name: /^(Link anfordern|Passwort speichern|Konto aktivieren)$/ })).toBeEnabled()
  })
}

test('a page that does not exist also leads back into the application', { tag: '@F14' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true })
  await servePages(page)
  await page.goto('/pages/fehlt')

  await page.getByRole('link', { name: 'Zurück zur Anwendung' }).click()
  await expect(calendar(page)).toBeVisible()
})

for (const theme of ['light', 'dark']) {
  test(`the links are readable: ${theme}`, { tag: ['@F14', '@F20'] }, async ({ page }) => {
    await page.addInitScript(value => localStorage.setItem('buergerbus-theme-preference', value), theme)
    api = await mockApi(page, { signedIn: true })
    await page.goto('/dashboard')
    const menu = await openMenu(page)
    await expect(menu.getByRole('link', { name: 'Impressum' })).toBeVisible()
    await expectReadable(page)

    await page.goto('/reset-password#token=a_b-c')
    await expect(page.getByRole('link', { name: 'Impressum' })).toBeVisible()
    await expectReadable(page)
  })
}
