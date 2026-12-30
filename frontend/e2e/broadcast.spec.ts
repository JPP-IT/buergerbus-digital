import { expect, test, type Page, type Route } from '@playwright/test'

import { findClippedText } from './layout'
import { broadcast, broadcastRecipients, mockApi, type MockApi } from './mockApi'

// F17: the disposition writes to its own initiative, and nobody writes to everybody by mistake.

let api: MockApi
// What names each request to the server, see below.
let ids: string[] = []

test.afterEach(() => {
  expect(api.unhandled, 'every request of the page is answered by the mock').toEqual([])
})

async function openPage(page: Page, role: 'disponent' | 'admin' = 'disponent', broadcasts: MockApi['broadcasts'] = []) {
  api = await mockApi(page, { signedIn: true, role })
  api.broadcasts = broadcasts
  const sent: unknown[] = []
  ids = []
  page.on('request', request => {
    if (request.method() !== 'POST' || !request.url().endsWith('/broadcast-emails')) return
    const { id, ...body } = request.postDataJSON() as { id: string }
    ids.push(id)
    sent.push(body)
  })
  await page.goto('/rundmail')
  await expect(choice(page, 'Einzelne Personen')).toBeVisible()
  return sent
}

const choice = (page: Page, name: string) => page.getByRole('radio', { name })
const person = (page: Page, name: string) => page.getByRole('group', { name: 'Personen' }).getByRole('checkbox', { name })
const initiative = (page: Page) => page.getByRole('combobox', { name: 'Initiative' })
const summary = (page: Page) => page.getByRole('dialog', { name: 'Zusammenfassung' })
const prepare = (page: Page) => page.getByRole('button', { name: 'Versand vorbereiten' }).click()
const text = { subject: 'Winterfahrplan', message: 'Ab Januar gelten neue Zeiten.', type: 'GeneralInfo' }

async function write(page: Page) {
  await page.getByLabel('Betreff').fill(text.subject)
  await page.getByLabel('Nachricht').fill(text.message)
}

test('the disposition finds the page in the menu and writes to single people of its initiative', { tag: '@F17' }, async ({ page }) => {
  const sent = await openPage(page)
  await page.goto('/dashboard')
  await page.getByRole('button', { name: 'Navigation öffnen' }).click()
  await page.getByRole('dialog', { name: 'Navigation' }).getByRole('button', { name: 'Rundmail' }).click()

  await choice(page, 'Einzelne Personen').check()
  await expect(person(page, 'Erika Beispiel')).toBeVisible()
  await expect(page.getByText('Nadia Nachbarin')).toHaveCount(0)
  await expect(initiative(page)).toHaveCount(0)
  await page.getByLabel('Person suchen').fill('muster')
  await expect(person(page, 'Erika Beispiel')).toHaveCount(0)
  await person(page, 'Max Muster').check()
  // Who is chosen stays chosen while another search is shown.
  await page.getByLabel('Person suchen').fill('gast')
  await person(page, 'Sportverein Musterstadt').check()
  await expect(page.getByText('2 Personen ausgewählt: Max Muster, Sportverein Musterstadt')).toBeVisible()

  await write(page)
  await prepare(page)
  await expect(summary(page)).toContainText('Max Muster, Sportverein Musterstadt')
  await expect(summary(page)).toContainText(text.message)
  await summary(page).getByRole('button', { name: 'Jetzt senden' }).click()

  await expect(page.getByRole('status')).toHaveText('Rundmail an 2 Empfänger zur Zustellung eingereiht.')
  expect(sent).toEqual([{ ...text, userIds: [4, 5] }])
  // It is at the top of the list at once, and the form begins anew.
  await expect(page.getByRole('heading', { name: text.subject })).toBeVisible()
  await expect(page.getByText('0 von 2 E-Mails gesendet')).toBeVisible()
  await expect(page.getByRole('radio', { checked: true })).toHaveCount(0)
  await expect(page.getByLabel('Betreff')).toHaveValue('')
})

