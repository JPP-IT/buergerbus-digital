import { expect, test, type Locator, type Page } from '@playwright/test'

import { findClippedText, findFieldsWithoutName, findSmallTargets } from './layout'
import { dayFromToday, driver, initiatives, mockApi, targetAddress, type MockApi } from './mockApi'

// F15: every control of the master data and administration pages and of their dialogs is at least 44 x 44 px, on a
// phone and in the tables of a tablet held sideways. None of them has a link inside running text, which could stay
// smaller. The calendar, the rides and the own profile are in mobile.spec.ts.
// F20: every field on these pages has a name.

let api: MockApi
// Of the page and all its dialogs, so that one run lists every one of them.
let tooSmall: Set<string>
let nameless: Set<string>

test.beforeEach(() => {
  tooSmall = new Set()
  nameless = new Set()
})

test.afterEach(() => {
  expect.soft([...tooSmall], 'controls at least 44 x 44 px').toEqual([])
  expect.soft([...nameless], 'every field has a name').toEqual([])
  expect(api.unhandled, 'every request of the page is answered by the mock').toEqual([])
})

const admin = { ...driver, id: 8, username: 'verwaltung.test', email: 'verwaltung@example.test', vorname: 'Vera', activeRole: 'admin', roles: ['admin', 'disponent'], fahrer: null }
const invited = { ...driver, id: 9, username: 'eingeladen.test', email: 'eingeladen@example.test', isActive: true, accountStatus: 'invited' }
const passenger = {
  id: 1, vorname: 'Anna', nachname: 'Musterfrau', adresse: 'Testweg 1, 12345 Musterstadt', telefonnummer: '01234 567890', festnetznummer: '01234 567891',
  handynummer: '0170 1234567', email: 'anna@example.test', aktiv: true, initiativeId: 1, initiativeName: 'Testinitiative',
}
const settings = {
  temporaryParticipantRetentionDays: 30, inactivePassengerRetentionDays: 365, enableDriverAssignmentEmails: true, enableSelfRegistrationEmails: true,
  defaultRideDurationMinutes: 60, showDashboardNotifications: true, maxEmailAttempts: 5, emailHistoryRetentionDays: 90, maxEmailsPerMinute: 30,
  enableEmailHistoryCleanup: true, auditLogRetentionDays: 365, notificationRetentionDays: 90, updatedAtUtc: '2026-12-01T00:00:00Z',
}
const notification = {
  id: 'n1', title: 'Neue Haltestelle', message: 'Ab Montag am Marktplatz.', audience: 'All', initiativeId: null, initiativeName: null, priority: 'Info',
  validFromUtc: '2026-12-01T00:00:00Z', validUntilUtc: null, isActive: true, createdAtUtc: '2026-12-01T00:00:00Z', updatedAtUtc: null,
}
const mail = {
  id: 'm1', emailType: 'UserCreated', recipient: 'eingeladen@example.test', subject: 'Einladung', status: 'Sent', attempts: 1,
  createdAtUtc: '2026-12-01T00:00:00Z', sentAtUtc: '2026-12-01T00:01:00Z', nextAttemptUtc: null, lastError: null,
}
const template = {
  id: 1, templateType: 'UserCreated', displayName: 'Einladung', description: 'Geht an neue Konten.', allowedPlaceholders: ['Name', 'Link'], requiredPlaceholders: ['Link'],
  subject: 'Einladung', heading: 'Willkommen', intro: 'Hallo', body: 'Bitte öffne den Link.', closing: 'Viele Grüße', signature: 'Testinitiative', footer: '', updatedAtUtc: '2026-12-01T00:00:00Z',
}
const sitePage = { id: 'p1', slug: 'impressum', title: 'Impressum', content: 'Angaben zur Testinitiative', isPublished: true, showInFooter: true, footerSortOrder: 1 }
const footerLink = { id: 'f1', label: 'Impressum', linkType: 'InternalPage', sitePageId: 'p1', sitePageSlug: 'impressum', externalUrl: null, sortOrder: 1, isActive: true, openInNewTab: false }

