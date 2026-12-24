import { expect, test, type Page } from '@playwright/test'

import { mockApi } from './mockApi'

const settings = {
  temporaryParticipantRetentionDays: 30, inactivePassengerRetentionDays: 365, enableDriverAssignmentEmails: true,
  enableSelfRegistrationEmails: true, defaultRideDurationMinutes: 60, showDashboardNotifications: true,
  maxEmailAttempts: 5, emailHistoryRetentionDays: 90, maxEmailsPerMinute: 30, enableEmailHistoryCleanup: true,
  auditLogRetentionDays: 365, notificationRetentionDays: 90, updatedAtUtc: '2026-12-01T00:00:00Z',
}

async function openSettings(page: Page, version: { status?: number; json: unknown }) {
  await mockApi(page, { signedIn: true, role: 'admin' })
  await page.route(url => url.pathname === '/api/v1/admin/settings', route => route.fulfill({ json: settings }))
  await page.route(url => url.pathname === '/api/v1/admin/version', route => route.fulfill(version))
  await page.goto('/admin/einstellungen')
  await expect(page.getByLabel('Standardfahrtdauer (Minuten)')).toHaveValue('60')
}

test('the settings name the version that runs', { tag: '@P3' }, async ({ page }) => {
  await openSettings(page, { json: { version: 'v1.1.0-248-g49727b5' } })

  await expect(page.getByText('Version v1.1.0-248-g49727b5', { exact: true })).toBeVisible()
})

test('without a version the settings say so and still work', { tag: '@P3' }, async ({ page }) => {
  await openSettings(page, { json: { version: null } })

  await expect(page.getByText('Version unbekannt', { exact: true })).toBeVisible()
  await expect(page.getByRole('alert')).toBeEmpty()
})

test('a failed request for the version does not get in the way', { tag: '@P3' }, async ({ page }) => {
  await openSettings(page, { status: 500, json: {} })

  await expect(page.getByText('Version unbekannt', { exact: true })).toBeVisible()
  await expect(page.getByRole('alert')).toBeEmpty()
})

// In German the dot separates the thousands. A number field takes it for a decimal point and drops what was typed before it.
test('days with a dot between the thousands are saved as they are meant', { tag: '@F20' }, async ({ page }) => {
  await openSettings(page, { json: { version: null } })
  const saved: Record<string, unknown>[] = []
  await page.route(url => url.pathname === '/api/v1/admin/settings', route => {
    if (route.request().method() === 'GET') return route.fulfill({ json: settings })
    saved.push(route.request().postDataJSON() as Record<string, unknown>)
    return route.fulfill({ json: saved.at(-1) })
  })
  const days = page.getByLabel('Stammgäste inaktiv setzen nach (Tage)')
  await days.fill('')
  await days.pressSequentially('1.095')
  await expect(days).toHaveValue('1.095')
  const history = page.getByLabel('Änderungsprotokoll (Tage)')
  await history.fill('')
  await history.pressSequentially('1.825')
  await page.getByRole('button', { name: 'Speichern' }).click()

  await expect(page.getByText('Einstellungen gespeichert.')).toBeVisible()
  expect(saved).toEqual([{ ...settings, inactivePassengerRetentionDays: 1095, auditLogRetentionDays: 1825 }])
  await expect(days).toHaveValue('1095')
})

test('what could be another number of days is not saved', { tag: '@F20' }, async ({ page }) => {
  await openSettings(page, { json: { version: null } })
  const days = page.getByLabel('Stammgäste inaktiv setzen nach (Tage)')
  for (const text of ['1.09', '30,5', '', '1e3', '3.651']) {
    await days.fill(text)
    await page.getByRole('button', { name: 'Speichern' }).click()
    await expect(page.getByRole('alert')).toHaveText('Stammgäste inaktiv setzen nach (Tage): bitte eine ganze Zahl von 1 bis 3650 eingeben.')
    await expect(days).toBeFocused()
    // What was typed stays, so that it can be corrected.
    await expect(days).toHaveValue(text)
  }
})