test('nothing is sent until it is clear who gets the mail', { tag: '@F17' }, async ({ page }) => {
  const sent = await openPage(page)
  await write(page)
  const alert = page.getByRole('alert')

  await prepare(page)
  await expect(alert).toHaveText('Bitte wähle aus, wer die Rundmail bekommen soll.')
  await choice(page, 'Bestimmte Rollen').check()
  await prepare(page)
  await expect(alert).toHaveText('Bitte wähle mindestens eine Rolle aus.')
  await page.getByRole('checkbox', { name: 'Administratoren' }).check()
  await expect(page.getByText('0 Personen ausgewählt')).toBeVisible()
  await prepare(page)
  await expect(summary(page).getByRole('alert')).toHaveText('Zu dieser Auswahl gibt es keine aktive Person.')
  await expect(summary(page).getByRole('button', { name: 'Jetzt senden' })).toBeDisabled()
  await summary(page).getByRole('button', { name: 'Abbrechen' }).click()
  await choice(page, 'Einzelne Personen').check()
  await prepare(page)
  await expect(alert).toHaveText('Bitte wähle mindestens eine Person aus.')
  await expect(summary(page)).toHaveCount(0)
  expect(sent).toEqual([])
})

test('everybody and roles are sent as chosen, and the number is there before', { tag: '@F17' }, async ({ page }) => {
  const sent = await openPage(page)
  for (const [kind, count, request] of [['Alle aktiven Nutzer deiner Initiative', '3 Personen', { everybody: true }], ['Bestimmte Rollen', '2 Personen', { roles: ['Fahrer'] }]] as const) {
    await choice(page, kind).check()
    if (kind === 'Bestimmte Rollen') await page.getByRole('checkbox', { name: 'Fahrer' }).check()
    await expect(page.getByText(`${count} ausgewählt`)).toBeVisible()
    await write(page)
    await prepare(page)
    await expect(summary(page)).toContainText(count)
    await summary(page).getByRole('button', { name: 'Jetzt senden' }).click()
    await expect(summary(page)).toHaveCount(0)
    expect(sent.at(-1)).toEqual({ ...text, ...request })
  }
})

test('the administration narrows the choice to an initiative and reaches people of all of them', { tag: '@F17' }, async ({ page }) => {
  const sent = await openPage(page, 'admin')
  await choice(page, 'Alle aktiven Nutzer').check()
  await expect(page.getByText('4 Personen ausgewählt')).toBeVisible()
  await initiative(page).selectOption('Nachbarinitiative Oberdorf')
  await expect(page.getByText('1 Person ausgewählt')).toBeVisible()
  await write(page)
  await prepare(page)
  await expect(summary(page)).toContainText('Nachbarinitiative Oberdorf')
  await summary(page).getByRole('button', { name: 'Jetzt senden' }).click()
  await expect(summary(page)).toHaveCount(0)
  expect(sent).toEqual([{ ...text, everybody: true, initiativeIds: [2] }])

  // With single people the initiative only shortens the list.
  await choice(page, 'Einzelne Personen').check()
  await person(page, 'Erika Beispiel').check()
  await initiative(page).selectOption('Nachbarinitiative Oberdorf')
  await person(page, 'Nadia Nachbarin').check()
  await expect(page.getByText('2 Personen ausgewählt: Erika Beispiel, Nadia Nachbarin')).toBeVisible()
  await write(page)
  await prepare(page)
  await summary(page).getByRole('button', { name: 'Jetzt senden' }).click()
  await expect(summary(page)).toHaveCount(0)
  expect(sent.at(-1)).toEqual({ ...text, userIds: [3, 6] })
})

// The account was blocked between choosing and sending. The server refuses the whole mail, and the page shows who is left.
test('somebody who is gone meanwhile is taken out of the choice', { tag: '@F17' }, async ({ page }) => {
  const sent = await openPage(page)
  await choice(page, 'Einzelne Personen').check()
  await person(page, 'Erika Beispiel').check()
  await person(page, 'Max Muster').check()
  await write(page)
  await prepare(page)
  const refusal = 'Mindestens eine ausgewählte Person gibt es nicht mehr oder ihr Konto ist gesperrt. Bitte prüfe die Auswahl.'
  await page.route(url => url.pathname.endsWith('/broadcast-emails'), route => route.request().method() === 'POST' ? route.fulfill({ status: 400, json: refusal }) : route.fallback(), { times: 1 })
  await page.route(url => url.pathname.endsWith('/recipients'), route => route.fulfill({ json: broadcastRecipients.filter(({ id }) => id === 4) }))
  await summary(page).getByRole('button', { name: 'Jetzt senden' }).click()

  await expect(summary(page).getByRole('alert')).toHaveText(refusal)
  await expect(summary(page)).toContainText('1 Person')
  await expect(summary(page)).not.toContainText('Erika Beispiel')
  await summary(page).getByRole('button', { name: 'Jetzt senden' }).click()
  await expect(summary(page)).toHaveCount(0)
  expect(sent.at(-1)).toEqual({ ...text, userIds: [4] })
})