// An admin sees everything on these pages.
async function open(page: Page, path: string, answers: Record<string, unknown> = {}) {
  api = await mockApi(page, { signedIn: true, role: 'admin' })
  await page.route(url => url.pathname in answers, route => route.fulfill({ json: answers[new URL(route.request().url()).pathname] }))
  await page.goto(path)
}

// Measures the page as soon as the element is there.
async function measure(element: Locator) {
  await expect(element).toBeVisible()
  for (const target of await findSmallTargets(element.page(), { withDisabled: true })) tooSmall.add(target)
  for (const field of await findFieldsWithoutName(element.page())) nameless.add(field)
}

const heading = (page: Page, name: string) => page.getByRole('heading', { name, exact: true })
// Cards on the phone, a table on the tablet.
const inList = (locator: Locator) => locator.filter({ visible: true }).first()

test('login and password pages', { tag: '@F15' }, async ({ page }) => {
  api = await mockApi(page)
  for (const [path, title] of [['/', 'Login'], ['/passwort-vergessen', 'Passwort vergessen'], ['/reset-password#token=test-token', 'Neues Passwort setzen'], ['/konto-aktivieren#token=test-token', 'Konto aktivieren']]) {
    await page.goto(path)
    await measure(heading(page, title))
  }
})

test('passengers', { tag: '@F15' }, async ({ page }) => {
  await open(page, '/fahrgastinfos', { '/api/v1/passengers': [passenger] })
  await measure(inList(page.getByRole('link', { name: passenger.telefonnummer })))

  await page.getByRole('button', { name: 'Fahrgast hinzufügen' }).click()
  await measure(page.getByRole('dialog', { name: 'Fahrgast hinzufügen' }))
  await page.getByRole('button', { name: 'Hinzufügen schließen' }).click()

  await inList(page.getByRole('checkbox').or(page.getByRole('button', { name: 'Details' }))).click()
  await page.getByRole('button', { name: 'Gast löschen' }).click()
  await measure(page.getByRole('dialog', { name: 'Fahrgast löschen' }))
})

test('a long phone number of a passenger wraps', { tag: '@F15' }, async ({ page }) => {
  const long = { ...passenger, telefonnummer: '01234/567890,0170/1234567(Tochter)abends' }
  await open(page, '/fahrgastinfos', { '/api/v1/passengers': [long] })
  await measure(inList(page.getByRole('link', { name: long.telefonnummer })))
  expect(await findClippedText(page), 'no text cut off by its box').toEqual([])
})

test('vehicles', { tag: '@F15' }, async ({ page }) => {
  await open(page, '/fahrzeuginfos', {
    '/api/v1/initiatives/options': initiatives,
    '/api/v1/vehicles/1/maintenance': [{ id: 11, fahrzeugId: 1, initiativeId: 1, letzterTermin: `${dayFromToday(-30)}T00:00:00`, naechsterTermin: null, grund: 'Inspektion', ort: 'Werkstatt Nord', kosten: 120 }],
    '/api/v1/vehicles/1/damages': [{ id: 12, fahrzeugId: 1, initiativeId: 1, beschreibung: 'Kratzer an der Tür', entstandenAm: `${dayFromToday(-30)}T00:00:00`, behobenAm: null, status: 'Offen' }],
  })
  api.blockedPeriods.push({ id: 900, fahrzeugId: 1, von: `${dayFromToday(1)}T00:00:00`, bis: `${dayFromToday(2)}T00:00:00`, grund: 'Werkstatt' })
  await inList(page.getByRole('checkbox')).check()
  await measure(heading(page, 'Fahrzeugverwaltung'))

  await page.getByRole('button', { name: 'Daten bearbeiten' }).click()
  const dialog = page.getByRole('dialog', { name: 'Fahrzeugdaten bearbeiten' })
  await measure(dialog)
  for (const [tab, entry] of [['Wartungen', 'Werkstatt Nord'], ['Schäden', 'Kratzer an der Tür']]) {
    await dialog.getByRole('button', { name: tab }).click()
    await inList(dialog.getByRole('button', { name: 'Bearbeiten' }).or(dialog.getByRole('cell', { name: entry }))).click()
    await measure(dialog.getByRole('button', { name: 'Änderungen speichern' }))
  }
  await dialog.getByRole('button', { name: 'Sperrzeiten' }).click()
  await dialog.getByRole('button', { name: /^Bearbeiten/ }).click()
  await dialog.getByRole('checkbox', { name: 'Ganztägig' }).uncheck()
  await measure(dialog.getByRole('combobox', { name: 'Uhrzeit von: Stunde' }))
})

