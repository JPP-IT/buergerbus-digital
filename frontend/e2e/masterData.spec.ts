import { expect, test, type Page, type Route } from '@playwright/test'

import { dayFromToday, mockApi, type MockApi } from './mockApi'

// The pages of the vehicles, the passengers and the initiatives: whatever is saved, deleted or loaded
// belongs to the entry it was meant for, also when the answer takes long or another one is open by then.

let api: MockApi

test.afterEach(() => {
  expect(api.unhandled, 'every request of the page is answered by the mock').toEqual([])
})

const buses = [1, 2].map(id => ({
  id, kennzeichen: `XX-BB 10${id}`, bezeichnung: `Bürgerbus ${id}`, kapazitaet: 8, kilometerstand: 1000, betriebsaufnahme: '2024-01-01T00:00:00', bemerkung: null,
  status: 'Aktiv', aktiv: true, initiativeId: 1, initiativeName: 'Testinitiative', letzteWartung: null, naechsteWartung: null, offeneSchaeden: 0,
}))
const people = [['Anna', 'Musterfrau'], ['Bernd', 'Beispiel']].map(([vorname, nachname], index) => ({
  id: index + 1, vorname, nachname, adresse: 'Testweg 1, 12345 Musterstadt', aktiv: true, initiativeId: 1, initiativeName: 'Testinitiative',
}))

// The two tabs of a vehicle that work alike.
const kinds = [
  {
    path: 'maintenance', tab: 'Wartungen', add: 'Wartung anlegen', saved: 'Wartung wurde erfolgreich angelegt.', text: 'ort',
    entry: { id: 11, fahrzeugId: 1, initiativeId: 1, letzterTermin: `${dayFromToday(-30)}T00:00:00`, naechsterTermin: null, grund: 'Inspektion', ort: 'Werkstatt Nord', kosten: 120 },
  },
  {
    path: 'damages', tab: 'Schäden', add: 'Schaden anlegen', saved: 'Schaden wurde erfolgreich angelegt.', text: 'beschreibung',
    entry: { id: 11, fahrzeugId: 1, initiativeId: 1, beschreibung: 'Kratzer an der Tür', entstandenAm: `${dayFromToday(-30)}T00:00:00`, behobenAm: null, status: 'Offen' },
  },
] as const

// An answer that comes when the test says so.
function hold() {
  let goOn = () => {}
  const allowed = new Promise<void>(resolve => { goOn = resolve })
  return { goOn, allowed }
}

// The vehicles with one entry of each kind at the first one. before is asked first and may answer itself.
async function openVehicles(page: Page, before: (route: Route, key: string) => Promise<boolean | void> = async () => {}) {
  api = await mockApi(page, { signedIn: true, role: 'disponent' })
  const vehicles = structuredClone(buses)
  const entries = kinds.map(({ path, entry }) => ({ path: path as string, ...entry }) as Record<string, unknown>)
  const sent: string[] = []
  await page.route(url => url.pathname === '/api/v1/initiatives/options', route => route.fulfill({ json: [{ id: 1, name: 'Testinitiative' }] }))
  await page.route(url => /^\/api\/v1\/(vehicles(\/\d+(\/(maintenance|damages))?)?|maintenance\/\d+|damages\/\d+)$/.test(url.pathname), async route => {
    const method = route.request().method()
    const [, , , first, second, third] = new URL(route.request().url()).pathname.split('/')
    const key = `${method} ${[first, second, third].filter(Boolean).join('/')}`
    if (method !== 'GET') sent.push(key)
    if (await before(route, key)) return
    const body = method === 'POST' || method === 'PUT' ? route.request().postDataJSON() as object : {}
    if (first === 'vehicles' && !third) {
      const target = vehicles.find(({ id }) => id === Number(second))
      if (method === 'GET') return route.fulfill({ json: vehicles })
      if (method === 'DELETE') {
        vehicles.splice(vehicles.indexOf(target!), 1)
        return route.fulfill({ status: 204 })
      }
      if (target) return route.fulfill({ json: Object.assign(target, body) })
      vehicles.push({ ...buses[0], ...body, id: vehicles.length + 1 })
      return route.fulfill({ status: 201, json: vehicles.at(-1) })
    }
    if (first !== 'vehicles') return route.fulfill({ json: Object.assign(entries.find(({ path, id }) => path === first && id === Number(second))!, body) })
    if (method === 'GET') return route.fulfill({ json: entries.filter(({ path, fahrzeugId }) => path === third && fahrzeugId === Number(second)) })
    entries.push({ path: third, naechsterTermin: null, behobenAm: null, ...body, id: 20 + entries.length, fahrzeugId: Number(second), initiativeId: 1 })
    return route.fulfill({ status: 201, json: entries.at(-1) })
  })
  await page.goto('/fahrzeuginfos')
  return { sent, entries }
}