// The server had queued the mail, but its answer got lost. The page says to try again, so that must not send it twice.
test('another try after a lost answer is the same mail, and another text is a new one', { tag: '@F17' }, async ({ page }) => {
  const sent = await openPage(page)
  await page.route(url => url.pathname.endsWith('/broadcast-emails'), route => route.request().method() === 'POST' ? route.abort() : route.fallback())
  await choice(page, 'Alle aktiven Nutzer').check()
  await write(page)
  await prepare(page)
  const send = summary(page).getByRole('button', { name: 'Jetzt senden' })
  await send.click()
  await expect(summary(page).getByRole('alert')).toContainText('Keine Verbindung zum Server')
  await expect(summary(page).getByRole('alert')).toContainText('Es ist unklar, ob die Rundmail eingereiht wurde.')
  // Whether it went out after all is in the list, which is loaded again.
  api.broadcasts = [broadcast(1, 'Schon eingereiht', ['Pending'])]
  await send.click()
  await expect(page.getByText('Schon eingereiht')).toBeVisible()
  await expect(send).toBeEnabled()
  await summary(page).getByRole('button', { name: 'Abbrechen' }).click()
  // Back to what it was, letter by letter and choice by choice.
  await page.getByLabel('Betreff').fill('Sommerfahrplan')
  await page.getByLabel('Betreff').fill(text.subject)
  await choice(page, 'Bestimmte Rollen').check()
  await choice(page, 'Alle aktiven Nutzer').check()
  await prepare(page)
  await send.click()
  await expect.poll(() => sent.length).toBe(3)
  await expect(summary(page).getByRole('alert')).toBeVisible()
  expect(ids[0]).toMatch(/^[0-9a-f-]{36}$/)
  expect(new Set(ids).size, 'every try names the same mail').toBe(1)

  await summary(page).getByRole('button', { name: 'Abbrechen' }).click()
  await page.getByLabel('Nachricht').fill('Doch erst ab Februar.')
  await prepare(page)
  await send.click()
  await expect.poll(() => new Set(ids).size, 'another text is another mail').toBe(2)
})

// The first try may still be running on the server. With another id everybody would get the mail twice.
test('another try after "maybe still being queued" is the same mail, and after a success it is a new one', { tag: '@F17' }, async ({ page }) => {
  await openPage(page)
  const told = 'Die Rundmail wird vielleicht noch eingereiht. Ein neuer Versuch ohne Änderung schickt sie nicht doppelt.'
  let isBusy = true
  await page.route(url => url.pathname.endsWith('/broadcast-emails'), route => isBusy && route.request().method() === 'POST' ? route.fulfill({ status: 409, json: told }) : route.fallback())
  const send = summary(page).getByRole('button', { name: 'Jetzt senden' })
  const prepareMail = async () => {
    await choice(page, 'Alle aktiven Nutzer').check()
    await write(page)
    await prepare(page)
  }
  await prepareMail()
  await send.click()
  await expect(summary(page).getByRole('alert')).toHaveText(told)
  isBusy = false
  await send.click()
  await expect(page.getByRole('status')).toHaveText('Rundmail an 3 Empfänger zur Zustellung eingereiht.')
  expect(ids).toHaveLength(2)
  expect(ids[1]).toBe(ids[0])

  // The same text to the same people, for example as a reminder. The server would leave it out if it had the old id.
  await prepareMail()
  await send.click()
  await expect.poll(() => ids.length).toBe(3)
  expect(ids[2]).not.toBe(ids[0])
})

