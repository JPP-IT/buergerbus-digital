import { expect, test, type Locator, type Page, type Route } from '@playwright/test'

import { dayFromToday, driver, initiatives, mockApi, rentalRequest, targetAddress, type MockApi } from './mockApi'

// F20: the windows of the administration are dialogs for the keyboard and for a screen reader as well. F13: what they
// send goes out once, and a refusal is told where it is read.

let api: MockApi

test.afterEach(() => {
  expect(api.unhandled, 'every request of the page is answered by the mock').toEqual([])
})

const notice = {
  id: 'n1', title: 'Neue Haltestelle', message: 'Ab Montag am Marktplatz.', audience: 'All', initiativeId: null, initiativeName: null, priority: 'Info',
  validFromUtc: '2026-12-01T00:00:00Z', validUntilUtc: null, isActive: true, createdAtUtc: '2026-12-01T00:00:00Z', updatedAtUtc: null,
}
const template = {
  id: 1, templateType: 'UserCreated', displayName: 'Einladung', description: 'Geht an neue Konten.', allowedPlaceholders: ['Name', 'Link'], requiredPlaceholders: ['Link'],
  subject: 'Einladung', heading: 'Willkommen', intro: 'Hallo', body: 'Bitte öffne den Link.', closing: 'Viele Grüße', signature: 'Testinitiative', footer: '', updatedAtUtc: '2026-12-01T00:00:00Z',
}
const mail = {
  id: 'm1', emailType: 'UserCreated', recipient: 'eingeladen@example.invalid', subject: 'Einladung', status: 'Sent', attempts: 1,
  createdAtUtc: '2026-12-01T00:00:00Z', sentAtUtc: '2026-12-01T00:01:00Z', nextAttemptUtc: null, lastError: null,
}
const settings = {
  temporaryParticipantRetentionDays: 30, inactivePassengerRetentionDays: 365, enableDriverAssignmentEmails: true, enableSelfRegistrationEmails: true,
  defaultRideDurationMinutes: 60, showDashboardNotifications: true, maxEmailAttempts: 5, emailHistoryRetentionDays: 90, maxEmailsPerMinute: 30,
  enableEmailHistoryCleanup: true, auditLogRetentionDays: 365, notificationRetentionDays: 90, updatedAtUtc: '2026-12-01T00:00:00Z',
}
const answers: Record<string, unknown> = {
  '/api/v1/admin/notifications': [notice],
  '/api/v1/admin/settings': settings,
  '/api/v1/admin/email/templates': [template],
  '/api/v1/admin/email/dashboard': { pending: 0, processing: 0, sentToday: 1, failed: 0, activeAutomaticEmails: 2 },
  '/api/v1/admin/email/outbox': { items: [mail], page: 1, pageSize: 25, totalCount: 1 },
  '/api/v1/initiatives/options': initiatives,
  '/api/v1/admin/initiatives/1/delete-preview': {
    initiativeId: 1, initiativeName: 'Testinitiative', canDelete: true, isDefault: false, reason: null,
    affected: { users: 0, vehicles: 1, maintenanceRecords: 0, damageReports: 0, rides: 0, passengers: 0, rideSegments: 0, notices: 0, rentalRequests: 0, blockedPeriods: 0 },
  },
  '/api/v1/roles': ['Admin', 'Disponent', 'Fahrer', 'Gast'].map((name, index) => ({ id: index + 1, name })),
  '/api/v1/users': { items: [{ ...driver, id: 9, accountStatus: 'active' }], page: 1, pageSize: 25, totalItems: 1, totalPages: 1 },
}

// What is changed or sent, with an answer of its own; without one it is accepted.
async function open(page: Page, path: string, answer: (route: Route, key: string) => Promise<unknown> | void = () => {}) {
  const sent: { key: string; body: Record<string, unknown> | null }[] = []
  api = await mockApi(page, { signedIn: true, role: 'admin' })
  await page.route(url => /^\/api\/v1\/(admin|roles|users(\/\d+\/roles)?$|initiatives\/options)/.test(url.pathname), async route => {
    const request = route.request()
    const { pathname } = new URL(request.url())
    if (request.method() === 'GET') return pathname in answers ? route.fulfill({ json: answers[pathname] }) : route.fallback()
    const key = `${request.method()} ${pathname.replace('/api/v1/', '')}`
    sent.push({ key, body: request.postDataJSON() as Record<string, unknown> | null })
    const own = answer(route, key)
    return own ?? route.fulfill({ json: {} })
  })
  await page.goto(path)
  return sent
}

function hold() {
  let goOn = () => {}
  const allowed = new Promise<void>(resolve => { goOn = resolve })
  return { goOn, allowed }
}

const button = (container: Page | Locator, name: string) => container.getByRole('button', { name, exact: true }).filter({ visible: true }).first()

async function fillMail(page: Page) {
  await page.getByRole('radio', { name: 'Alle aktiven Nutzer' }).check()
  await page.getByLabel('Betreff').fill('Winterfahrplan')
  await page.getByLabel('Nachricht').fill('Ab Januar gelten neue Zeiten.')
}