test.describe('the history of the mails', { tag: '@F12' }, () => {
  test.use({ timezoneId: 'America/New_York' })

  const mail = {
    id: 'm1', emailType: 'TripDriverAssigned', recipient: 'e***@example.test', subject: 'Fahrt am Montag', status: 'Sent', attempts: 1,
    createdAtUtc: '2027-01-15T23:05:00Z', sentAtUtc: '2027-01-15T23:06:00Z', nextAttemptUtc: null, lastError: null,
  }

  // Collects what the history is asked for.
  async function openMails(page: Page, items: object[]) {
    const asked: URLSearchParams[] = []
    await mockApi(page, { signedIn: true, role: 'admin' })
    await page.route(url => url.pathname.startsWith('/api/v1/admin/') && /\/(settings|templates|dashboard)$/.test(url.pathname), route => {
      const { pathname } = new URL(route.request().url())
      return route.fulfill({
        json: pathname.endsWith('settings') ? settings : pathname.endsWith('templates') ? [] : { pending: 0, processing: 0, sentToday: 1, failed: 0, activeAutomaticEmails: 2 },
      })
    })
    await page.route(url => url.pathname === '/api/v1/admin/email/outbox', route => {
      asked.push(new URL(route.request().url()).searchParams)
      return route.fulfill({ json: { items, page: 1, pageSize: 25, totalCount: items.length } })
    })
    await page.goto('/admin/email')
    await expect(page.getByRole('row')).toHaveCount(items.length + 1)
    return asked
  }

  test('names every kind of mail', async ({ page }) => {
    const asked = await openMails(page, [{ ...mail, emailType: 'TripUpdated' }, { ...mail, id: 'm2', emailType: 'PasswordReset' }, { ...mail, id: 'm3', emailType: 'Test:TripUpdated' }])
    for (const name of ['Fahrt geändert', 'Passwort zurücksetzen', 'Testmail: Fahrt geändert']) {
      await expect(page.getByRole('cell', { name, exact: true })).toBeVisible()
    }

    const kinds = page.getByRole('combobox').filter({ hasText: 'Alle Typen' })
    for (const [label, type] of [['Fahrt geändert', 'TripUpdated'], ['Passwort zurücksetzen', 'PasswordReset']]) {
      await kinds.selectOption({ label })
      await expect.poll(() => asked.at(-1)?.get('type')).toBe(type)
    }
  })

  test('is searched for what it shows', async ({ page }) => {
    await openMails(page, [{ ...mail, emailType: 'Test:TripUpdated' }, { ...mail, id: 'm2', emailType: 'PasswordReset', status: 'Pending' }])
    for (const [text, kind] of [['fahrt geändert', 'Testmail: Fahrt geändert'], ['wartend', 'Passwort zurücksetzen']]) {
      await page.getByPlaceholder('Suche').fill(text)
      await expect(page.getByRole('row')).toHaveCount(2)
      await expect(page.getByRole('row').nth(1).getByRole('cell').first()).toHaveText(kind)
    }

    await page.getByPlaceholder('Suche').fill('testmail')
    await page.getByRole('button', { name: 'Details öffnen' }).click()
    await expect(page.getByText('TypTestmail: Fahrt geändert')).toBeVisible()
  })

  test('counts the mails of today from midnight in Berlin', async ({ page }) => {
    // Shortly after midnight in Berlin, and still the evening before in New York.
    await page.clock.setFixedTime(new Date('2027-01-15T23:30:00Z'))
    await openMails(page, [mail, { ...mail, id: 'm2', sentAtUtc: '2027-01-15T22:50:00Z' }])
    await expect(page.getByRole('article').filter({ hasText: 'Fahrerzuweisung' }).getByText('1 Mail', { exact: true })).toBeVisible()
  })
})