test('drivers and their form', { tag: '@F15' }, async ({ page }) => {
  await open(page, '/fahrerinfos')
  await inList(page.getByRole('checkbox', { name: 'Erika Beispiel auswählen' })).check()
  await measure(heading(page, 'Fahrerinfos'))
  await page.getByRole('button', { name: 'Bearbeiten', exact: true }).click()
  await measure(page.getByRole('dialog', { name: 'Profil von Erika Beispiel bearbeiten' }))
})

test('target addresses', { tag: '@F15' }, async ({ page }) => {
  await open(page, '/zieladressen')
  api.targetAddresses.push(targetAddress(601, 'Ärztehaus am Markt'))
  await page.reload()
  await inList(page.getByRole('checkbox').or(page.getByRole('button', { name: 'Ärztehaus am Markt auswählen' }))).click()
  await measure(heading(page, 'Zieladressen'))

  await page.getByRole('button', { name: 'Bearbeiten', exact: true }).click()
  await measure(page.getByRole('dialog', { name: 'Zieladresse bearbeiten' }))
})

test('initiatives', { tag: '@F15' }, async ({ page }) => {
  await open(page, '/initiativen', { '/api/v1/admin/initiatives/1/delete-preview': { initiativeId: 1, initiativeName: 'Testinitiative', canDelete: false, isDefault: false, reason: 'Es sind noch Konten zugeordnet.', affected: {} } })
  await measure(inList(page.getByRole('button', { name: 'Bearbeiten' })))

  await inList(page.getByRole('button', { name: 'Bearbeiten' })).click()
  await measure(heading(page, 'Initiative bearbeiten'))
  await page.getByRole('button', { name: 'Abbrechen' }).click()

  await inList(page.getByRole('button', { name: 'Löschen' })).click()
  await measure(page.getByRole('dialog', { name: 'Initiative löschen' }))
})

test('users and their roles', { tag: '@F15' }, async ({ page }) => {
  await open(page, '/rollenverteilung', {
    '/api/v1/initiatives/options': initiatives,
    '/api/v1/roles': ['admin', 'disponent', 'fahrer', 'gast'].map((name, index) => ({ id: index + 1, name })),
    '/api/v1/users': { items: [{ ...admin, isActive: true }, invited], page: 1, pageSize: 25, totalItems: 2, totalPages: 1 },
  })
  await measure(inList(page.getByRole('button', { name: 'Einladung erneut senden' })))

  await page.getByRole('button', { name: '+ Benutzer anlegen' }).click()
  await measure(page.getByRole('dialog', { name: 'Benutzer anlegen' }))
  await page.getByRole('button', { name: 'Dialog schließen' }).click()

  // The second one is the invited user, who is not an admin yet.
  await page.getByRole('button', { name: 'admin', exact: true }).filter({ visible: true }).last().click()
  await measure(page.getByRole('dialog', { name: 'Admin-Rolle bestätigen' }))
})

test('profile of a user', { tag: '@F15' }, async ({ page }) => {
  await open(page, `/users/${invited.id}/profile`, { [`/api/v1/users/${invited.id}`]: invited })
  await measure(page.getByRole('button', { name: 'Profil bearbeiten' }))

  await page.getByRole('button', { name: 'Profil bearbeiten' }).click()
  await measure(page.getByRole('button', { name: 'Profil speichern' }))
})

test('notifications', { tag: '@F15' }, async ({ page }) => {
  await open(page, '/admin/benachrichtigungen', { '/api/v1/admin/notifications': [notification] })
  await measure(page.getByRole('cell', { name: notification.title }))

  await page.getByRole('button', { name: 'Bearbeiten' }).click()
  await measure(heading(page, 'Mitteilung bearbeiten'))
})