async function fillUser(page: Page, role: string) {
  const dialog = page.getByRole('dialog', { name: 'Benutzer anlegen' })
  await dialog.getByLabel('Rolle').selectOption({ label: role })
  await dialog.getByLabel('Initiative').selectOption({ label: 'Testinitiative' })
  await dialog.getByLabel('Name').fill('Neue Testperson')
  await dialog.getByLabel('E-Mail').fill('neu@example.invalid')
  return dialog
}

async function chooseAddress(page: Page) {
  api.targetAddresses = [targetAddress(1, 'Gemeinschaftspraxis am Bahnhof')]
  await page.reload()
  await page.getByLabel('Gemeinschaftspraxis am Bahnhof auswählen').filter({ visible: true }).click()
}

// What opens each window, and before that what has to be there first; its last button, and how it is closed.
const windows: { title: string; path: string; opener: string; last: string; prepare?: (page: Page) => Promise<unknown>; closesOnEscape?: boolean }[] = [
  { title: 'Initiative hinzufügen', path: '/initiativen', opener: '+ Initiative hinzufügen', last: 'Speichern' },
  { title: 'Initiative bearbeiten', path: '/initiativen', opener: 'Bearbeiten', last: 'Speichern' },
  { title: 'Initiative löschen', path: '/initiativen', opener: 'Löschen', last: 'Löschen', closesOnEscape: true },
  { title: 'Benutzer anlegen', path: '/rollenverteilung', opener: '+ Benutzer anlegen', last: 'Benutzer anlegen' },
  { title: 'Admin-Rolle bestätigen', path: '/rollenverteilung', opener: 'Admin', last: 'Bestätigen', closesOnEscape: true },
  { title: 'Neue Mitteilung', path: '/admin/benachrichtigungen', opener: 'Neue Mitteilung', last: 'Mitteilung erstellen' },
  { title: 'Mitteilung bearbeiten', path: '/admin/benachrichtigungen', opener: 'Bearbeiten', last: 'Änderungen speichern' },
  { title: 'Zusammenfassung', path: '/rundmail', opener: 'Versand vorbereiten', last: 'Jetzt senden', prepare: fillMail },
  { title: 'Versandinformationen', path: '/admin/email', opener: 'Details öffnen', last: 'Schließen' },
  { title: 'Einladung bearbeiten', path: '/admin/email/templates', opener: 'Bearbeiten', last: 'Speichern' },
]

for (const { title, path, opener, prepare, closesOnEscape = false } of windows) {
  test(`"${title}" is a dialog and keeps the keyboard until it is closed`, { tag: '@F20' }, async ({ page }) => {
    await open(page, path)
    await expect(button(page, opener)).toBeVisible()
    await prepare?.(page)
    await button(page, opener).focus()
    await page.keyboard.press('Enter')

    const dialog = page.getByRole('dialog', { name: title, exact: true })
    await expect(dialog).toBeVisible()
    await expect(dialog).toHaveAttribute('aria-modal', 'true')
    const holdsFocus = () => dialog.evaluate(element => element.contains(document.activeElement))
    await expect.poll(holdsFocus).toBe(true)
    // Backwards over the first element and forwards over the last one.
    for (const key of ['Shift+Tab', 'Shift+Tab', 'Tab', 'Tab', 'Tab']) {
      await page.keyboard.press(key)
      expect(await holdsFocus(), `the focus is in the dialog after ${key}`).toBe(true)
    }

    // Escape would throw away what was entered.
    await page.keyboard.press('Escape')
    if (!closesOnEscape) {
      await expect(dialog).toBeVisible()
      await button(dialog, 'Dialog schließen').click()
    }
    await expect(dialog).toBeHidden()
    await expect(button(page, opener)).toBeFocused()
  })
}

// Safari passes over buttons with the Tab key, unless the settings of the Mac say otherwise. The key then leads to the
// bar of the browser and from there to the page, but not to what is behind the dialog.
test('the keyboard does not get behind a dialog where the Tab key passes over buttons', { tag: '@F20' }, async ({ page }) => {
  await open(page, '/initiativen')
  await button(page, 'Bearbeiten').click()
  const dialog = page.getByRole('dialog', { name: 'Initiative bearbeiten' })
  await expect(dialog).toBeVisible()
  await dialog.locator('button').evaluateAll(buttons => buttons.forEach(element => { (element as HTMLElement).tabIndex = -1 }))
  const fields = dialog.locator('input, select, textarea').filter({ visible: true })
  const isBehind = () => page.evaluate(() => document.activeElement !== document.body && !document.activeElement?.closest('[aria-modal="true"]'))
  for (const [field, key] of [[fields.last(), 'Tab'], [fields.first(), 'Shift+Tab']] as const) {
    await field.focus()
    for (let press = 0; press < 4; press++) {
      await page.keyboard.press(key)
      expect(await isBehind(), `the focus is behind the dialog after ${key}`).toBe(false)
    }
  }
})