// For single people the initiative only shortens the list, and the order of the ticks means nothing.
test('single people keep their mail while the list is shortened and somebody is gone', { tag: '@F17' }, async ({ page }) => {
  const sent = await openPage(page, 'admin')
  let people = broadcastRecipients
  await page.route(url => url.pathname.endsWith('/recipients'), route => route.fulfill({ json: people }))
  await page.route(url => url.pathname.endsWith('/broadcast-emails'), route => route.request().method() === 'POST' ? route.abort() : route.fallback())
  const send = summary(page).getByRole('button', { name: 'Jetzt senden' })
  const tryAndCancel = async () => {
    const before = sent.length
    await prepare(page)
    await send.click()
    await expect.poll(() => sent.length).toBe(before + 1)
    await expect(summary(page).getByRole('alert')).toBeVisible()
    await summary(page).getByRole('button', { name: 'Abbrechen' }).click()
  }
  await choice(page, 'Einzelne Personen').check()
  for (const name of ['Erika Beispiel', 'Max Muster', 'Nadia Nachbarin']) await person(page, name).check()
  await write(page)
  await tryAndCancel()

  await person(page, 'Erika Beispiel').uncheck()
  await person(page, 'Erika Beispiel').check()
  await initiative(page).selectOption('Nachbarinitiative Oberdorf')
  await tryAndCancel()
  // Blocked meanwhile. The others may have the mail already.
  people = people.filter(({ name }) => name !== 'Nadia Nachbarin')
  await tryAndCancel()
  expect(sent.map(body => (body as { userIds: number[] }).userIds)).toEqual([[3, 4, 6], [3, 4, 6], [3, 4]])
  expect(new Set(ids).size, 'every try names the same mail').toBe(1)

  await initiative(page).selectOption('Alle Initiativen')
  await person(page, 'Max Muster').uncheck()
  await tryAndCancel()
  expect(new Set(ids).size, 'other people make it another mail').toBe(2)
})

// A proxy that does not wait says nothing about the mail. Only the server itself knows that nothing was sent.
for (const { from, answer, told } of [
  { from: 'a proxy', answer: { status: 504, contentType: 'text/html', body: '<h1>504 Gateway Time-out</h1>' }, told: /^Es ist unklar, ob die Rundmail eingereiht wurde\./ },
  { from: 'the server', answer: { status: 500, json: { detail: 'Es wurde keine E-Mail verschickt.' } }, told: /^Es wurde keine E-Mail verschickt\./ },
  { from: 'a proxy that refuses', answer: { status: 413, contentType: 'text/html', body: '<h1>413</h1>' }, told: /^Die Rundmail konnte nicht eingereiht werden\.$/ },
]) {
  test(`a failure from ${from} says what is known`, { tag: '@F17' }, async ({ page }) => {
    await openPage(page)
    await page.route(url => url.pathname.endsWith('/broadcast-emails'), route => route.request().method() === 'POST' ? route.fulfill(answer) : route.fallback())
    await choice(page, 'Alle aktiven Nutzer').check()
    await write(page)
    await prepare(page)
    await summary(page).getByRole('button', { name: 'Jetzt senden' }).click()
    await expect(summary(page).getByRole('alert')).toHaveText(told)
  })
}

// On a slow connection nothing else may open before the summary.
test('the summary is there at once and waits for the number', { tag: '@F17' }, async ({ page }) => {
  await openPage(page)
  let answer: (() => void)[] = []
  let isDown = false
  await page.route(url => url.pathname.endsWith('/recipients'), async route => {
    await new Promise<void>(resolve => answer.push(resolve))
    return isDown ? route.abort() : route.fallback()
  })
  const goOn = async () => {
    await expect.poll(() => answer.length).toBeGreaterThan(0)
    answer.forEach(resolve => resolve())
    answer = []
  }
  await choice(page, 'Alle aktiven Nutzer').check()
  await write(page)
  await prepare(page)
  const send = summary(page).getByRole('button', { name: 'Jetzt senden' })
  await expect(summary(page)).toContainText('wird ermittelt …')
  await expect(send).toBeDisabled()
  await goOn()
  await expect(summary(page)).toContainText('3 Personen')
  await expect(send).toBeEnabled()
  await summary(page).getByRole('button', { name: 'Abbrechen' }).click()

  isDown = true
  await prepare(page)
  await goOn()
  await expect(summary(page).getByRole('alert')).toContainText('Keine Verbindung zum Server')
  await expect(summary(page)).toContainText('nicht bekannt')
  await expect(send).toBeDisabled()
})