const card = (page: Page, text: string) => page.getByRole('article').filter({ hasText: text })
const vehicleDialog = (page: Page) => page.getByRole('dialog', { name: 'Fahrzeugdaten bearbeiten' })

async function editVehicle(page: Page, number: number, tab?: string) {
  await card(page, `Bürgerbus ${number}`).getByRole('checkbox').check()
  await page.getByRole('button', { name: 'Daten bearbeiten' }).click()
  if (tab) await vehicleDialog(page).getByRole('button', { name: tab }).click()
  return vehicleDialog(page)
}

const close = (page: Page) => page.getByRole('dialog').getByRole('button', { name: /schließen/i }).first().click()

// The fields of a new entry have no names, so by their order: the day and the text.
async function fillEntry(page: Page, kind: typeof kinds[number], text: string) {
  const form = vehicleDialog(page).locator('form').filter({ visible: true })
  await form.locator('input[type=date]').first().fill(dayFromToday(-1))
  if (kind.path === 'maintenance') await form.locator('input[type=text]').nth(1).fill(text)
  else await form.locator('textarea, input[type=text]').first().fill(text)
  return form
}

async function fillNewVehicle(page: Page) {
  await page.getByRole('button', { name: 'Fahrzeug hinzufügen' }).first().click()
  const dialog = page.getByRole('dialog', { name: 'Fahrzeug hinzufügen' })
  await dialog.getByRole('textbox').nth(0).fill('XX-BB 103')
  await dialog.getByRole('textbox').nth(1).fill('Bürgerbus 3')
  await dialog.locator('input[type=number]').nth(0).fill('8')
  await dialog.locator('input[type=number]').nth(1).fill('10')
  await dialog.locator('input[type=date]').fill('2026-01-01')
  return dialog
}

for (const kind of kinds) {
  test(`${kind.path}: an entry somebody began to change is not overwritten from another vehicle`, { tag: '@F13' }, async ({ page }) => {
    const { sent, entries } = await openVehicles(page)
    const first = await editVehicle(page, 1, kind.tab)
    await first.getByRole('article').getByRole('button', { name: 'Bearbeiten' }).click()
    await expect(first.getByRole('button', { name: 'Änderungen speichern' })).toBeVisible()
    await close(page)

    await editVehicle(page, 2, kind.tab)
    await fillEntry(page, kind, 'Neu am zweiten')
    await vehicleDialog(page).getByRole('button', { name: /anlegen|speichern/i }).click()

    await expect(vehicleDialog(page).getByText(kind.saved)).toBeVisible()
    expect(sent).toEqual([`POST vehicles/2/${kind.path}`])
    expect(entries.find(({ path, id }) => path === kind.path && id === 11)).toMatchObject(kind.entry)
  })

  test(`${kind.path}: an answer for a vehicle that is closed by then leaves the next one alone`, { tag: '@F13' }, async ({ page }) => {
    const { goOn, allowed } = hold()
    await openVehicles(page, async (_, key) => { if (key === `POST vehicles/1/${kind.path}`) await allowed })
    await editVehicle(page, 1, kind.tab)
    await fillEntry(page, kind, 'Neu am ersten')
    await vehicleDialog(page).getByRole('button', { name: kind.add }).click()
    await close(page)

    const second = await editVehicle(page, 2, kind.tab)
    const form = await fillEntry(page, kind, 'Neu am zweiten')
    const answered = page.waitForResponse(response => response.request().method() === 'POST')
    goOn()
    await (await answered).finished()

    await expect(second.getByRole('button', { name: kind.add })).toBeEnabled()
    await expect(second.getByRole('article')).toHaveCount(0)
    await expect(second.getByText(kind.saved)).toBeHidden()
    await second.getByRole('button', { name: kind.add }).click()
    await expect(second.getByRole('article')).toContainText('Neu am zweiten')
    await expect(form.locator('input[type=date]').first()).toHaveValue('')

    // At the first one it is in the list.
    await close(page)
    await expect(vehicleDialog(page)).toBeHidden()
    await expect((await editVehicle(page, 1, kind.tab)).getByRole('article').filter({ hasText: 'Neu am ersten' })).toHaveCount(1)
  })

  test(`${kind.path}: an entry is there when the same vehicle was opened again meanwhile`, { tag: '@F13' }, async ({ page }) => {
    const { goOn, allowed } = hold()
    await openVehicles(page, async (_, key) => { if (key.startsWith('POST')) await allowed })
    await editVehicle(page, 1, kind.tab)
    await fillEntry(page, kind, 'Neu am ersten')
    await vehicleDialog(page).getByRole('button', { name: kind.add }).click()
    await close(page)
    const again = await editVehicle(page, 1, kind.tab)
    await expect(again.getByRole('article')).toHaveCount(1)
    goOn()
    await expect(again.getByRole('article').filter({ hasText: 'Neu am ersten' })).toHaveCount(1)
  })
}