test('the keyboard stays in a question that lies over a form', { tag: '@F20' }, async ({ page }) => {
  await open(page, '/rollenverteilung')
  await button(page, '+ Benutzer anlegen').click()
  const form = await fillUser(page, 'Admin')
  await button(form, 'Benutzer anlegen').click()
  const question = page.getByRole('dialog', { name: 'Admin-Rolle bestätigen' })
  await expect(question).toBeVisible()
  // As in Safari, see above.
  await page.getByRole('dialog').locator('button').evaluateAll(buttons => buttons.forEach(element => { (element as HTMLElement).tabIndex = -1 }))
  const isInForm = () => form.evaluate(element => element.contains(document.activeElement))
  for (const key of ['Tab', 'Tab', 'Shift+Tab', 'Shift+Tab', 'Shift+Tab']) {
    await page.keyboard.press(key)
    expect(await isInForm(), `the focus is in the form after ${key}`).toBe(false)
  }

  await page.keyboard.press('Escape')
  await expect(question).toHaveCount(0)
  await expect.poll(isInForm).toBe(true)
})

// A question can be higher than the screen. It opens with what is asked, and a finger gets to the answers.
for (const { title, path, opener, answer, prepare } of [
  { title: 'Admin-Rolle bestätigen', path: '/rollenverteilung', opener: 'Admin', answer: 'Bestätigen' },
  { title: 'Zieladresse löschen', path: '/zieladressen', opener: 'Zieladresse löschen', answer: 'Zieladresse löschen', prepare: chooseAddress },
]) {
  for (const { width, height } of [{ width: 360, height: 740 }, { width: 320, height: 568 }, { width: 667, height: 331 }]) {
    test(`the question "${title}" can be read and answered at ${width}x${height} with large letters`, { tag: '@F20' }, async ({ page }) => {
      await page.setViewportSize({ width, height })
      await open(page, path)
      await prepare?.(page)
      await page.addStyleTag({ content: 'html { font-size: 200% }' })
      await button(page, opener).click()

      const dialog = page.getByRole('dialog', { name: title, exact: true })
      await expect(dialog.getByRole('heading', { name: title })).toBeInViewport({ ratio: 1 })
      for (const name of [answer, 'Abbrechen']) {
        await button(dialog, name).scrollIntoViewIfNeeded()
        await expect(button(dialog, name)).toBeInViewport({ ratio: 0.9 })
      }
      const isStuck = await dialog.evaluate(box => box.scrollTop > 0 && getComputedStyle(box).overflowY === 'hidden')
      expect(isStuck, 'a finger cannot scroll there').toBe(false)
      await button(dialog, 'Abbrechen').click()
      await expect(dialog).toHaveCount(0)
      await expect(button(page, opener)).toBeFocused()
    })
  }
}

test('the preview of a template lies over its form and gives the keyboard back to it', { tag: '@F20' }, async ({ page }) => {
  await open(page, '/admin/email/templates', (route, key) =>
    key.endsWith('/preview') ? route.fulfill({ json: { subject: 'Willkommen an Bord', html: '<p>Hallo</p>', plainText: 'Hallo' } }) : undefined)
  await button(page, 'Bearbeiten').click()
  const form = page.getByRole('dialog', { name: 'Einladung bearbeiten' })
  await form.getByLabel('Überschrift').fill('Schön, dass du da bist')
  await button(form, 'Vorschau').click()

  const preview = page.getByRole('dialog', { name: 'Vorschau: Willkommen an Bord' })
  await expect(preview.getByTitle('Mail-Vorschau')).toBeVisible()
  await button(preview, 'Schließen').click()
  await expect(preview).toBeHidden()
  await expect(button(form, 'Vorschau')).toBeFocused()
  await expect(form.getByLabel('Überschrift')).toHaveValue('Schön, dass du da bist')
})

// Otherwise a second click while the first one is on its way sends it again.
const sending: { what: string; path: string; key: string; start: (page: Page) => Promise<unknown>; title: string; submit: string; done: string; opener: string }[] = [
  {
    what: 'a mail to many people', path: '/rundmail', key: 'POST admin/broadcast-emails', title: 'Zusammenfassung', submit: 'Jetzt senden', done: 'Rundmail an 12 Empfänger zur Zustellung eingereiht.', opener: 'Versand vorbereiten',
    start: async page => { await fillMail(page); await button(page, 'Versand vorbereiten').click() },
  },
  {
    what: 'a notice', path: '/admin/benachrichtigungen', key: 'POST admin/notifications', title: 'Neue Mitteilung', submit: 'Mitteilung erstellen', done: 'Mitteilung gespeichert.', opener: 'Neue Mitteilung',
    start: async page => {
      await button(page, 'Neue Mitteilung').click()
      await page.getByLabel('Titel').fill('Fahrzeug ausgefallen')
      await page.getByLabel('Nachricht').fill('Heute fährt kein Bus.')
    },
  },
]

