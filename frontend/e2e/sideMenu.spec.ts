import { expect, test, type Page } from '@playwright/test'

import { mockApi, type MockApi } from './mockApi'

// F20: the side menu covers the page like a dialog, so it takes the keyboard like one.

let api: MockApi

test.afterEach(() => {
  expect(api.unhandled, 'every request of the page is answered by the mock').toEqual([])
})

const opener = (page: Page) => page.getByRole('button', { name: 'Navigation öffnen' })
const sideMenu = (page: Page) => page.getByRole('dialog', { name: 'Navigation' })

async function openMenu(page: Page, role: 'disponent' | 'gast' = 'disponent') {
  api = await mockApi(page, { signedIn: true, role })
  await page.goto('/dashboard')
  await opener(page).click()
  await expect(page.getByRole('button', { name: 'Navigation schließen' })).toBeVisible()
}

test('the side menu keeps the focus and gives it back', { tag: '@F20' }, async ({ page }) => {
  await openMenu(page)
  await expect(sideMenu(page).getByRole('button', { name: 'Navigation schließen' })).toBeFocused()

  // From the first control back to the last one, and on from there to the first one again.
  await page.keyboard.press('Shift+Tab')
  await expect(sideMenu(page).locator(':focus')).toHaveCount(1)
  await page.keyboard.press('Tab')
  await expect(sideMenu(page).getByRole('button', { name: 'Navigation schließen' })).toBeFocused()

  await page.keyboard.press('Escape')
  await expect(sideMenu(page)).toHaveCount(0)
  await expect(opener(page)).toBeFocused()
})

test('the side menu names the current page', { tag: '@F20' }, async ({ page }) => {
  await openMenu(page)
  await expect(sideMenu(page).locator('[aria-current="page"]')).toHaveText('Dashboard')

  await sideMenu(page).getByRole('button', { name: 'Fahrgastinfos' }).click()
  // The page before stays until the next one is loaded.
  await expect(page.getByRole('heading', { name: 'Fahrgastinfos' })).toBeVisible()
  await opener(page).click()
  await expect(sideMenu(page).locator('[aria-current="page"]')).toHaveText('Fahrgastinfos')
})

test('a guest has no button for a profile that is not there', { tag: '@F20' }, async ({ page }) => {
  await openMenu(page, 'gast')
  await page.keyboard.press('Escape')
  for (const path of ['/dashboard', '/mietanfragen']) {
    await page.goto(path)
    await expect(page.getByText('Erika Beispiel').first()).toBeVisible()
    await expect(page.getByRole('button', { name: /Profil/ })).toHaveCount(0)
  }
})
