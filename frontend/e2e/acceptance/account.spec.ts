import type { Browser, Locator, Page } from '@playwright/test'

import { mailPageUrl, waitForMail, type Account } from './api'
import { frontendUrl } from './environment'
import { expect, test } from './fixtures'
import { openMenu, signIn, signOut } from './planner'

// What happens to an account later on: a forgotten password, a new one, another role. The way from the invitation to
// the first login is scenario 1.

const button = (scope: Page | Locator, name: string) => scope.getByRole('button', { name, exact: true })
const menuButton = (page: Page) => button(page, 'Navigation öffnen')

async function openDevice(browser: Browser, account: Account) {
  const page = await (await browser.newContext()).newPage()
  await signIn(page, account)
  await expect(menuButton(page)).toBeVisible()
  return page
}

// The login ended somewhere else. Whoever goes on working is told so and gets the login form.
async function expectSignedOut(page: Page) {
  await openMenu(page)
  await button(page, 'Fahrzeuginfos').click()
  await expect(page.getByRole('alert')).toHaveText('Deine Sitzung ist abgelaufen. Bitte melde dich erneut an.')
  await expect(page.getByRole('heading', { name: 'Login' })).toBeVisible()
}

test('a new password ends every other login', { tag: '@F01' }, async ({ page, browser, initiative }) => {
  test.slow()
  const { fahrer } = initiative
  const afterReset = { ...fahrer, password: 'Zweites-Testwort-2' }
  const afterChange = { ...fahrer, password: 'Drittes-Testwort-3' }
  const lostPhone = await openDevice(browser, fahrer)

  const link = await test.step('whoever forgot the password gets a link by mail', async () => {
    await page.goto('/')
    await page.getByRole('link', { name: 'Passwort vergessen' }).click()
    // The login form has a field of the same name.
    await expect(page.getByRole('heading', { name: 'Passwort vergessen' })).toBeVisible()
    await page.getByLabel('E-Mail-Adresse').fill(fahrer.email)
    await button(page, 'Link anfordern').click()
    await expect(page.getByText('Falls ein Konto mit dieser E-Mail existiert')).toBeVisible()
    await waitForMail(fahrer.email, '/reset-password#token=')
    await page.goto(mailPageUrl(fahrer.email))
    const href = await page.getByRole('link').first().getAttribute('href')
    expect(href).toContain(`${frontendUrl}/reset-password#token=`)
    return href!
  })

  await test.step('only the new password counts', async () => {
    await page.goto(link)
    await page.getByLabel('Neues Passwort', { exact: true }).fill(afterReset.password)
    await page.getByLabel('Passwort wiederholen', { exact: true }).fill(afterReset.password)
    await button(page, 'Passwort speichern').click()
    await expect(page.getByText('Passwort wurde erfolgreich zurückgesetzt.')).toBeVisible()
    await expect(page.getByRole('heading', { name: 'Login' })).toBeVisible()
    await signIn(page, fahrer)
    await expect(page.getByRole('alert')).toHaveText('Anmeldung nicht möglich. Bitte prüfe E-Mail-Adresse und Passwort.')
    await signIn(page, afterReset)
    await expect(menuButton(page)).toBeVisible()
    await expectSignedOut(lostPhone)
  })

  await test.step('changed in the profile, only this device stays signed in', async () => {
    const tablet = await openDevice(browser, afterReset)
    await page.goto('/profil')
    await page.getByLabel('Aktuelles Passwort').fill(afterReset.password)
    await page.getByLabel('Neues Passwort', { exact: true }).fill(afterChange.password)
    await page.getByLabel('Neues Passwort bestätigen').fill(afterChange.password)
    await button(page, 'Passwort ändern').click()
    await expect(page.getByText('Passwort wurde erfolgreich geändert.')).toBeVisible()
    await expectSignedOut(tablet)
    await page.goto('/fahrzeuginfos')
    await expect(page.getByText(initiative.bus.kennzeichen).filter({ visible: true }).first()).toBeVisible()
    await signOut(page)
    await signIn(page, afterChange)
    await expect(menuButton(page)).toBeVisible()
  })
})

test('another role counts at once', { tag: '@F14' }, async ({ page, browser, initiative }) => {
  test.slow()
  const { fahrer } = initiative
  const phone = await openDevice(browser, fahrer)
  // A card on the phone, a row at the screen.
  const entry = page.getByRole('article').or(page.getByRole('row')).filter({ hasText: fahrer.email })
  const role = (name: string) => entry.getByRole('button', { name: new RegExp(`^${name}`) })

  // Saved is what the list shows after loading it again.
  async function setPlannerRole(isPlanner: boolean) {
    await role('Disponent').click()
    await expect(role('Disponent')).toBeEnabled()
    await page.reload()
    await expect(role('Disponent')).toHaveAttribute('aria-pressed', String(isPlanner))
    await expect(role('Fahrer')).toHaveAttribute('aria-pressed', 'true')
  }

  // What only planners have: the passengers in the menu, their page and the button for a new ride.
  async function expectPlanner(isPlanner: boolean) {
    await openMenu(phone)
    await expect(button(phone, 'Fahrzeuginfos')).toBeVisible()
    await expect(button(phone, 'Fahrgastinfos')).toHaveCount(isPlanner ? 1 : 0)
    await button(phone, 'Navigation schließen').click()
    await expect(button(phone, 'Fahrt')).toHaveCount(isPlanner ? 1 : 0)
    await phone.goto('/fahrgastinfos')
    await expect(menuButton(phone)).toBeVisible()
    await expect(phone).toHaveURL(isPlanner ? /\/fahrgastinfos$/ : /\/dashboard$/)
  }

  await test.step('a driver does not plan', async () => {
    await expectPlanner(false)
  })

  await test.step('the disposition makes the driver a planner too', async () => {
    await signIn(page, initiative.disposition)
    await openMenu(page)
    await button(page, 'Rollenverteilung').click()
    await expect(role('Admin')).toBeDisabled()
    await setPlannerRole(true)
    await expectSignedOut(phone)
    await signIn(phone, fahrer)
    await expectPlanner(true)
  })

  await test.step('and takes it back', async () => {
    await setPlannerRole(false)
    await expectSignedOut(phone)
    await signIn(phone, fahrer)
    await expectPlanner(false)
  })
})