test('a vehicle is added once, also when the list cannot be loaded afterwards', { tag: '@F13' }, async ({ page }) => {
  let isAdded = false
  const { sent } = await openVehicles(page, async (route, key) => {
    if (key === 'POST vehicles') isAdded = true
    if (key !== 'GET vehicles' || !isAdded) return
    await route.fulfill({ status: 503 })
    return true
  })
  const dialog = await fillNewVehicle(page)
  await dialog.getByRole('button', { name: 'Fahrzeug hinzufügen' }).click()

  await expect(dialog).toBeHidden()
  await expect(card(page, 'Bürgerbus 3')).toBeVisible()
  await expect(card(page, 'Bürgerbus 3').getByRole('checkbox')).toBeChecked()
  expect(sent).toEqual(['POST vehicles'])
})

for (const isAccepted of [true, false]) {
  test(`the answer to a new vehicle that is ${isAccepted ? 'added' : 'refused'} late leaves the form that is open by then`, { tag: '@F13' }, async ({ page }) => {
    const { goOn, allowed } = hold()
    await openVehicles(page, async (route, key) => {
      if (key !== 'POST vehicles') return
      await allowed
      if (isAccepted) return
      await route.fulfill({ status: 400, json: 'Kennzeichen ist schon vergeben.' })
      return true
    })
    const dialog = await fillNewVehicle(page)
    await dialog.getByRole('button', { name: 'Fahrzeug hinzufügen' }).click()
    await close(page)

    const other = await editVehicle(page, 2)
    await other.getByRole('textbox').nth(1).fill('Umbenannt')
    const answered = page.waitForResponse(response => response.request().method() === 'POST')
    goOn()
    await (await answered).finished()

    if (isAccepted) await expect(page.getByRole('article', { includeHidden: true }).filter({ hasText: 'Bürgerbus 3' })).toHaveCount(1)
    await expect(other.getByRole('button', { name: 'Änderungen speichern' })).toBeEnabled()
    await expect(other.getByRole('textbox').nth(1)).toHaveValue('Umbenannt')
    await expect(other.getByRole('alert')).toBeHidden()
    await other.getByRole('button', { name: 'Änderungen speichern' }).click()
    await expect(other).toBeHidden()
    await expect(card(page, 'Umbenannt')).toContainText('XX-BB 102')
  })
}

