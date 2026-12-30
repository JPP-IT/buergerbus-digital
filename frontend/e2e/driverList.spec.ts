import { expect, test } from '@playwright/test'

import { dayFromToday, mockApi, type MockApi } from './mockApi'

// F04: the list of the drivers, for the disposition.

let api: MockApi

test.afterEach(() => {
  expect(api.unhandled, 'every request of the page is answered by the mock').toEqual([])
})

// Refused means that somebody else was faster. The dialog loads its list again, and so does the one behind it.
for (const action of ['entered', 'deleted'] as const) {
  test(`the list knows what somebody else has done when an absence cannot be ${action}`, { tag: '@F04' }, async ({ page }) => {
    const day = dayFromToday(3)
    const entry = { id: 1, fahrerId: 7, von: `${day}T00:00:00`, bis: `${dayFromToday(4)}T00:00:00`, art: 'Fortbildung' }
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    if (action === 'deleted') api.absences = [entry]
    await page.goto('/fahrerinfos')
    await page.getByRole('checkbox', { name: 'Erika Beispiel auswählen' }).check()
    await page.getByRole('button', { name: 'Abwesenheiten', exact: true }).click()
    const dialog = page.getByRole('dialog', { name: 'Abwesenheiten von Erika Beispiel' })
    const inList = page.getByRole('article').filter({ hasText: 'Erika Beispiel' })

    if (action === 'entered') {
      await dialog.getByRole('button', { name: 'Abwesenheit eintragen' }).click()
      await dialog.getByLabel('Art').selectOption('Krank')
      await dialog.getByLabel('Datum von').fill(day)
      api.absences = [entry]
      await dialog.getByRole('button', { name: 'Abwesenheit speichern' }).click()
    } else {
      await expect(dialog.getByRole('listitem')).toContainText('Fortbildung')
      api.absences = []
      await dialog.getByRole('button', { name: /^Löschen/ }).click()
      await page.getByRole('dialog', { name: 'Abwesenheit löschen?' }).getByRole('button', { name: 'Löschen' }).click()
    }
    await expect(dialog.getByRole('alert')).toBeVisible()
    await dialog.getByRole('button', { name: 'Dialog schließen' }).click()

    await expect(dialog).toHaveCount(0)
    if (action === 'entered') await expect(inList).toContainText('Fortbildung')
    else await expect(inList).not.toContainText('Fortbildung')
  })
}

test('the card of a driver only names what the server knows', { tag: '@F04' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true, role: 'disponent' })
  await page.goto('/fahrerinfos')

  await expect(page.getByRole('article').getByRole('term')).toHaveText(['Telefon', 'Fahrer seit', 'Dienstzeiten', 'Bemerkung', 'Abwesenheit'])
})
