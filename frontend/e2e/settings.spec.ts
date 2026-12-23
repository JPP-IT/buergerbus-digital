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