for (const { what, path, key, start, title, submit, done, opener } of sending) {
  test(`${what} goes out once, and a refusal is told in the dialog`, { tag: '@F13' }, async ({ page }) => {
    let { goOn, allowed } = hold()
    let isRefused = true
    const sent = await open(page, path, async route => {
      await allowed
      return isRefused ? route.fulfill({ status: 400, json: 'Die Initiative existiert nicht.' }) : route.fulfill({ json: { recipientCount: 12 } })
    })
    await start(page)
    const dialog = page.getByRole('dialog', { name: title })
    await button(dialog, submit).dblclick()
    await expect.poll(() => sent.map(request => request.key)).toEqual([key])
    goOn()
    await expect(dialog.getByRole('alert')).toHaveText('Die Initiative existiert nicht.')
    await expect(dialog.getByRole('alert')).toBeInViewport({ ratio: 1 })
    expect(sent).toHaveLength(1)

    isRefused = false
    ;({ goOn, allowed } = hold())
    await button(dialog, submit).dblclick()
    goOn()
    await expect(dialog).toBeHidden()
    await expect(page.getByText(done)).toBeVisible()
    await expect(button(page, opener)).toBeFocused()
    expect(sent.map(request => request.key)).toEqual([key, key])
  })
}

// The list is loaded again after that. The place in it must not get lost, and an old entry must not be opened once more.
const changes: { title: string; path: string; opener: string; submit: string; list: string; entry: object; name?: string; isGone?: boolean }[] = [
  { title: 'Mitteilung bearbeiten', path: '/admin/benachrichtigungen', opener: 'Bearbeiten', submit: 'Änderungen speichern', list: '/api/v1/admin/notifications', entry: { ...notice, title: 'Neuer Stand' } },
  { title: 'Einladung bearbeiten', path: '/admin/email/templates', opener: 'Bearbeiten', submit: 'Speichern', list: '/api/v1/admin/email/templates', entry: { ...template, displayName: 'Neuer Stand' } },
  { title: 'Initiative bearbeiten', path: '/initiativen', opener: 'Bearbeiten', submit: 'Speichern', list: '/api/v1/admin/initiatives', entry: { ...initiatives[0], name: 'Neuer Stand' } },
  { title: 'Initiative hinzufügen', path: '/initiativen', opener: '+ Initiative hinzufügen', submit: 'Speichern', list: '/api/v1/admin/initiatives', entry: { ...initiatives[0], id: 3, name: 'Neuer Stand' }, name: 'Neuer Stand' },
  // Its row is gone, and with it the button that opened the window.
  { title: 'Initiative löschen', path: '/initiativen', opener: 'Löschen', submit: 'Löschen', list: '/api/v1/admin/initiatives', entry: { ...initiatives[1], name: 'Neuer Stand' }, isGone: true },
]

for (const { title, path, opener, submit, list, entry, name, isGone = false } of changes) {
  test(`after "${title}" the list is up to date and the keyboard is back at its button`, { tag: '@F20' }, async ({ page }) => {
    await open(page, path)
    await button(page, opener).click()
    const { goOn, allowed } = hold()
    await page.route(url => url.pathname === list, async route => {
      if (route.request().method() !== 'GET') return route.fallback()
      await allowed
      return route.fulfill({ json: [entry] })
    })
    const dialog = page.getByRole('dialog', { name: title })
    if (name) await dialog.getByRole('textbox', { name: 'Name' }).fill(name)
    const reloaded = page.waitForRequest(request => request.method() === 'GET' && new URL(request.url()).pathname === list)
    await button(dialog, submit).click()
    await reloaded
    await expect(dialog).toBeVisible()
    goOn()
    await expect(dialog).toBeHidden()
    await expect(page.getByText('Neuer Stand').filter({ visible: true }).first()).toBeVisible()
    if (!isGone) await expect(button(page, opener)).toBeFocused()
  })
}

// Whoever reads that a saved notice could not be saved writes it a second time.
test('a list of notices that does not load is not called a notice that could not be saved', { tag: '@F20' }, async ({ page }) => {
  await open(page, '/admin/benachrichtigungen')
  await button(page, 'Bearbeiten').click()
  await page.route(url => url.pathname === '/api/v1/admin/notifications', route => route.fulfill({ status: 503 }))
  await button(page, 'Änderungen speichern').click()
  await expect(page.getByText('Mitteilung gespeichert.')).toBeVisible()
  await expect(page.getByText('Die Mitteilungen konnten nicht geladen werden. Bitte versuche es in ein paar Minuten noch einmal.')).toBeVisible()
  await expect(page.getByText('nicht gespeichert')).toHaveCount(0)
})

