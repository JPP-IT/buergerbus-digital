import { expect, test, type Page } from '@playwright/test'

import { expectMobileLayout } from './layout'
import { driver, mockApi, password, type MockApi } from './mockApi'

// F12: everybody chooses in the profile which mails they get.

let api: MockApi

test.afterEach(() => {
  expect(api.unhandled, 'every request of the page is answered by the mock').toEqual([])
})

const mail = (page: Page, name: string) => page.getByRole('checkbox', { name, exact: true })

test('the selection stays after signing in again', { tag: '@F12' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true })
  await page.goto('/profil')
  for (const name of ['Neue Fahrten', 'Eigene Anmeldungen', 'Änderungen', 'Kurzfristige Änderungen', 'Absagen']) {
    await expect(mail(page, name)).toBeChecked()
  }
  await expect(mail(page, 'Fahrer gesucht')).toHaveCount(0)

  // The answer stands at the mail: the end of the list can be out of sight.
  await mail(page, 'Eigene Anmeldungen').click()
  const row = page.getByRole('listitem').filter({ has: mail(page, 'Eigene Anmeldungen') })
  await expect(row.getByRole('status')).toHaveText('Gespeichert')
  await expect(row.getByRole('status')).toBeInViewport()
  await expect(page.getByText('Gespeichert', { exact: true })).toHaveCount(1)
  await expectMobileLayout(page)

  await page.getByRole('button', { name: 'Navigation öffnen' }).click()
  await page.getByRole('button', { name: 'Abmelden' }).click()
  await page.getByLabel('E-Mail-Adresse').fill(driver.email)
  await page.getByLabel('Passwort', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Login', exact: true }).click()
  await expect(page).toHaveURL(/\/dashboard$/)
  await page.goto('/profil')

  await expect(mail(page, 'Eigene Anmeldungen')).not.toBeChecked()
  await expect(mail(page, 'Absagen')).toBeChecked()
})

test('a choice that could not be saved is taken back', { tag: '@F12' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true, role: 'disponent' })
  await page.route(url => url.pathname === '/api/v1/users/me/mail-settings', route =>
    route.request().postData()?.includes('FahrerGesucht') ? route.fulfill({ status: 500, json: {} }) : route.fallback())
  await page.goto('/profil')

  // The next mail can be saved. That does not hide the failure.
  await mail(page, 'Fahrer gesucht').click()
  await mail(page, 'Neue Mietanfragen').click()

  await expect(page.getByText('Gespeichert', { exact: true })).toBeVisible()
  await expect(mail(page, 'Neue Mietanfragen')).not.toBeChecked()
  // Said with the name of the mail, because the focus can be at another one by now.
  const failure = 'Fahrer gesucht: Die Auswahl konnte nicht gespeichert werden.'
  await expect(page.getByRole('alert').filter({ hasText: failure })).toBeInViewport()
  await expect(mail(page, 'Fahrer gesucht')).toHaveAccessibleDescription(new RegExp(failure))
  await expect(mail(page, 'Fahrer gesucht')).toBeChecked()
  await expectMobileLayout(page)
})

// The first answer is slow. The second click must not overtake it.
test('of two quick clicks the last one counts', { tag: '@F12' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true })
  const saved: boolean[] = []
  let started = 0
  await page.route(url => url.pathname === '/api/v1/users/me/mail-settings', async route => {
    if (route.request().method() !== 'PUT') return route.fallback()
    const { arten } = route.request().postDataJSON() as { arten: Record<string, boolean> }
    if (started++ === 0) await new Promise(resolve => setTimeout(resolve, 400))
    saved.push(arten.Absagen)
    return route.fallback()
  })
  await page.goto('/profil')

  await mail(page, 'Absagen').click()
  await mail(page, 'Absagen').click()

  await expect.poll(() => saved).toEqual([false, true])
  await expect(mail(page, 'Absagen')).toBeChecked()
})

// Off on the server, clicked on and off again, and nothing could be saved: the box has to be off.
test('after several failures the box shows what the server has', { tag: '@F12' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true })
  let isDown = false
  let refused = 0
  await page.route(url => url.pathname === '/api/v1/users/me/mail-settings', async route => {
    if (!isDown || route.request().method() !== 'PUT') return route.fallback()
    await new Promise(resolve => setTimeout(resolve, 200))
    refused += 1
    return route.fulfill({ status: 500, json: {} })
  })
  await page.goto('/profil')
  await mail(page, 'Absagen').click()
  await expect(page.getByText('Gespeichert', { exact: true })).toBeVisible()

  isDown = true
  await mail(page, 'Absagen').click()
  await mail(page, 'Absagen').click()

  // Off is what the last click wanted, so nothing is left to do.
  await expect(page.getByText('Gespeichert', { exact: true })).toBeVisible()
  await expect(page.getByRole('alert')).toHaveCount(0)
  expect(refused).toBe(2)
  await expect(mail(page, 'Absagen')).not.toBeChecked()
})

