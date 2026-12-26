import type { Locator, Page } from '@playwright/test'

import { createAccount, uniqueSuffix, waitForMail } from './api'
import { expect, test } from './fixtures'
import { openRideDay, setTime, signIn, tomorrow } from './planner'

// From the question of a guest to the answer in the mailbox. The details of the forms are in mobile.spec.ts.

const button = (scope: Page | Locator, name: string) => scope.getByRole('button', { name, exact: true })
const day = tomorrow.iso.split('-').reverse().join('.')

async function askFor(page: Page, from: string, to: string) {
  await button(page, 'Mietanfrage stellen').click()
  const form = page.getByRole('dialog', { name: 'Mietanfrage stellen' })
  await form.getByLabel('Datum von').fill(tomorrow.iso)
  await setTime(form, 'Uhrzeit von', from)
  await setTime(form, 'Uhrzeit bis', to)
  return form
}

test('a guest rents the bus and gets the answer by mail', { tag: '@F16' }, async ({ page, browser, initiative }) => {
  test.slow()
  const guest = await createAccount('Gast', initiative.id, `Test Gast ${uniqueSuffix()}`)

  await test.step('the guest asks for the bus', async () => {
    await signIn(page, guest)
    await expect(button(page, 'Navigation öffnen')).toBeVisible()
    await page.goto('/mietanfragen')
    const form = await askFor(page, '09:00', '17:00')
    await form.getByLabel('Zweck').fill('Vereinsausflug')
    await form.getByLabel('Personenzahl').fill('6')
    await form.getByLabel('Name oder Verein').fill('Testverein')
    await form.getByLabel('Telefon für Rückfragen').fill('0170 0000009')
    await button(form, 'Anfrage senden').click()
    await expect(page.getByText('Deine Mietanfrage ist eingegangen.')).toBeVisible()
    await expect(page.getByRole('article').filter({ hasText: 'Vereinsausflug' })).toContainText('Offen')
  })

  // The planner sits at another device.
  const planner = await (await browser.newContext()).newPage()

  await test.step('the planner hears of it and accepts for a shorter time', async () => {
    expect(await waitForMail(initiative.disposition.email, 'Mietanfrage')).toContain(day)
    await signIn(planner, initiative.disposition)
    await expect(button(planner, 'Navigation öffnen')).toBeVisible()
    await planner.goto('/mietanfragen')
    const request = planner.getByRole('article').filter({ hasText: 'Testverein' })
    await expect(request).toContainText('0170 0000009')
    await button(request, 'Annehmen').click()

    const dialog = planner.getByRole('dialog', { name: 'Mietanfrage annehmen' })
    await setTime(dialog, 'Uhrzeit von', '10:00')
    await dialog.getByLabel('Nachricht an den Gast').fill('Der Schlüssel liegt im Testbüro.')
    await button(dialog, 'Anfrage annehmen').click()
    await expect(planner.getByText('Die Vermietung steht im Kalender.')).toBeVisible()

    await planner.goto('/dashboard')
    await expect((await openRideDay(planner, tomorrow)).getByRole('article')).toContainText('Testverein')
  })

  await test.step('the guest gets the answer', async () => {
    const mail = await waitForMail(guest.email, 'Der Schlüssel liegt im Testbüro.')
    expect(mail).toContain(day)
    expect(mail).toContain('10:00')
    await page.reload()
    const request = page.getByRole('article').filter({ hasText: 'Vereinsausflug' })
    await expect(request).toContainText('Angenommen')
    await expect(request).toContainText('10:00 bis 17:00 Uhr')
    await expect(request).toContainText('Der Schlüssel liegt im Testbüro.')
  })

  await test.step('the bus is taken for exactly this time', async () => {
    const form = await askFor(page, '16:00', '18:00')
    await expect(form.getByRole('alert')).toContainText('schon belegt')
    await expect(button(form, 'Anfrage senden')).toBeDisabled()
    await setTime(form, 'Uhrzeit von', '17:00')
    await expect(form.getByRole('alert')).toHaveCount(0)
    await expect(button(form, 'Anfrage senden')).toBeEnabled()
  })
})