test('switching a notice on or off tells what failed', { tag: '@F20' }, async ({ page }) => {
  let isAway = true
  await open(page, '/admin/benachrichtigungen', route => isAway ? route.fulfill({ status: 503 }) : undefined)
  await button(page, 'Deaktivieren').click()
  const failed = page.getByText('Der Status konnte nicht geändert werden. Bitte versuche es in ein paar Minuten noch einmal.')
  await expect(failed).toBeVisible()

  isAway = false
  await button(page, 'Deaktivieren').click()
  await expect(page.getByText('Mitteilung deaktiviert.')).toBeVisible()
  await expect(failed).toHaveCount(0)
})

test('a notice that was switched off is not switched on again by editing it', { tag: '@F13' }, async ({ page }) => {
  await open(page, '/admin/benachrichtigungen')
  await expect(button(page, 'Deaktivieren')).toBeVisible()
  // The list does not come again before the end of the test.
  const { goOn, allowed } = hold()
  await page.route(url => url.pathname === '/api/v1/admin/notifications', async route => {
    await allowed
    return route.fulfill({ json: [{ ...notice, isActive: false }] })
  })
  await button(page, 'Deaktivieren').click()
  await expect(page.getByText('Mitteilung deaktiviert.')).toBeVisible()
  await button(page, 'Bearbeiten').click()
  await expect(page.getByLabel('Sofort aktivieren')).not.toBeChecked()
  goOn()
})

test('after a role is confirmed the keyboard is back at its button', { tag: '@F20' }, async ({ page }) => {
  const { goOn, allowed } = hold()
  const sent = await open(page, '/rollenverteilung', async route => {
    await allowed
    return route.fulfill({ json: { roles: ['Fahrer', 'Admin'], activeRole: 'Admin' } })
  })
  await button(page, 'Admin').click()
  await button(page.getByRole('dialog', { name: 'Admin-Rolle bestätigen' }), 'Bestätigen').click()
  const role = page.getByRole('button', { name: /^Admin/ }).filter({ visible: true }).first()
  await expect(role).toBeFocused()
  await expect(role).toBeDisabled()
  // Locked while it is saved.
  await page.keyboard.press('Enter')
  goOn()
  await expect(role).toBeEnabled()
  await expect(role).toHaveAttribute('aria-pressed', 'true')
  await expect(role).toBeFocused()
  expect(sent).toHaveLength(1)
})

test('a driver whose role comes back is no longer shown as inactive', { tag: '@F20' }, async ({ page }) => {
  const user = { ...driver, id: 9, roles: ['Disponent'], activeRole: 'Disponent', fahrerId: 7, isActive: false, accountStatus: 'active' }
  await open(page, '/rollenverteilung', route => route.fulfill({ json: { roles: (route.request().postDataJSON() as { roles: string[] }).roles, activeRole: 'Disponent' } }))
  await page.route(url => url.pathname === '/api/v1/users', route =>
    route.fulfill({ json: { items: [user], page: 1, pageSize: 25, totalItems: 1, totalPages: 1 } }))
  await page.reload()
  const hint = page.getByText('Fahrer inaktiv').filter({ visible: true })
  const role = page.getByRole('button', { name: /^Fahrer/ }).filter({ visible: true })
  await expect(hint).toHaveCount(1)

  await role.click()
  await expect(role).toBeEnabled()
  await expect(role).toHaveAttribute('aria-pressed', 'true')
  await expect(hint).toHaveCount(0)

  await role.click()
  await expect(role).toBeEnabled()
  await expect(role).toHaveAttribute('aria-pressed', 'false')
  await expect(hint).toHaveCount(1)
})

test('Enter saves an initiative, and a refusal keeps what was entered', { tag: '@F20' }, async ({ page }) => {
  let isRefused = true
  const sent = await open(page, '/initiativen', route => isRefused ? route.fulfill({ status: 409, json: 'Diesen Namen gibt es schon.' }) : undefined)
  await button(page, 'Bearbeiten').click()
  const dialog = page.getByRole('dialog', { name: 'Initiative bearbeiten' })
  const name = dialog.getByRole('textbox', { name: 'Name' })
  await name.fill('')
  await name.press('Enter')
  await expect(dialog.getByRole('alert')).toHaveText('Bitte gib einen Namen ein.')
  await expect(name).toBeFocused()
  expect(sent).toEqual([])

  await name.fill('Bürgerbus Oberdorf')
  await name.press('Enter')
  await expect(dialog.getByRole('alert')).toHaveText('Diesen Namen gibt es schon.')
  await expect(name).toHaveValue('Bürgerbus Oberdorf')

  isRefused = false
  await name.press('Enter')
  await expect(dialog).toBeHidden()
  await expect(page.getByText('Initiative wurde erfolgreich aktualisiert.')).toBeVisible()
  expect(sent.map(request => request.body?.name)).toEqual(['Bürgerbus Oberdorf', 'Bürgerbus Oberdorf'])
})

