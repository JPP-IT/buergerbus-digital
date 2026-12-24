import { expect, test } from '@playwright/test'

import { mockApi } from './mockApi'

// F08: the period of a notice is meant on the clock in Berlin, also on a device somewhere else.
test.use({ timezoneId: 'America/New_York' })

const notice = {
  id: '11111111-1111-4111-8111-111111111111', title: 'Testhinweis', message: 'Nur ein Test.', audience: 'All', initiativeId: null,
  initiativeName: null, priority: 'Info', validFromUtc: '2027-07-01T08:00:00Z', validUntilUtc: '2027-12-01T17:30:00Z', isActive: true,
  createdAtUtc: '2027-06-30T08:00:00Z', updatedAtUtc: null,
}

test('a notice keeps its period when it is saved unchanged', { tag: '@F08' }, async ({ page }) => {
  await mockApi(page, { signedIn: true, role: 'admin' })
  const saved: Record<string, unknown>[] = []
  await page.route(url => url.pathname === '/api/v1/admin/initiatives', route => route.fulfill({ json: [] }))
  await page.route(url => url.pathname.startsWith('/api/v1/admin/notifications'), route => {
    if (route.request().method() === 'PUT') {
      saved.push(route.request().postDataJSON() as Record<string, unknown>)
      Object.assign(notice, saved.at(-1))
      return route.fulfill({ json: notice })
    }
    return route.fulfill({ json: [notice] })
  })
  const from = page.getByLabel('Gültig ab')
  const until = page.getByLabel('Gültig bis')
  const save = async () => {
    await page.getByRole('button', { name: 'Speichern' }).click()
    await expect(from).toBeHidden()
  }

  await page.goto('/admin/benachrichtigungen')
  await expect(page.getByText('1.7.2027, 10:00:00')).toBeVisible()
  await expect(page.getByText('bis 1.12.2027, 18:30:00')).toBeVisible()

  await page.getByRole('button', { name: 'Bearbeiten' }).click()
  await expect(from).toHaveValue('2027-07-01T10:00')
  await expect(until).toHaveValue('2027-12-01T18:30')
  await save()
  expect(saved.at(-1)).toMatchObject({ validFromUtc: '2027-07-01T08:00:00.000Z', validUntilUtc: '2027-12-01T17:30:00.000Z' })

  await page.getByRole('button', { name: 'Bearbeiten' }).click()
  await from.fill('2027-07-01T09:15')
  await until.fill('')
  await save()
  expect(saved.at(-1)).toMatchObject({ validFromUtc: '2027-07-01T07:15:00.000Z', validUntilUtc: null })

  await page.getByRole('button', { name: 'Bearbeiten' }).click()
  await from.fill('')
  await page.getByRole('button', { name: 'Speichern' }).click()
  await expect(page.getByText('Bitte prüfen Sie Titel, Nachricht und Gültigkeitszeitraum.')).toBeVisible()
  expect(saved).toHaveLength(2)
})