test('a vehicle that is deleted late does not take the choice of another one away', { tag: '@F13' }, async ({ page }) => {
  const { goOn, allowed } = hold()
  const { sent } = await openVehicles(page, async (_, key) => { if (key.startsWith('DELETE')) await allowed })
  await card(page, 'Bürgerbus 1').getByRole('checkbox').check()
  await page.getByRole('button', { name: 'Fahrzeug löschen' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Fahrzeug löschen' }).click()
  const other = await editVehicle(page, 2)
  await other.getByRole('textbox').nth(1).fill('Umbenannt')
  goOn()
  await expect(page.getByRole('article', { includeHidden: true })).toHaveCount(1)
  await other.getByRole('button', { name: 'Änderungen speichern' }).click()

  await expect(card(page, 'Umbenannt')).toBeVisible()
  expect(sent).toEqual(['DELETE vehicles/1', 'PUT vehicles/2'])
})

// The same for the passengers, whose page is built alike.
async function openPassengers(page: Page, answer: (route: Route, method: string) => Promise<void>) {
  api = await mockApi(page, { signedIn: true, role: 'disponent' })
  await page.route(url => /^\/api\/v1\/passengers(\/\d+)?$/.test(url.pathname), route => {
    const method = route.request().method()
    return method === 'GET' ? route.fulfill({ json: people }) : answer(route, method)
  })
  await page.goto('/fahrgastinfos')
}

for (const isAccepted of [true, false]) {
  test(`the answer to a passenger that is ${isAccepted ? 'added' : 'refused'} late leaves the form that is open by then`, { tag: '@F13' }, async ({ page }) => {
    const { goOn, allowed } = hold()
    const changed: string[] = []
    await openPassengers(page, async (route, method) => {
      const body = route.request().postDataJSON() as object
      if (method === 'PUT') {
        changed.push(new URL(route.request().url()).pathname)
        return route.fulfill({ json: { ...people[1], ...body } })
      }
      await allowed
      return route.fulfill(isAccepted ? { json: { ...people[0], ...body, id: 3 } } : { status: 400, json: 'Bitte gib eine gültige E-Mail-Adresse an.' })
    })
    await page.getByRole('button', { name: 'Fahrgast hinzufügen' }).click()
    const adding = page.getByRole('dialog', { name: 'Fahrgast hinzufügen' })
    await adding.getByRole('textbox').nth(0).fill('Clara')
    await adding.getByRole('textbox').nth(1).fill('Neumann')
    await adding.getByRole('button', { name: 'Gast anlegen' }).click()
    await close(page)

    await card(page, 'Beispiel').getByRole('button', { name: 'Details' }).click()
    await page.getByRole('button', { name: 'Bearbeiten' }).click()
    const editing = page.getByRole('dialog', { name: 'Fahrgast bearbeiten' })
    await editing.getByRole('textbox').nth(1).fill('Umbenannt')
    const answered = page.waitForResponse(response => response.request().method() === 'POST')
    goOn()
    await (await answered).finished()

    if (isAccepted) await expect(page.getByRole('article', { includeHidden: true }).filter({ hasText: 'Neumann' })).toHaveCount(1)
    await expect(editing.getByRole('button', { name: 'Änderungen speichern' })).toBeEnabled()
    await expect(editing.getByRole('textbox').nth(1)).toHaveValue('Umbenannt')
    await expect(editing.getByRole('alert')).toBeHidden()
    await editing.getByRole('button', { name: 'Änderungen speichern' }).click()
    await expect(editing).toBeHidden()
    await expect(card(page, 'Umbenannt')).toContainText('Bernd')
    expect(changed).toEqual(['/api/v1/passengers/2'])
  })
}

test('a passenger that is saved late leaves the next one open', { tag: '@F13' }, async ({ page }) => {
  const { goOn, allowed } = hold()
  await openPassengers(page, async route => {
    await allowed
    return route.fulfill({ json: { ...people[0], ...route.request().postDataJSON() as object } })
  })
  const editing = page.getByRole('dialog', { name: 'Fahrgast bearbeiten' })
  await card(page, 'Musterfrau').getByRole('button', { name: 'Details' }).click()
  await page.getByRole('button', { name: 'Bearbeiten' }).click()
  await editing.getByRole('textbox').nth(1).fill('Umbenannt')
  await editing.getByRole('button', { name: 'Änderungen speichern' }).click()
  await close(page)
  await card(page, 'Beispiel').getByRole('button', { name: 'Details' }).click()
  await page.getByRole('button', { name: 'Bearbeiten' }).click()
  await editing.getByRole('textbox').nth(1).fill('Noch offen')
  goOn()

  await expect(page.getByRole('article', { includeHidden: true }).filter({ hasText: 'Umbenannt' })).toHaveCount(1)
  await expect(editing.getByRole('textbox').nth(1)).toHaveValue('Noch offen')
  await expect(editing.getByRole('button', { name: 'Änderungen speichern' })).toBeEnabled()
})

// Of the vehicles and the passengers: why it cannot be deleted, and somebody else was faster.
for (const [page_, path, button, open] of [
  ['vehicles', '/fahrzeuginfos', 'Fahrzeug löschen', openVehicles],
  ['passengers', '/fahrgastinfos', 'Gast löschen', null],
] as const) {
  for (const status of [409, 404]) {
    const reason = status === 409 ? 'Das geht gerade nicht. Bitte versuche es später noch einmal.' : 'Diesen Eintrag gibt es nicht mehr.'
    test(`${page_}: ${status === 409 ? 'the reason why nothing was deleted is next to the button' : 'what somebody else has deleted leaves the list'}`, { tag: '@F13' }, async ({ page }) => {
      if (open) await open(page, async (route, key) => {
        if (!key.startsWith('DELETE')) return
        await route.fulfill({ status, json: reason })
        return true
      })
      else await openPassengers(page, route => route.fulfill({ status, json: reason }))
      await expect(page).toHaveURL(new RegExp(path))
      const first = page.getByRole('article').filter({ hasText: open ? 'Bürgerbus 1' : 'Musterfrau' })
      await first.getByRole('checkbox').or(first.getByRole('button', { name: 'Details' })).click()
      await page.getByRole('button', { name: button }).click()
      await page.getByRole('dialog').getByRole('button', { name: /löschen/ }).last().click()

      await expect(page.getByRole('alert')).toHaveText(reason)
      await expect(page.getByRole('alert')).toBeInViewport({ ratio: 1 })
      await expect(first).toHaveCount(status === 409 ? 1 : 0)
    })
  }
}

test('what is deleted with an initiative is never shown for another one', { tag: '@F14' }, async ({ page }) => {
  const { goOn, allowed } = hold()
  const preview = (id: number, name: string, rides: number) => ({
    initiativeId: id, initiativeName: name, canDelete: true, isDefault: false, reason: null,
    affected: { users: 0, vehicles: 0, maintenanceRecords: 0, damageReports: 0, rides, passengers: 0, rideSegments: 0, notices: 0, rentalRequests: 0, blockedPeriods: 0, targetAddresses: 0 },
  })
  api = await mockApi(page, { signedIn: true, role: 'admin' })
  await page.route(url => url.pathname === '/api/v1/admin/initiatives', route =>
    route.fulfill({ json: ['Oberdorf', 'Unterdorf'].map((name, index) => ({ id: index + 2, name, beschreibung: null, angelegtAm: '2026-11-05T00:00:00Z', geaendertAm: null })) }))
  await page.route(url => /^\/api\/v1\/admin\/initiatives\/\d\/delete-preview$/.test(url.pathname), async route => {
    const isFirst = route.request().url().includes('/2/')
    if (isFirst) await allowed
    return route.fulfill({ json: isFirst ? preview(2, 'Oberdorf', 777) : preview(3, 'Unterdorf', 5) })
  })
  await page.goto('/initiativen')
  const remove = page.getByRole('button', { name: 'Löschen', exact: true }).filter({ visible: true })
  await remove.nth(0).click()
  const dialog = page.getByRole('dialog', { name: 'Initiative löschen' })
  await dialog.getByRole('button', { name: 'Abbrechen' }).click()
  await remove.nth(1).click()
  await expect(dialog).toContainText('Unterdorf')
  await expect(dialog.getByText('5 Fahrten')).toBeVisible()
  const answered = page.waitForResponse(response => response.url().includes('/2/delete-preview'))
  goOn()
  await (await answered).finished()
  await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))))
  await expect(dialog.getByText('5 Fahrten')).toBeVisible()
})