// The first request hangs while somebody else signs in. The second one must not change their selection.
test('a waiting choice is not saved for somebody else', { tag: '@F12' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true })
  await page.addInitScript(id => localStorage.setItem('bb:account', id), String(driver.id))
  const next = { ...driver, id: driver.id + 1, email: 'naechste@example.invalid' }
  await page.route(url => url.pathname === '/api/v1/auth/login', route =>
    route.fulfill({ json: { success: true, message: '', user: next, token: 'next-token' } }))
  let release = () => {}
  const isReleased = new Promise<void>(resolve => { release = resolve })
  const saved: string[] = []
  await page.route(url => url.pathname === '/api/v1/users/me/mail-settings', async route => {
    if (route.request().method() !== 'PUT') return route.fallback()
    saved.push(route.request().postData() ?? '')
    await isReleased
    return route.fallback()
  })
  await page.goto('/profil')
  await mail(page, 'Änderungen').click()
  await mail(page, 'Absagen').click()
  await expect.poll(() => saved.length).toBe(1)

  await page.getByRole('button', { name: 'Navigation öffnen' }).click()
  await page.getByRole('button', { name: 'Abmelden' }).click()
  await page.getByLabel('E-Mail-Adresse').fill(next.email)
  await page.getByLabel('Passwort', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Login', exact: true }).click()
  await expect(page).toHaveURL(/\/dashboard$/)
  const answered = page.waitForResponse(response => response.url().endsWith('/users/me/mail-settings'))
  release()
  await answered
  await page.waitForTimeout(500)

  expect(saved).toEqual(['{"arten":{"Aenderungen":false}}'])
})

// A time waits a moment for the next step. Somebody else can sign in meanwhile.
test('a waiting time is not saved for somebody else', { tag: '@F12' }, async ({ page }) => {
  await page.clock.install()
  api = await mockApi(page, { signedIn: true })
  await page.addInitScript(id => localStorage.setItem('bb:account', id), String(driver.id))
  const next = { ...driver, id: driver.id + 1, email: 'naechste@example.invalid' }
  await page.route(url => url.pathname === '/api/v1/auth/login', route =>
    route.fulfill({ json: { success: true, message: '', user: next, token: 'next-token' } }))
  let release = () => {}
  const isReleased = new Promise<void>(resolve => { release = resolve })
  const saved: string[] = []
  await page.route(url => url.pathname === '/api/v1/users/me/mail-settings', async route => {
    if (route.request().method() !== 'PUT') return route.fallback()
    saved.push(route.request().postData() ?? '')
    await isReleased
    return route.fallback()
  })
  await page.goto('/profil')
  await mail(page, 'Änderungen').click()
  await mail(page, 'Tagesübersicht').click()
  await expect.poll(() => saved.length).toBe(1)
  await page.getByRole('button', { name: 'Navigation öffnen' }).click()
  await page.getByRole('button', { name: 'Abmelden' }).click()
  await page.getByLabel('E-Mail-Adresse').fill(next.email)
  await page.getByLabel('Passwort', { exact: true }).fill(password)

  await page.clock.pauseAt(new Date(Date.now() + 60_000))
  const answered = page.waitForResponse(response => response.url().endsWith('/users/me/mail-settings'))
  release()
  await (await answered).finished()
  await page.getByRole('button', { name: 'Login', exact: true }).click()
  await expect(page).toHaveURL(/\/dashboard$/)
  await page.clock.runFor(1000)
  await page.clock.resume()
  await page.waitForTimeout(500)

  expect(saved).toEqual(['{"arten":{"Aenderungen":false}}'])
})

// The choice has arrived, only the answer has not. Whoever was told to try again would switch the mail on again.
test('after a lost answer the box shows what the server has', { tag: '@F12' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true })
  let hasArrived = false
  await page.route(url => url.pathname === '/api/v1/users/me/mail-settings', route => {
    if (route.request().method() !== 'PUT') {
      return hasArrived ? route.fulfill({ json: { arten: [{ art: 'Absagen', ausgewaehlt: false }] } }) : route.fallback()
    }
    hasArrived = true
    return route.abort('connectionreset')
  })
  await page.goto('/profil')

  await mail(page, 'Absagen').click()

  await expect(page.getByRole('listitem').filter({ has: mail(page, 'Absagen') }).getByRole('status')).toHaveText('Gespeichert')
  await expect(page.getByRole('alert')).toHaveCount(0)
  await expect(mail(page, 'Absagen')).not.toBeChecked()
})