test('the form of a new user says at each field what is missing', { tag: '@F20' }, async ({ page }) => {
  const sent = await open(page, '/rollenverteilung')
  await button(page, '+ Benutzer anlegen').click()
  const dialog = page.getByRole('dialog', { name: 'Benutzer anlegen' })
  await button(dialog, 'Benutzer anlegen').click()
  for (const [label, message] of [['Rolle', 'Bitte eine Rolle auswählen.'], ['Initiative', 'Bitte eine Initiative auswählen.'], ['Name', 'Name ist erforderlich.'], ['E-Mail', 'E-Mail ist erforderlich.']]) {
    await expect(dialog.getByLabel(label)).toHaveAccessibleDescription(new RegExp(message))
    await expect(dialog.getByLabel(label)).toHaveAttribute('aria-invalid', 'true')
  }
  expect(sent).toEqual([])
})

test('a new user needs an address that can receive the invitation', { tag: '@F20' }, async ({ page }) => {
  const sent = await open(page, '/rollenverteilung')
  await button(page, '+ Benutzer anlegen').click()
  const dialog = await fillUser(page, 'Fahrer')
  const address = dialog.getByLabel('E-Mail')
  await address.fill('jörg@example.invalid')
  await address.press('Enter')
  await expect(address).toHaveAccessibleDescription(/Umlaute/)
  expect(sent).toEqual([])

  await address.fill('joerg@example.invalid')
  await address.press('Enter')
  await expect(dialog).toBeHidden()
  expect(sent.map(request => request.body?.email)).toEqual(['joerg@example.invalid'])
})

// Trying again would only bring "this address is taken".
test('a new user is there although the list does not load', { tag: '@F20' }, async ({ page }) => {
  await open(page, '/rollenverteilung')
  await button(page, '+ Benutzer anlegen').click()
  const dialog = await fillUser(page, 'Fahrer')
  await page.route(url => url.pathname === '/api/v1/users', route => route.request().method() === 'GET' ? route.fulfill({ status: 503 }) : route.fallback())
  await dialog.getByLabel('E-Mail').press('Enter')
  await expect(dialog).toBeHidden()
  await expect(page.getByText('Benutzer wurde angelegt. Die Einladung wird per E-Mail verschickt.')).toBeVisible()
  await expect(page.getByText(/konnten nicht geladen werden/)).toBeVisible()
})

test('a new admin is asked about once more, and cancelling leads back to the form', { tag: '@F20' }, async ({ page }) => {
  const sent = await open(page, '/rollenverteilung')
  await button(page, '+ Benutzer anlegen').click()
  const dialog = await fillUser(page, 'Admin')
  await dialog.getByLabel('E-Mail').press('Enter')

  const question = page.getByRole('dialog', { name: 'Admin-Rolle bestätigen' })
  await expect(question).toHaveAccessibleDescription(/Neue Testperson.*weitreichende Berechtigungen/)
  await expect(button(question, 'Abbrechen')).toBeFocused()
  await button(question, 'Abbrechen').click()
  await expect(question).toBeHidden()
  await expect(dialog.getByLabel('E-Mail')).toBeFocused()
  await expect(dialog.getByLabel('Name')).toHaveValue('Neue Testperson')
  expect(sent).toEqual([])

  await dialog.getByLabel('E-Mail').press('Enter')
  await button(question, 'Bestätigen').click()
  await expect(dialog).toBeHidden()
  await expect(button(page, '+ Benutzer anlegen')).toBeFocused()
  expect(sent.map(request => request.key)).toEqual(['POST users'])
})

// These messages were on the page behind the form.
test('the form of a template says itself what happened', { tag: '@F20' }, async ({ page }) => {
  let status = 400
  const { goOn, allowed } = hold()
  const sent = await open(page, '/admin/email/templates', async route => {
    if (status === 400) return route.fulfill({ status, json: 'Der Platzhalter {{Link}} fehlt.' })
    await allowed
    return route.fulfill({ json: {} })
  })
  await button(page, 'Bearbeiten').click()
  const dialog = page.getByRole('dialog', { name: 'Einladung bearbeiten' })
  await dialog.getByLabel('Haupttext').fill('Hallo')
  await button(dialog, 'Speichern').click()
  await expect(dialog.getByRole('alert')).toHaveText('Der Platzhalter {{Link}} fehlt.')
  await expect(dialog.getByRole('alert')).toBeInViewport({ ratio: 1 })

  status = 200
  await dialog.getByLabel('Empfänger der Testmail').fill('test@example.invalid')
  await button(dialog, 'Testmail senden').dblclick()
  goOn()
  await expect(dialog.getByRole('status')).toHaveText('Die Testmail wurde zur Versandwarteschlange hinzugefügt.')
  await expect(dialog.getByRole('alert')).toHaveCount(0)
  expect(sent.map(request => request.key)).toEqual(['PUT admin/email/templates/UserCreated', 'POST admin/email/templates/UserCreated/test-send'])
})

