import { expect, test, type Page } from '@playwright/test'

import { mockApi, type MockApi } from './mockApi'

// F12: the administration sees what became of each mail, and why one has failed.

let api: MockApi

test.afterEach(() => {
  expect(api.unhandled, 'every request of the page is answered by the mock').toEqual([])
})

const settings = {
  temporaryParticipantRetentionDays: 30, inactivePassengerRetentionDays: 365, enableDriverAssignmentEmails: true,
  enableSelfRegistrationEmails: true, defaultRideDurationMinutes: 60, showDashboardNotifications: true,
  maxEmailAttempts: 5, emailHistoryRetentionDays: 90, maxEmailsPerMinute: 30, enableEmailHistoryCleanup: true,
  auditLogRetentionDays: 365, notificationRetentionDays: 90, updatedAtUtc: '2026-12-01T00:00:00Z',
}

const unclear = 'Unklar, ob die E-Mail angekommen ist: Der Versand wurde unterbrochen.'
const refused = 'SMTP-Versand fehlgeschlagen.'

const mails = [
  { subject: 'Rundmail unklar', status: 'Failed', attempts: 1, lastError: unclear },
  { subject: 'Rundmail abgelehnt', status: 'Failed', attempts: 5, lastError: refused },
  { subject: 'Rundmail angekommen', status: 'Sent', attempts: 0, lastError: null },
  // Is tried again by itself.
  { subject: 'Rundmail wartet', status: 'Pending', attempts: 1, lastError: refused },
].map((mail, index) => ({
  ...mail, id: `00000000-0000-0000-0000-00000000000${index + 1}`, emailType: 'GeneralInfo', recipient: 'e***@example.invalid',
  createdAtUtc: '2026-12-01T08:00:00Z', sentAtUtc: mail.status === 'Sent' ? '2026-12-01T08:01:00Z' : null, nextAttemptUtc: '2026-12-01T08:05:00Z',
}))

async function openMails(page: Page) {
  api = await mockApi(page, { signedIn: true, role: 'admin' })
  const answers: Record<string, unknown> = {
    dashboard: { pending: 1, processing: 0, sentToday: 1, failed: 2, activeAutomaticEmails: 2 },
    outbox: { items: mails, page: 1, pageSize: 25, totalCount: mails.length },
    templates: [],
  }
  await page.route(url => url.pathname === '/api/v1/admin/settings', route => route.fulfill({ json: settings }))
  await page.route(url => /^\/api\/v1\/admin\/email\/(dashboard|outbox|templates)$/.test(url.pathname),
    route => route.fulfill({ json: answers[new URL(route.request().url()).pathname.split('/').at(-1)!] }))
  await page.goto('/admin/email')
  await expect(page.getByText('4 Einträge', { exact: true })).toBeVisible()
}

const row = (page: Page, subject: string) => page.getByRole('row').filter({ hasText: subject })
const status = (page: Page, subject: string) => row(page, subject).getByRole('cell').nth(3)

test('a failed mail says why, so that nobody sends it twice without knowing', { tag: '@F12' }, async ({ page }) => {
  await openMails(page)

  await expect(row(page, 'Rundmail unklar').getByRole('button', { name: 'Erneut senden' })).toBeVisible()
  const reason = status(page, 'Rundmail unklar').getByText(unclear, { exact: true })
  await expect(reason).toBeVisible()
  // It wraps, so that a phone shows all of it at once.
  await reason.scrollIntoViewIfNeeded()
  await expect(reason).toBeInViewport({ ratio: 1 })
  await expect(status(page, 'Rundmail abgelehnt').getByText(refused, { exact: true })).toBeVisible()
  await expect(page.getByText('Bei 2 E-Mails ist der Versand gescheitert oder unklar. Der Grund steht in der Liste.', { exact: true })).toBeVisible()
})

test('a mail that was sent or is still waiting shows no reason', { tag: '@F12' }, async ({ page }) => {
  await openMails(page)

  await expect(status(page, 'Rundmail angekommen')).toHaveText('Gesendet')
  await expect(status(page, 'Rundmail wartet')).toHaveText('Wartend')
})

test('on a phone only the list scrolls sideways and not the page', { tag: '@F12' }, async ({ page }) => {
  await openMails(page)

  // The card around the list cuts off what the list itself does not scroll.
  await expect(page.getByRole('table').locator('..')).toHaveCSS('overflow-x', 'auto')
  expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBe(0)
})
