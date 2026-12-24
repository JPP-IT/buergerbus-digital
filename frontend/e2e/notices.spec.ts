import { expect, test, type Page } from '@playwright/test'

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

// Opens the dialog of the notice and collects what is saved and every error on the page.
async function editNotice(page: Page) {
  const item = { ...notice, validFromUtc: '2027-02-02T09:15:30.123Z', validUntilUtc: '2027-03-03T22:59:59.999Z' }
  const saved: Record<string, unknown>[] = []
  const errors: string[] = []
  page.on('pageerror', error => errors.push(error.message))
  await mockApi(page, { signedIn: true, role: 'admin' })
  await page.route(url => url.pathname === '/api/v1/admin/initiatives', route => route.fulfill({ json: [] }))
  await page.route(url => url.pathname.startsWith('/api/v1/admin/notifications'), route => {
    if (route.request().method() === 'GET') return route.fulfill({ json: [item] })
    saved.push(route.request().postDataJSON() as Record<string, unknown>)
    return route.fulfill({ json: item })
  })
  await page.goto('/admin/benachrichtigungen')
  await page.getByRole('button', { name: 'Bearbeiten' }).click()
  return { item, saved, errors, save: () => page.getByRole('button', { name: 'Speichern' }).click() }
}

// While the year is being typed, the field has the years 2, 20 and 202. They must not be turned into another year.
for (const [label, field] of [['Gültig ab', 'validFromUtc'], ['Gültig bis', 'validUntilUtc']] as const) {
  test(`the year of "${label}" can be typed`, { tag: '@F08' }, async ({ page }) => {
    const { item, saved, errors, save } = await editNotice(page)
    const input = page.getByLabel(label)
    const before = await input.inputValue()
    await input.focus()
    // Day, month, year.
    await page.keyboard.press('Tab')
    await page.keyboard.press('Tab')
    await page.keyboard.type('2028')
    await expect(input).toHaveValue(before.replace('2027', '2028'))
    if (field === 'validFromUtc') await page.getByLabel('Gültig bis').fill('')
    await save()

    await expect.poll(() => saved).toHaveLength(1)
    expect(saved[0][field]).toBe(field === 'validFromUtc' ? '2028-02-02T09:15:00.000Z' : '2028-03-03T22:59:00.000Z')
    // The other time stays exactly as it was, with its seconds.
    if (field === 'validUntilUtc') expect(saved[0].validFromUtc).toBe(item.validFromUtc)
    expect(errors).toEqual([])
  })
}

// Typing "28" gives the year 28, and the notice would be valid at once.
test('a notice cannot begin in a year of two digits', { tag: '@F08' }, async ({ page }) => {
  const { saved, save } = await editNotice(page)
  const from = page.getByLabel('Gültig ab')
  await from.fill('0028-02-02T10:15')
  await save()
  await expect(from).toHaveJSProperty('validity.rangeUnderflow', true)
  expect(saved).toEqual([])
})

// Without a limit the year takes up to six digits. The time typed right after it would end up in the year.
test('the time can be typed right after the year', { tag: '@F08' }, async ({ page }) => {
  const { saved, save } = await editNotice(page)
  // A time in the morning, so it does not matter whether the field asks for AM and PM. That depends on the system.
  const from = page.getByLabel('Gültig ab')
  await expect(from).toHaveValue('2027-02-02T10:15')
  await from.focus()
  await page.keyboard.press('Tab')
  await page.keyboard.press('Tab')
  await page.keyboard.type('20280820')
  await expect(from).toHaveValue('2028-02-02T08:20')
  await page.getByLabel('Gültig bis').fill('')
  await save()
  await expect.poll(() => saved).toHaveLength(1)
  expect(saved[0].validFromUtc).toBe('2028-02-02T07:20:00.000Z')
})

// Otherwise the notice would never end, without a word about it.
test('an end that is no moment is not left out', { tag: '@F08' }, async ({ page }) => {
  const { saved, save } = await editNotice(page)
  const until = page.getByLabel('Gültig bis')
  await until.fill('20277-03-03T23:59')
  await save()
  await expect(until).toHaveJSProperty('validity.rangeOverflow', true)
  expect(saved).toEqual([])

  // Also in a browser that does not check the limit.
  await page.locator('form').evaluate(form => { (form as HTMLFormElement).noValidate = true })
  await save()
  await expect(page.getByText('Bitte prüfen Sie Titel, Nachricht und Gültigkeitszeitraum.')).toBeVisible()
  expect(saved).toEqual([])
})

// A field that is only half filled has no value, the same as an empty one.
test('an end without a time is not left out', { tag: '@F08' }, async ({ page }) => {
  const { saved, save } = await editNotice(page)
  const until = page.getByLabel('Gültig bis')
  await until.fill('')
  await until.focus()
  // The same in every language of the browser: the first of January.
  await page.keyboard.type('01012030')
  await expect(until).toHaveJSProperty('validity.badInput', true)
  await save()
  await expect(page.getByText('Bitte prüfen Sie Titel, Nachricht und Gültigkeitszeitraum.')).toBeVisible()
  expect(saved).toEqual([])
})

// The clocks go back at three. The notice begins with the first 02:30 of that night, not with the second one.
test('a new notice left at its time is valid at once, also in the hour that comes twice', { tag: '@F08' }, async ({ page }) => {
  await page.clock.setFixedTime(new Date('2027-10-31T00:30:20Z'))
  const { saved } = await editNotice(page)
  await page.getByRole('button', { name: 'Dialog schließen' }).click()
  await page.getByRole('button', { name: 'Neue Mitteilung' }).click()
  await expect(page.getByLabel('Gültig ab')).toHaveValue('2027-10-31T02:30')
  await page.getByLabel('Titel').fill('Fahrzeug ausgefallen')
  await page.getByLabel('Nachricht').fill('Heute fährt kein Bus.')
  await page.getByRole('button', { name: 'Mitteilung erstellen' }).click()

  await expect.poll(() => saved).toHaveLength(1)
  expect(saved[0]).toMatchObject({ validFromUtc: '2027-10-31T00:30:20.000Z', validUntilUtc: null })
})