// On a phone "Jetzt senden" can appear where the first tap was. Slow fingers need up to half a second for the second one.
test('two quick taps do not send the mail', { tag: '@F17' }, async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 740 })
  const sent = await openPage(page, 'disponent', Array.from({ length: 8 }, (_, index) => broadcast(index + 1, `Rundmail ${index + 1}`, ['Sent'])))
  await choice(page, 'Alle aktiven Nutzer').check()
  await write(page)
  const first = page.getByRole('button', { name: 'Versand vorbereiten' })
  const second = summary(page).getByRole('button', { name: 'Jetzt senden' })
  await first.click()
  await expect(second).toBeEnabled()
  const target = (await second.boundingBox())!
  await summary(page).getByRole('button', { name: 'Abbrechen' }).click()
  await first.evaluate((button, top) => window.scrollBy(0, button.getBoundingClientRect().top - top), target.y)

  // Timed inside the page, so that a slow computer changes nothing.
  const names = await page.evaluate(({ x, y }) => new Promise<string[]>(resolve => {
    const tap = () => {
      const button = document.elementFromPoint(x, y)!.closest('button')!
      button.click()
      return button.textContent
    }
    const names = [tap()]
    setTimeout(() => resolve([...names, tap()]), 500)
  }), { x: target.x + target.width / 2, y: target.y + target.height / 2 })

  expect(names, 'both taps hit the same place').toEqual(['Versand vorbereiten', 'Jetzt senden'])
  await expect(second).toBeEnabled()
  expect(sent).toEqual([])
  await second.click()
  await expect(summary(page)).toHaveCount(0)
  expect(sent).toHaveLength(1)
})

// Otherwise nobody would learn whether it went out.
test('the summary stays open while the mail is being sent', { tag: '@F17' }, async ({ page }) => {
  await openPage(page)
  let answer = () => {}
  const allowed = new Promise<void>(resolve => { answer = resolve })
  await page.route(url => url.pathname.endsWith('/broadcast-emails'), async route => {
    if (route.request().method() === 'POST') await allowed
    return route.fallback()
  })
  await choice(page, 'Alle aktiven Nutzer').check()
  await write(page)
  await prepare(page)
  await summary(page).getByRole('button', { name: 'Jetzt senden' }).click()
  await expect(summary(page).getByRole('button', { name: 'Wird gesendet …' })).toBeVisible()
  await expect(summary(page).getByRole('button', { name: 'Abbrechen' })).toBeDisabled()
  await expect(summary(page).getByRole('button', { name: 'Dialog schließen' })).toBeDisabled()
  await page.keyboard.press('Escape')
  await expect(summary(page)).toBeVisible()
  answer()
  await expect(summary(page)).toHaveCount(0)
  await expect(page.getByRole('status')).toHaveText('Rundmail an 3 Empfänger zur Zustellung eingereiht.')
})

// The summary was closed and opened again on a slow connection. What belongs to the first one says nothing about the second.
for (const { title, late } of [
  { title: 'an older list of people', late: { json: broadcastRecipients.slice(0, 1) } },
  { title: 'a failure', late: { status: 503 } },
]) {
  test(`${title} that arrives late does not count for a newer summary`, { tag: '@F17' }, async ({ page }) => {
    await openPage(page)
    const answers: ((response: Parameters<Route['fulfill']>[0]) => Promise<void>)[] = []
    await page.route(url => url.pathname.endsWith('/recipients'), route => { answers.push(response => route.fulfill(response)) })
    await choice(page, 'Alle aktiven Nutzer').check()
    await write(page)
    await prepare(page)
    await expect.poll(() => answers.length).toBe(1)
    await summary(page).getByRole('button', { name: 'Abbrechen' }).click()
    await prepare(page)
    await expect.poll(() => answers.length).toBe(2)

    // The newer one is still waiting for its number.
    const send = summary(page).getByRole('button', { name: 'Jetzt senden' })
    const arrived = page.waitForResponse(response => response.url().endsWith('/recipients'))
    await answers[0](late)
    await (await arrived).finished()
    // As long as the summary waits at least, so that it could be done by now.
    await page.waitForTimeout(800)
    await expect(summary(page)).toContainText('wird ermittelt …')
    await expect(send).toBeDisabled()
    await expect(summary(page).getByRole('alert')).toHaveCount(0)
    await answers[1]({ json: broadcastRecipients.slice(0, 3) })
    await expect(summary(page)).toContainText('3 Personen')
    await expect(send).toBeEnabled()
  })
}