test('mails', { tag: '@F15' }, async ({ page }) => {
  await open(page, '/admin/email', {
    '/api/v1/admin/settings': settings,
    '/api/v1/admin/email/templates': [template],
    '/api/v1/admin/email/dashboard': { pending: 0, processing: 0, sentToday: 1, failed: 1, activeAutomaticEmails: 2 },
    '/api/v1/admin/email/outbox': { items: [mail, { ...mail, id: 'm2', status: 'Failed', lastError: 'Postfach voll' }], page: 1, pageSize: 25, totalCount: 60 },
  })
  await measure(page.getByRole('button', { name: 'Erneut senden' }))

  await page.getByRole('button', { name: 'Details öffnen' }).click()
  await measure(heading(page, 'Versandinformationen'))
  await page.getByRole('button', { name: 'Schließen', exact: true }).click()

  await page.getByLabel('Betreff').fill('Winterfahrplan')
  await page.getByLabel('Nachricht').fill('Ab Januar gelten neue Zeiten.')
  await page.getByRole('button', { name: 'Vorschau' }).click()
  await measure(heading(page, 'Zusammenfassung'))
})

test('templates of the mails', { tag: '@F15' }, async ({ page }) => {
  await open(page, '/admin/email/templates', {
    '/api/v1/admin/email/templates': [template],
    [`/api/v1/admin/email/templates/${template.templateType}/preview`]: { subject: 'Einladung zu Bürgerbus Digital für die Testinitiative', html: '<p>Hallo</p>', plainText: 'Hallo' },
  })
  await measure(inList(page.getByRole('button', { name: 'Bearbeiten' })))

  await inList(page.getByRole('button', { name: 'Bearbeiten' })).click()
  await measure(heading(page, 'Einladung bearbeiten'))
  await page.getByRole('button', { name: 'Vorschau' }).click()
  await measure(page.getByTitle('Mail-Vorschau'))
  await page.getByRole('button', { name: 'Schließen', exact: true }).click()
  await page.getByRole('button', { name: 'Dialog schließen' }).click()

  await page.route(url => url.pathname === '/api/v1/admin/email/templates', route => route.fulfill({ status: 503 }))
  await page.reload()
  await measure(page.getByRole('button', { name: 'Erneut laden' }))
})

test('change log', { tag: '@F15' }, async ({ page }) => {
  const entry = { id: 7, timestampUtc: '2026-12-01T10:00:00Z', action: 'Deleted', entityType: 'Passenger', entityId: '3', initiativeName: 'Testinitiative', result: 'Success' }
  await open(page, '/admin/audit-logs', {
    '/api/v1/admin/audit-logs': { items: [entry], page: 1, pageSize: 25, totalCount: 1 },
    '/api/v1/admin/audit-logs/7': { ...entry, metadata: {} },
  })
  await measure(page.getByRole('row').filter({ hasText: 'Passenger #3' }))
  await page.getByRole('button', { name: 'Details öffnen' }).click()
  await measure(page.getByRole('dialog', { name: 'Deleted' }))
})

test('settings', { tag: '@F15' }, async ({ page }) => {
  await open(page, '/admin/einstellungen', { '/api/v1/admin/settings': settings })
  await page.getByLabel('Mailverlauf (Tage)').fill('30')
  await measure(heading(page, 'Einstellungen'))

  await page.getByRole('button', { name: 'Speichern' }).click()
  await measure(page.getByRole('dialog', { name: 'Löschfrist verkürzen?' }))
})

test('pages and links of the footer', { tag: '@F15' }, async ({ page }) => {
  await open(page, '/admin/seiten', { '/api/v1/admin/pages': { pages: [sitePage] }, '/api/v1/admin/footer-links': { links: [footerLink] } })
  await page.getByRole('button', { name: 'Bearbeiten' }).click()
  await measure(heading(page, 'Seite bearbeiten'))
  await page.getByRole('button', { name: 'Löschen' }).click()
  await measure(page.getByRole('dialog', { name: 'Seite löschen' }))

  await page.goto('/admin/footer-links')
  await page.getByRole('button', { name: 'Bearbeiten' }).click()
  await measure(heading(page, 'Footer-Link bearbeiten'))
  await page.getByLabel('Link-Typ').selectOption('ExternalUrl')
  await measure(page.getByLabel('Externe URL'))
})
