import { expect, test, type Route } from '@playwright/test'

import { driver, mockApi, type MockApi } from './mockApi'

// F01: what the login does while the server is away, and after a new password.

let api: MockApi

test.afterEach(() => {
  expect(api.unhandled, 'every request of the page is answered by the mock').toEqual([])
})

const outages: { what: string; answer: (route: Route) => Promise<void>; message: string }[] = [
  { what: 'without a connection', answer: route => route.abort(), message: 'Keine Verbindung zum Server. Bitte prüfe die Internetverbindung und versuche es noch einmal.' },
  { what: 'while the server restarts', answer: route => route.fulfill({ status: 503 }), message: 'Die Anmeldung konnte nicht geprüft werden. Bitte versuche es in ein paar Minuten noch einmal.' },
]

for (const { what, answer, message } of outages) {
  test(`loading the page ${what} says so, and the login still counts afterwards`, { tag: '@F01' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true })
    let isAway = true
    await page.route(url => url.pathname === '/api/v1/auth/refresh', route => isAway ? answer(route) : route.fallback())
    await page.goto('/profil')
    await expect(page.getByRole('alert')).toHaveText(message)

    isAway = false
    await page.reload()
    await expect(page).toHaveURL(/\/dashboard$/)
  })
}

test('who is not signed in is only asked for the password', { tag: '@F01' }, async ({ page }) => {
  api = await mockApi(page)
  await page.goto('/profil')
  await expect(page.getByRole('button', { name: 'Login', exact: true })).toBeVisible()
  await expect(page.getByRole('alert')).toHaveCount(0)
})

test('changing the password keeps the person signed in', { tag: '@F01' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true })
  const tokens: (string | undefined)[] = []
  await page.route(url => url.pathname === '/api/v1/auth/change-password', route =>
    route.fulfill({ json: { message: 'Passwort wurde erfolgreich geändert.', newToken: 'next-token' } }))
  await page.route(url => url.pathname === `/api/v1/users/${driver.id}`, route => {
    tokens.push(route.request().headers().authorization)
    return route.fallback()
  })
  await page.goto('/profil')
  for (const [field, value] of [['Aktuelles Passwort', 'Altes Testwort 1'], ['Neues Passwort', 'Neues Testwort 2'], ['Neues Passwort bestätigen', 'Neues Testwort 2']])
    await page.getByLabel(field, { exact: true }).fill(value)
  await page.getByRole('button', { name: 'Passwort ändern' }).click()
  await expect(page.getByText('Passwort wurde erfolgreich geändert.')).toBeVisible()

  // The token from before has just ended.
  await page.getByRole('button', { name: 'Speichern', exact: true }).click()
  await expect.poll(() => tokens).toEqual(['Bearer next-token'])
})