test('somebody who is gone meanwhile does not come back with an older answer', { tag: '@F17' }, async ({ page }) => {
  await openPage(page)
  const answers: ((response: Parameters<Route['fulfill']>[0]) => Promise<void>)[] = []
  await page.route(url => url.pathname.endsWith('/recipients'), route => { answers.push(response => route.fulfill(response)) })
  await choice(page, 'Alle aktiven Nutzer').check()
  await write(page)
  await prepare(page)
  await expect.poll(() => answers.length).toBe(1)
  await summary(page).getByRole('button', { name: 'Abbrechen' }).click()
  await prepare(page)
  await expect.poll(() => answers.length).toBe(2)
  await answers[1]({ json: broadcastRecipients.slice(0, 2) })
  await expect(summary(page)).toContainText('2 Personen')
  const arrived = page.waitForResponse(response => response.url().endsWith('/recipients'))
  await answers[0]({ json: broadcastRecipients.slice(0, 3) })
  await (await arrived).finished()
  await page.waitForTimeout(200)
  await expect(summary(page)).toContainText('2 Personen')
})

test('single people are found by first and last name and stand in the order of their names', { tag: '@F17' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true, role: 'disponent' })
  const people = ['Zoe Zander (zz)', 'Örs Beispiel (obeispiel)', 'Erika Maria Beispiel (ebeispiel70)', 'Otto Muster (omuster)'].map((name, index) => ({ ...broadcastRecipients[0], id: index + 1, name }))
  await page.route(url => url.pathname.endsWith('/recipients'), route => route.fulfill({ json: people }))
  await page.goto('/rundmail')
  await choice(page, 'Einzelne Personen').check()
  const boxes = page.getByRole('group', { name: 'Personen' }).locator('label')
  await expect(boxes).toHaveText([/^Erika/, /^Örs/, /^Otto/, /^Zoe/])
  await page.getByLabel('Person suchen').fill('Beispiel, Erika')
  await expect(boxes).toHaveText([/^Erika Maria Beispiel \(ebeispiel70\)/])
})

// The list above shows the first hundred only, and somebody chosen by mistake would get the mail.
test('the summary names everybody who was chosen one by one', { tag: '@F17' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true, role: 'disponent' })
  const people = Array.from({ length: 45 }, (_, index) => String(index + 1).padStart(2, '0')).map((number, index) => ({ ...broadcastRecipients[0], id: index + 1, name: `Maximiliane Musterfrau (mmusterfrau${number})` }))
  await page.route(url => url.pathname.endsWith('/recipients'), route => route.fulfill({ json: people }))
  await page.goto('/rundmail')
  await choice(page, 'Einzelne Personen').check()
  for (const { name } of people) await person(page, name).check()
  await write(page)
  await prepare(page)
  // Without scrolling, however many names there are.
  await expect(summary(page).getByText('45 Personen', { exact: true })).toBeInViewport({ ratio: 1 })
  await expect(summary(page)).toContainText(people.map(({ name }) => name).join(', '))
  await expect(summary(page)).not.toContainText('weitere')
})

// Accounts come and go while somebody writes.
test('the summary counts who is there when it opens, not when the page was opened', { tag: '@F17' }, async ({ page }) => {
  await openPage(page, 'admin')
  let people = [...broadcastRecipients, { ...broadcastRecipients[0], id: 7, name: 'Gerda Neu' }]
  await page.route(url => url.pathname.endsWith('/recipients'), route => route.fulfill({ json: people }))
  await choice(page, 'Alle aktiven Nutzer').check()
  await expect(page.getByText('4 Personen ausgewählt')).toBeVisible()
  await write(page)
  await prepare(page)
  await expect(summary(page)).toContainText('5 Personen')
  await summary(page).getByRole('button', { name: 'Abbrechen' }).click()

  await choice(page, 'Einzelne Personen').check()
  await person(page, 'Erika Beispiel').check()
  await person(page, 'Nadia Nachbarin').check()
  people = people.filter(({ initiativeId }) => initiativeId === 1)
  await prepare(page)
  await expect(summary(page).getByRole('alert')).toContainText('Mindestens eine ausgewählte Person ist nicht mehr aktiv')
  await expect(summary(page)).toContainText('1 Person')
  await expect(summary(page)).not.toContainText('Nadia Nachbarin')
  await summary(page).getByRole('button', { name: 'Abbrechen' }).click()
  await expect(page.getByText('1 Person ausgewählt: Erika Beispiel')).toBeVisible()

  // The last one of an initiative is gone. The choice must not look like all initiatives.
  await choice(page, 'Alle aktiven Nutzer').check()
  await initiative(page).selectOption('Nachbarinitiative Oberdorf')
  await prepare(page)
  await expect(summary(page).getByRole('alert')).toHaveText('Zu dieser Auswahl gibt es keine aktive Person.')
  await expect(summary(page)).toContainText('Nachbarinitiative Oberdorf')
  await summary(page).getByRole('button', { name: 'Abbrechen' }).click()
  await expect(initiative(page).locator('option:checked')).toHaveText('Nachbarinitiative Oberdorf')
})