// Otherwise a change can only be checked once it goes out in real mails.
test('the preview and the test mail take what is in the form', { tag: '@F20' }, async ({ page }) => {
  const sent = await open(page, '/admin/email/templates', (route, key) =>
    key.endsWith('/preview') ? route.fulfill({ json: { subject: 'Neuer Betreff', html: '<p>Hallo</p>', plainText: 'Hallo' } }) : undefined)
  await button(page, 'Bearbeiten').click()
  const dialog = page.getByRole('dialog', { name: 'Einladung bearbeiten' })
  await dialog.getByLabel('Betreff').fill('Neuer Betreff')
  await button(dialog, 'Vorschau').click()
  await button(page.getByRole('dialog', { name: 'Vorschau: Neuer Betreff' }), 'Schließen').click()
  await dialog.getByLabel('Empfänger der Testmail').fill('test@example.invalid')
  await button(dialog, 'Testmail senden').click()
  await expect(dialog.getByRole('status')).toBeVisible()
  expect(sent.map(request => request.body)).toMatchObject([
    { subject: 'Neuer Betreff', heading: 'Willkommen' },
    { email: 'test@example.invalid', template: { subject: 'Neuer Betreff', heading: 'Willkommen' } },
  ])
})

test('a template can be saved while its test mail is on its way', { tag: '@F20' }, async ({ page }) => {
  const { goOn, allowed } = hold()
  const sent = await open(page, '/admin/email/templates', async route => { await allowed; return route.fulfill({ json: {} }) })
  await button(page, 'Bearbeiten').click()
  const dialog = page.getByRole('dialog', { name: 'Einladung bearbeiten' })
  await dialog.getByLabel('Empfänger der Testmail').fill('test@example.invalid')
  await button(dialog, 'Testmail senden').dblclick()
  await dialog.getByLabel('Haupttext').fill('Hier ist dein {{Link}}.')
  await button(dialog, 'Speichern').dblclick()
  await expect.poll(() => sent.map(request => request.key)).toEqual(['POST admin/email/templates/UserCreated/test-send', 'PUT admin/email/templates/UserCreated'])
  goOn()
  await expect(dialog).toBeHidden()
  expect(sent).toHaveLength(2)
})

test('saving or closing a template gives up a preview that is still on its way', { tag: '@F20' }, async ({ page }) => {
  let { goOn, allowed } = hold()
  const sent = await open(page, '/admin/email/templates', async (route, key) => {
    if (key.endsWith('/preview')) await allowed
    return route.fulfill({ json: { subject: 'Willkommen an Bord', html: '<p>Hallo</p>', plainText: 'Hallo' } })
  })
  const dialog = page.getByRole('dialog', { name: 'Einladung bearbeiten' })
  const preview = page.getByRole('dialog', { name: 'Vorschau: Willkommen an Bord' })
  const gaveUp = () => page.waitForEvent('requestfailed', request => request.url().endsWith('/preview'))
  for (const leave of ['Speichern', 'Dialog schließen']) {
    await button(page, 'Bearbeiten').click()
    await button(dialog, 'Vorschau').click()
    const cancelled = gaveUp()
    await button(dialog, leave).click()
    await cancelled
    await expect(page.getByRole('dialog')).toHaveCount(0)
    await expect(button(page, 'Bearbeiten')).toBeFocused()
  }

  // The next one is not kept waiting by it.
  const old = goOn
  ;({ goOn, allowed } = hold())
  goOn()
  await button(page, 'Bearbeiten').click()
  await button(dialog, 'Vorschau').click()
  await expect(preview).toBeVisible()
  await button(preview, 'Schließen').click()
  old()

  // Nothing is reset, so the preview still counts.
  ;({ goOn, allowed } = hold())
  page.once('dialog', question => void question.dismiss())
  await button(dialog, 'Vorschau').click()
  await button(dialog, 'Standard wiederherstellen').click()
  goOn()
  await expect(preview).toBeVisible()
  expect(sent.map(request => request.key.split('/').at(-1))).toEqual(['preview', 'UserCreated', 'preview', 'preview', 'preview'])
})

test('a refused test mail is still told after the template was saved meanwhile', { tag: '@F20' }, async ({ page }) => {
  const [mailTest, save] = [hold(), hold()]
  const sent = await open(page, '/admin/email/templates', async (route, key) => {
    if (!key.endsWith('/test-send')) { await save.allowed; return route.fulfill({ json: {} }) }
    await mailTest.allowed
    return route.fulfill({ status: 400, json: 'Diese Adresse gibt es nicht.' })
  })
  await button(page, 'Bearbeiten').click()
  const dialog = page.getByRole('dialog', { name: 'Einladung bearbeiten' })
  await dialog.getByLabel('Empfänger der Testmail').fill('test@example.invalid')
  await button(dialog, 'Testmail senden').click()
  await button(dialog, 'Speichern').click()
  await expect.poll(() => sent).toHaveLength(2)
  mailTest.goOn()
  await expect(dialog.getByRole('alert')).toHaveText('Diese Adresse gibt es nicht.')
  save.goOn()
  await expect(dialog).toBeHidden()
  await expect(page.getByText('Vorlage gespeichert.')).toBeVisible()
  await expect(page.getByText('Diese Adresse gibt es nicht.')).toBeVisible()
})

