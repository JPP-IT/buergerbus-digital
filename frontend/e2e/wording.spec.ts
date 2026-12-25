import { expect, test } from '@playwright/test'

import { inList, openAsAdmin } from './adminPages'
import { buildRides, mockApi, today, type MockApi } from './mockApi'

// F20: the texts say "du" throughout and count correctly.

let api: MockApi

test.afterEach(() => {
  expect(api.unhandled, 'every request of the page is answered by the mock').toEqual([])
})

test('a day with one ride and one passenger counts in the singular', { tag: '@F20' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true })
  const [ride] = buildRides()
  const single = { ...ride, anzahlFahrgaeste: 1, teilnehmer: ride.teilnehmer.slice(0, 1) }
  await page.route(url => url.pathname === '/api/v1/rides', route => route.fulfill({ json: [single] }))
  await page.goto('/dashboard')
  await page.getByRole('button', { name: /1 Fahrt/ }).first().click()

  const day = page.getByRole('dialog')
  await expect(day.getByText('1 Fahrt', { exact: true })).toBeVisible()
  await expect(day.getByText('1 Fahrgast', { exact: true })).toBeVisible()
  await expect(day.getByText(/\b1 (Fahrten|Fahrgäste)/)).toHaveCount(0)
})

test('what goes with an initiative is counted in the singular', { tag: '@F20' }, async ({ page }) => {
  api = await openAsAdmin(page, '/initiativen', {
    '/api/v1/admin/initiatives/1/delete-preview': {
      initiativeId: 1, initiativeName: 'Testinitiative', canDelete: true, isDefault: false, reason: null,
      affected: { users: 1, vehicles: 1, maintenanceRecords: 1, damageReports: 1, blockedPeriods: 1, rides: 1, rideSegments: 1, rentalRequests: 1, passengers: 1, targetAddresses: 2, notices: 0 },
    },
  })
  await inList(page.getByRole('button', { name: 'Löschen' })).click()
  await expect(page.getByRole('dialog', { name: 'Initiative löschen' }).getByRole('listitem')).toHaveText([
    '1 Benutzer-Zuordnung', '1 Fahrzeug', '1 Wartungseintrag', '1 Schadensmeldung', '1 Sperrzeit', '1 Fahrt', '1 Teilstrecke', '1 Mietanfrage',
    '1 Fahrgast', '2 Zieladressen', '0 Mitteilungen',
  ])
})

test('mails and groups are counted in the singular', { tag: '@F20' }, async ({ page }) => {
  const sent = { id: 'm1', emailType: 'UserCreated', recipient: 'gast@example.test', subject: 'Einladung', status: 'Sent', attempts: 1, createdAtUtc: `${today()}T08:00:00Z`, sentAtUtc: `${today()}T08:01:00Z`, nextAttemptUtc: null, lastError: null }
  api = await openAsAdmin(page, '/admin/email', {
    '/api/v1/admin/settings': { enableDriverAssignmentEmails: true, enableSelfRegistrationEmails: true },
    '/api/v1/admin/email/templates': [{ id: 1, templateType: 'UserCreated', displayName: 'Einladung' }],
    '/api/v1/admin/email/dashboard': { pending: 0, processing: 0, sentToday: 1, failed: 1, activeAutomaticEmails: 2 },
    '/api/v1/admin/email/outbox': { items: [sent], page: 1, pageSize: 25, totalCount: 1 },
  })
  await expect(page.getByText('Bei 1 E-Mail ist der Versand gescheitert oder unklar.')).toBeVisible()
  await expect(page.getByText('1 Eintrag', { exact: true })).toBeVisible()
  await expect(page.getByText('1 Vorlage', { exact: true })).toBeVisible()
  await expect(page.getByText(/\b1 (E-Mails|Mails|Einträge|Vorlagen)/)).toHaveCount(0)

  await page.getByRole('checkbox').first().check()
  await page.getByLabel('Betreff').fill('Winterfahrplan')
  await page.getByLabel('Nachricht').fill('Ab Januar gelten neue Zeiten.')
  await page.getByRole('button', { name: 'Vorschau' }).click()
  await expect(page.getByRole('dialog', { name: 'Zusammenfassung' }).getByText('1 ausgewählte Gruppe', { exact: true })).toBeVisible()
})