test('the list names the page that it shows', { tag: '@F17' }, async ({ page }) => {
  let isDown = false
  api = await mockApi(page, { signedIn: true, role: 'disponent' })
  await page.route(url => url.pathname.endsWith('/broadcast-emails'), route => {
    const number = Number(new URL(route.request().url()).searchParams.get('page'))
    const { recipients, ...item } = broadcast(number, `Rundmail von Seite ${number}`, ['Sent'])
    return isDown ? route.fulfill({ status: 503 }) : route.fulfill({ json: { items: [{ ...item, recipientCount: recipients.length, sentCount: 1, failedCount: 0 }], page: number, pageSize: 25, totalCount: 60 } })
  })
  await page.goto('/rundmail')
  await expect(page.getByText('Seite 1 von 3')).toBeVisible()
  await page.getByRole('button', { name: 'Ältere' }).click()
  await expect(page.getByText('Seite 2 von 3')).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Rundmail von Seite 2' })).toBeVisible()

  isDown = true
  await page.getByRole('button', { name: 'Ältere' }).click()
  await expect(page.getByRole('alert')).toBeVisible()
  await expect(page.getByText('Seite 2 von 3')).toBeVisible()
  isDown = false
  await page.getByRole('button', { name: 'Erneut versuchen' }).click()
  await expect(page.getByText('Seite 3 von 3')).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Rundmail von Seite 3' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Ältere' })).toBeDisabled()
})

// Whoever goes on before the answer is there gets what was asked for last.
for (const { title, late } of [{ title: 'a page', late: { json: { items: [], page: 2, pageSize: 25, totalCount: 60 } } }, { title: 'a failure', late: { status: 503 } }]) {
  test(`${title} that arrives late does not replace the page that was asked for last`, { tag: '@F17' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    let answer = () => {}
    const allowed = new Promise<void>(resolve => { answer = resolve })
    await page.route(url => url.pathname.endsWith('/broadcast-emails'), async route => {
      const number = Number(new URL(route.request().url()).searchParams.get('page'))
      if (number === 2) {
        await allowed
        return route.fulfill(late)
      }
      const { recipients, ...item } = broadcast(number, `Rundmail von Seite ${number}`, ['Sent'])
      return route.fulfill({ json: { items: [{ ...item, recipientCount: recipients.length, sentCount: 1, failedCount: 0 }], page: number, pageSize: 25, totalCount: 60 } })
    })
    await page.goto('/rundmail')
    await expect(page.getByText('Seite 1 von 3')).toBeVisible()
    await page.getByRole('button', { name: 'Ältere' }).click()
    const newest = page.waitForResponse(response => new URL(response.url()).searchParams.get('page') === '1')
    await page.getByRole('button', { name: 'Aktualisieren' }).click()
    await (await newest).finished()
    const arrived = page.waitForResponse(response => new URL(response.url()).searchParams.get('page') === '2')
    answer()
    await (await arrived).finished()
    await page.waitForTimeout(200)
    await expect(page.getByText('Seite 1 von 3')).toBeVisible()
    await expect(page.getByRole('heading', { name: 'Rundmail von Seite 1' })).toBeVisible()
    await expect(page.getByRole('alert')).toHaveCount(0)
  })
}

// The disposition is not told whether somebody is gone or plans for another initiative by now. The administration sees all.
for (const { role, told } of [{ role: 'disponent', told: 'nicht mehr vorhanden oder in einer anderen Initiative' }, { role: 'admin', told: 'nicht mehr vorhanden' }] as const) {
  test(`the role ${role} is told what is known about a sender without a name`, { tag: '@F17' }, async ({ page }) => {
    await openPage(page, role, [{ ...broadcast(1, 'Weihnachtsfeier', ['Sent']), createdByName: null }])
    await page.getByRole('button', { name: 'Details zu Weihnachtsfeier' }).click()
    const sender = page.getByRole('dialog', { name: 'Rundmail' }).locator('div').filter({ has: page.locator('dt', { hasText: 'Gesendet von' }) }).last()
    await expect(sender.locator('dd')).toHaveText(told)
  })
}