// As on a laptop that is zoomed in to 300 and 400 %. The wheel does not reach what is cut off.
for (const { title, path, opener, last, prepare } of windows) {
  test(`"${title}" can be used on a very low screen`, { tag: '@F20' }, async ({ page }) => {
    await open(page, path)
    await expect(button(page, opener)).toBeVisible()
    await prepare?.(page)
    await button(page, opener).click()
    // Text is wider on some systems, and WCAG 1.4.12 asks for this much space between the letters. So the buttons wrap.
    await page.addStyleTag({ content: '* { letter-spacing: 0.12em !important; word-spacing: 0.16em !important }' })
    const dialog = page.getByRole('dialog', { name: title, exact: true })
    const isSeen = (element: Locator) => element.evaluate(node => new Promise<boolean>(resolve => {
      new IntersectionObserver((entries, observer) => { observer.disconnect(); resolve(entries[0].intersectionRatio > 0.99) }).observe(node)
    }))
    const fields = dialog.getByRole('textbox').or(dialog.getByRole('combobox'))
    const first = await fields.count() > 0 ? [fields.first()] : []
    for (const [width, height] of [[455, 207], [320, 256], [341, 156]]) {
      await page.setViewportSize({ width, height })
      await page.mouse.move(width / 2, height / 2)
      await page.mouse.wheel(0, -5000)
      for (const element of [...first, button(dialog, last)]) {
        await expect.poll(async () => {
          if (await isSeen(element)) return true
          await page.mouse.wheel(0, 40)
          return false
        }, { message: `${await element.innerText() || 'the first field'} on ${width} x ${height} px`, intervals: [30], timeout: 8000 }).toBe(true)
      }
    }
  })
}

// There the buttons scroll with the fields, and with them the message.
test('on a very low screen a refusal comes into sight', { tag: '@F20' }, async ({ page }) => {
  await open(page, '/initiativen', route => route.fulfill({ status: 400, json: 'Der Platzhalter {{Link}} fehlt.' }))
  await page.setViewportSize({ width: 455, height: 207 })
  await button(page, 'Bearbeiten').click()
  const name = page.getByRole('dialog').getByRole('textbox', { name: 'Name' })
  await name.fill('')
  await name.press('Enter')
  await expect(page.getByText('Bitte gib einen Namen ein.')).toBeInViewport({ ratio: 1 })

  await page.goto('/admin/email/templates')
  await button(page, 'Bearbeiten').click()
  await page.getByLabel('Empfänger der Testmail').fill('test@example.invalid')
  await button(page, 'Testmail senden').click()
  await expect(page.getByText('Der Platzhalter {{Link}} fehlt.')).toBeInViewport({ ratio: 1 })

  await page.goto('/initiativen')
  await button(page, 'Löschen').click()
  await button(page.getByRole('dialog'), 'Löschen').click()
  await expect(page.getByRole('dialog').getByText('Der Platzhalter {{Link}} fehlt.')).toBeInViewport({ ratio: 1 })

  // A form that had this frame before.
  await page.setViewportSize({ width: 640, height: 300 })
  await page.goto('/zieladressen')
  await button(page, 'Zieladresse hinzufügen').click()
  await page.getByRole('dialog').getByRole('textbox').first().press('Enter')
  await expect(page.getByRole('dialog').getByRole('alert')).toBeInViewport({ ratio: 1 })

  // A form within a window, with a message of its own.
  await page.goto('/fahrerinfos')
  await page.getByRole('checkbox', { name: 'Erika Beispiel auswählen' }).check()
  await button(page, 'Abwesenheiten').click()
  const absences = page.getByRole('dialog')
  await button(absences, 'Abwesenheit eintragen').click()
  await absences.getByLabel('Datum von').press('Enter')
  await expect(absences.getByRole('alert')).toBeInViewport({ ratio: 1 })
})

test('on a very low screen a hint does not pull the view away from what is being filled in', { tag: '@F16' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true, role: 'disponent' })
  api.rentalRequests = [rentalRequest(1, dayFromToday(5), { personenzahl: 9 })]
  const { goOn, allowed } = hold()
  await page.route(url => url.pathname === '/api/v1/vehicles', async route => { await allowed; return route.fallback() })
  await page.setViewportSize({ width: 455, height: 207 })
  await page.goto('/mietanfragen')
  await button(page, 'Annehmen').click()
  const dialog = page.getByRole('dialog', { name: 'Mietanfrage annehmen' })
  const title = dialog.getByRole('heading', { name: 'Mietanfrage annehmen' })
  await expect(title).toBeInViewport({ ratio: 1 })
  goOn()
  await expect(dialog.getByRole('status')).toHaveText(/^Angefragt sind 9 Personen/)
  await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))))
  await expect(title).toBeInViewport({ ratio: 1 })
})