test('whoever comes back sees what was still being saved', { tag: '@F12' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true })
  await page.route(url => url.pathname === '/api/v1/users/me/mail-settings', async route => {
    if (route.request().method() === 'PUT') await new Promise(resolve => setTimeout(resolve, 1500))
    return route.fallback()
  })
  await page.goto('/dashboard')
  await page.getByRole('button', { name: /^Profil / }).click()
  await mail(page, 'Absagen').click()

  // Within the application, without loading it again.
  await page.goBack()
  await expect(page).toHaveURL(/\/dashboard$/)
  await page.goForward()

  await expect(mail(page, 'Absagen')).not.toBeChecked()
})

test('the daily overview is off until somebody chooses a time', { tag: '@F12' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true })
  const hour = page.getByLabel('Uhrzeit der Tagesübersicht: Stunde')
  const minute = page.getByLabel('Uhrzeit der Tagesübersicht: Minute')
  await page.goto('/profil')
  await expect(mail(page, 'Tagesübersicht')).not.toBeChecked()
  await expect(hour).toBeDisabled()

  await mail(page, 'Tagesübersicht').click()
  await expect(hour).toHaveValue('07')
  await expect(minute).toHaveValue('00')
  await hour.selectOption('18')
  await minute.selectOption('30')
  // There is no overview without a time.
  await hour.selectOption('')
  await expect(hour).toHaveValue('18')
  await expect(page.getByRole('listitem').filter({ has: mail(page, 'Tagesübersicht') }).getByRole('status')).toHaveText('Gespeichert')
  await expectMobileLayout(page)

  await page.reload()
  await expect(hour).toHaveValue('18')
  await expect(minute).toHaveValue('30')
  await expect(mail(page, 'Absagen')).toBeChecked()

  await mail(page, 'Tagesübersicht').click()
  await expect(hour).toBeDisabled()
  await expect(minute).toBeDisabled()
  await expect(page.getByText('Gespeichert', { exact: true })).toBeVisible()
  await page.reload()
  await expect(mail(page, 'Tagesübersicht')).not.toBeChecked()
})

// At the end of the page. If the time disappeared, the page would move and the second tap would hit the mail above.
test('a double tap on the daily overview changes nothing else', { tag: '@F12' }, async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 740 })
  api = await mockApi(page, { signedIn: true })
  await page.goto('/profil')
  await mail(page, 'Tagesübersicht').click()
  await page.getByLabel('Uhrzeit der Tagesübersicht: Stunde').selectOption('18')
  await expect(page.getByText('Gespeichert', { exact: true })).toBeVisible()
  await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight))
  const box = (await mail(page, 'Tagesübersicht').boundingBox())!
  const [x, y] = [box.x + box.width / 2, box.y + box.height / 2]

  await page.mouse.click(x, y)
  await expect(mail(page, 'Tagesübersicht')).not.toBeChecked()
  await page.mouse.click(x, y)

  await expect(mail(page, 'Tagesübersicht')).toBeChecked()
  await expect(mail(page, 'Absagen')).toBeChecked()
  // With the time from before, not the first one again.
  await expect(page.getByLabel('Uhrzeit der Tagesübersicht: Stunde')).toHaveValue('18')
  await expect(page.getByText('Gespeichert', { exact: true })).toBeVisible()
  await page.reload()
  await expect(page.getByLabel('Uhrzeit der Tagesübersicht: Stunde')).toHaveValue('18')
  await expect(mail(page, 'Absagen')).toBeChecked()
})

// The same with the message about a failure, which goes away with the first tap.
test('a double tap after a failure changes nothing else', { tag: '@F12' }, async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 740 })
  api = await mockApi(page, { signedIn: true })
  let isDown = true
  await page.route(url => url.pathname === '/api/v1/users/me/mail-settings', route =>
    isDown && route.request().method() === 'PUT' ? route.fulfill({ status: 500, json: {} }) : route.fallback())
  await page.goto('/profil')
  await mail(page, 'Tagesübersicht').click()
  await expect(page.getByRole('alert')).toBeVisible()
  isDown = false
  await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight))
  const box = (await mail(page, 'Tagesübersicht').boundingBox())!
  const [x, y] = [box.x + box.width / 2, box.y + box.height / 2]

  await page.mouse.click(x, y)
  await expect(page.getByRole('alert')).toHaveCount(0)
  await page.mouse.click(x, y)

  await expect(mail(page, 'Tagesübersicht')).not.toBeChecked()
  await expect(page.getByRole('listitem').filter({ has: mail(page, 'Tagesübersicht') }).getByRole('status')).toHaveText('Gespeichert')
  await page.reload()
  await expect(mail(page, 'Tagesübersicht')).not.toBeChecked()
  await expect(mail(page, 'Absagen')).toBeChecked()
})