test('the list tells what became of a broadcast and who got it', { tag: '@F17' }, async ({ page }) => {
  await openPage(page, 'disponent', [broadcast(1, 'Winterfahrplan', ['Sent', 'Failed', 'Pending']), broadcast(2, 'Weihnachtsfeier', ['Sent', 'Failed']), broadcast(3, 'Neue Haltestelle', ['Sent']), broadcast(4, 'Sommerfest', ['Failed'])])
  const entry = (subject: string) => page.getByRole('listitem').filter({ hasText: subject })

  await expect(entry('Winterfahrplan')).toContainText('Wird versendet')
  await expect(entry('Winterfahrplan')).toContainText('1 von 3 E-Mails gesendet, 1 gescheitert oder unklar')
  await expect(entry('Weihnachtsfeier')).toContainText('Mit Fehlern')
  await expect(entry('Neue Haltestelle')).toContainText('1 von 1 E-Mail gesendet')
  await expect(entry('Sommerfest')).toContainText('0 von 1 E-Mail gesendet, 1 gescheitert oder unklar')

  await page.getByRole('button', { name: 'Details zu Weihnachtsfeier' }).click()
  const details = page.getByRole('dialog', { name: 'Rundmail' })
  await expect(details).toContainText('Disposition Test')
  await expect(details.getByRole('list', { name: 'Empfänger' }).getByRole('listitem')).toHaveText([/Erika Beispiel.*e\*\*\*@example\.invalid.*gesendet/, /Max Muster.*E-Mail konnte nicht versendet werden\./])
  await details.getByRole('button', { name: 'Schließen', exact: true }).click()
  await expect(page.getByRole('button', { name: 'Details zu Weihnachtsfeier' })).toBeFocused()
})

test('recipients that could not be loaded are loaded again', { tag: '@F17' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true, role: 'disponent' })
  let isDown = true
  await page.route(url => url.pathname.endsWith('/recipients'), route => isDown ? route.fulfill({ status: 503 }) : route.fallback())
  await page.goto('/rundmail')
  await expect(page.getByRole('alert')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Versand vorbereiten' })).toHaveCount(0)
  isDown = false
  await page.getByRole('alert').getByRole('button', { name: 'Erneut versuchen' }).click()
  await expect(choice(page, 'Einzelne Personen')).toBeVisible()
})

for (const role of ['fahrer', 'gast'] as const) {
  test(`the page is not there for the role ${role}`, { tag: '@F17' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role })
    await page.goto('/rundmail')
    await expect(page).toHaveURL(/\/dashboard$/)
    await page.getByRole('button', { name: 'Navigation öffnen' }).click()
    await expect(page.getByRole('dialog', { name: 'Navigation' }).getByRole('button', { name: 'Rundmail' })).toHaveCount(0)
  })
}

test('long names and texts stay on the screen', { tag: '@F17' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true, role: 'admin' })
  const long = 'Donaudampfschifffahrtsgesellschaftskapitänswitwenvereinigung'
  await page.route(url => url.pathname.endsWith('/recipients'), route => route.fulfill({ json: Array.from({ length: 150 }, (_, id) => ({ id: id + 1, name: `${long} ${id + 1}`, initiativeId: 1, initiativeName: long, roles: ['Disponent', 'Fahrer', 'Gast'] })) }))
  api.broadcasts = [broadcast(1, long, ['Sent', 'Failed'], `Administratoren, Disponenten, Fahrer, Gäste (${long})`)]
  await page.goto('/rundmail')
  await choice(page, 'Einzelne Personen').check()
  await expect(page.getByText('Hier stehen die ersten 100 von 150 Personen.')).toBeVisible()
  for (const number of [1, 2, 3]) await person(page, `${long} ${number}`).first().check()
  await write(page)
  const fits = async () => {
    expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBe(0)
    expect(await findClippedText(page), 'no text cut off by its box').toEqual([])
  }
  await fits()
  await page.getByRole('button', { name: `Details zu ${long}` }).click()
  await expect(page.getByRole('list', { name: 'Empfänger' })).toBeVisible()
  await fits()
  await page.getByRole('button', { name: 'Schließen', exact: true }).click()
  await prepare(page)
  await expect(summary(page)).toBeVisible()
  await fits()
})