// "Gespeichert" has a line of its own on a very narrow phone. It stands at another mail or the same one, and goes away with the tap.
for (const [name, edge] of [['Kurzfristige Änderungen', 'upper'], ['Absagen', 'lower']]) {
  test(`a double tap on the ${edge} edge of "${name}" changes nothing else`, { tag: '@F12' }, async ({ page }) => {
    await page.setViewportSize({ width: 320, height: 740 })
    api = await mockApi(page, { signedIn: true })
    let answer = Promise.resolve()
    await page.route(url => url.pathname === '/api/v1/users/me/mail-settings', async route => {
      if (route.request().method() === 'PUT') await answer
      return route.fallback()
    })
    await page.goto('/profil')
    await mail(page, 'Kurzfristige Änderungen').click()
    const saved = page.getByText('Gespeichert', { exact: true })
    await expect(saved).toBeVisible()
    const label = page.getByText('Kurzfristige Änderungen', { exact: true })
    expect((await saved.boundingBox())!.y).toBeGreaterThan((await label.boundingBox())!.y + 10)
    await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight))
    const chosen = () => page.getByRole('checkbox').evaluateAll(boxes => boxes.map(box => (box as HTMLInputElement).checked))
    const before = await chosen()
    const row = (await page.locator('label').filter({ has: mail(page, name) }).boundingBox())!
    const [x, y] = [row.x + row.width / 2, edge === 'upper' ? row.y + 6 : row.y + row.height - 6]

    let give = () => {}
    answer = new Promise<void>(resolve => { give = resolve })
    await page.mouse.click(x, y)
    await expect(saved).toHaveCount(0)
    await page.mouse.click(x, y)
    give()

    await expect(saved).toBeVisible()
    expect(await chosen()).toEqual(before)
  })
}

test('the administration reads when it gets the mails of the disposition', { tag: '@F12' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true, role: 'admin' })
  await page.goto('/profil')
  const whenAdmin = /Als Admin bekommst du diese E-Mail nur von Initiativen ohne aktive Disposition\./
  await expect(mail(page, 'Fahrer gesucht')).toHaveAccessibleDescription(whenAdmin)
  await expect(mail(page, 'Übernommene Fahrten')).toHaveAccessibleDescription(whenAdmin)
  await expect(mail(page, 'Neue Mietanfragen')).toHaveAccessibleDescription(whenAdmin)
  await expectMobileLayout(page)
})

// As with the arrow keys, which change the time at every step.
test('of a time only the last step is saved', { tag: '@F12' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true })
  const saved: string[] = []
  await page.route(url => url.pathname === '/api/v1/users/me/mail-settings', route => {
    if (route.request().method() === 'PUT') saved.push(route.request().postDataJSON().tagesuebersicht.um)
    return route.fallback()
  })
  await page.goto('/profil')
  await mail(page, 'Tagesübersicht').click()
  await expect(page.getByText('Gespeichert', { exact: true })).toBeVisible()

  await page.getByLabel('Uhrzeit der Tagesübersicht: Stunde').evaluate((select: HTMLSelectElement) => {
    for (const hour of ['08', '09', '10']) {
      select.value = hour
      select.dispatchEvent(new Event('change', { bubbles: true }))
    }
  })

  await expect(page.getByText('Gespeichert', { exact: true })).toBeVisible()
  expect(saved).toEqual(['07:00', '10:00'])
  await expect(page.getByLabel('Uhrzeit der Tagesübersicht: Stunde')).toHaveValue('10')
})

test('a time that could not be saved is taken back', { tag: '@F12' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true, role: 'disponent' })
  await page.route(url => url.pathname === '/api/v1/users/me/mail-settings', route =>
    route.request().postData()?.includes('"18:00"') ? route.fulfill({ status: 500, json: {} }) : route.fallback())
  await page.goto('/profil')
  await mail(page, 'Tagesübersicht').click()
  await expect(page.getByText('Gespeichert', { exact: true })).toBeVisible()

  await page.getByLabel('Uhrzeit der Tagesübersicht: Stunde').selectOption('18')

  await expect(page.getByRole('alert').filter({ hasText: 'Tagesübersicht: Die Auswahl konnte nicht gespeichert werden.' })).toBeInViewport()
  await expect(page.getByLabel('Uhrzeit der Tagesübersicht: Stunde')).toHaveValue('07')
  await expect(mail(page, 'Tagesübersicht')).toBeChecked()
})

test('a failed request can be repeated', { tag: '@F12' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true })
  let isDown = true
  await page.route(url => url.pathname === '/api/v1/users/me/mail-settings', route =>
    isDown ? route.fulfill({ status: 500, json: {} }) : route.fallback())
  await page.goto('/profil')
  await expect(page.getByText('Deine E-Mail-Auswahl konnte nicht geladen werden.')).toBeVisible()
  await expectMobileLayout(page)

  isDown = false
  await page.getByRole('button', { name: 'Erneut laden' }).click()
  await expect(mail(page, 'Absagen')).toBeChecked()
})
