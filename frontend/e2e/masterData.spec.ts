import { expect, test, type Locator, type Page, type Response, type Route } from '@playwright/test'

import { findSqueezedText } from './layout'
import { dayFromToday, driver, initiatives, mockApi, targetAddress, type MockApi } from './mockApi'

// The pages of the vehicles, the passengers and the initiatives: whatever is saved, deleted or loaded
// belongs to the entry it was meant for, also when the answer takes long.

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
    path: 'maintenance', tab: 'Wartungen', add: 'Wartung anlegen', saved: 'Wartung wurde erfolgreich angelegt.', gone: 'Wartung wurde nicht gefunden.', text: 'ort',
    entry: { id: 11, fahrzeugId: 1, initiativeId: 1, letzterTermin: `${dayFromToday(-30)}T00:00:00`, naechsterTermin: null, grund: 'Inspektion', ort: 'Werkstatt Nord', kosten: 120 },
  },
  {
    path: 'damages', tab: 'Schäden', add: 'Schaden anlegen', saved: 'Schaden wurde erfolgreich angelegt.', gone: 'Schaden wurde nicht gefunden.', text: 'beschreibung',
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
  // As the server works them out from the entries.
  const summary = (id: number) => ({
    naechsteWartung: entries.find(({ path, fahrzeugId, naechsterTermin }) => path === 'maintenance' && fahrzeugId === id && naechsterTermin)?.naechsterTermin ?? null,
    offeneSchaeden: entries.filter(({ path, fahrzeugId, status }) => path === 'damages' && fahrzeugId === id && status === 'Offen').length,
  })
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
      if (method === 'GET') return route.fulfill({ json: vehicles.map(vehicle => ({ ...vehicle, ...summary(vehicle.id) })) })
      if (method === 'DELETE') {
        vehicles.splice(vehicles.indexOf(target!), 1)
        return route.fulfill({ status: 204 })
      }
      if (target) return route.fulfill({ json: Object.assign(target, body) })
      vehicles.push({ ...buses[0], ...body, id: vehicles.length + 1 })
      return route.fulfill({ status: 201, json: vehicles.at(-1) })
    }
    if (first !== 'vehicles') {
      const target = entries.find(({ path, id }) => path === first && id === Number(second))
      return target ? route.fulfill({ json: Object.assign(target, body) }) : route.fulfill({ status: 404, json: kinds.find(({ path }) => path === first)!.gone })
    }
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

// While something is saved, the dialog cannot be closed: nobody would see a refusal, and the form opened again would
// still have the old values.
async function expectToStayOpen(page: Page) {
  const dialog = page.getByRole('dialog')
  for (const button of await dialog.getByRole('button', { name: /schließen|abbrechen/i }).all()) await expect(button).toBeDisabled()
  await dialog.getByRole('textbox').first().press('Escape')
  await expect(dialog).toBeVisible()
}

// The fields of a new entry have no names, so by their order: the day and the text.
async function fillEntry(page: Page, kind: typeof kinds[number], text: string) {
  const form = vehicleDialog(page).locator('form').filter({ visible: true })
  await form.locator('input[type=date]').first().fill(dayFromToday(-1))
  if (kind.path === 'maintenance') await form.locator('input[type=text]').nth(1).fill(text)
  else await form.locator('textarea, input[type=text]').first().fill(text)
  return form
}

const mileageField = (dialog: Locator) => dialog.locator('input[inputmode=numeric]')

async function fillNewVehicle(page: Page) {
  await page.getByRole('button', { name: 'Fahrzeug hinzufügen' }).first().click()
  const dialog = page.getByRole('dialog', { name: 'Fahrzeug hinzufügen' })
  await dialog.getByRole('textbox').nth(0).fill('XX-BB 103')
  await dialog.getByRole('textbox').nth(1).fill('Bürgerbus 3')
  await dialog.locator('input[type=number]').fill('8')
  await mileageField(dialog).fill('10')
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

  for (const isAccepted of [true, false]) {
    test(`${kind.path}: the dialog waits until an entry is ${isAccepted ? 'saved' : 'refused'}`, { tag: '@F13' }, async ({ page }) => {
      const { goOn, allowed } = hold()
      const { sent } = await openVehicles(page, async (route, key) => {
        if (!key.startsWith('PUT')) return
        await allowed
        if (isAccepted) return
        await route.fulfill({ status: 400, json: 'Das Datum liegt zu weit zurück.' })
        return true
      })
      const dialog = await editVehicle(page, 1, kind.tab)
      await dialog.getByRole('article').getByRole('button', { name: 'Bearbeiten' }).click()
      await fillEntry(page, kind, 'Geändert')
      await dialog.getByRole('button', { name: 'Änderungen speichern' }).click()

      await expectToStayOpen(page)
      // The answer would empty another form.
      await expect(dialog.getByRole('button', { name: /^Neue/ })).toBeDisabled()
      await dialog.getByRole('button', { name: 'Speichern...' }).focus()
      await page.keyboard.press('Enter')
      goOn()
      if (isAccepted) await expect(dialog.getByRole('article')).toContainText('Geändert')
      else await expect(dialog.getByText('Das Datum liegt zu weit zurück.')).toBeVisible()
      expect(sent).toHaveLength(1)
      await close(page)
      await expect(dialog).toBeHidden()
    })
  }

  test(`${kind.path}: an entry that was changed stays where it is by date`, { tag: '@F13' }, async ({ page }) => {
    const { entries } = await openVehicles(page)
    const older = entries.find(({ path }) => path === kind.path)!
    const day = `${dayFromToday(-10)}T00:00:00`
    entries.splice(entries.indexOf(older), 0, { ...older, id: 12, [kind.text]: 'Der neuere', [kind.path === 'maintenance' ? 'letzterTermin' : 'entstandenAm']: day })
    const dialog = await editVehicle(page, 1, kind.tab)
    await expect(dialog.getByRole('article')).toContainText(['Der neuere', kind.entry[kind.text as never] as string])

    await dialog.getByRole('article').nth(1).getByRole('button', { name: 'Bearbeiten' }).click()
    await fillEntry(page, kind, 'Der ältere')
    await dialog.locator('form').filter({ visible: true }).locator('input[type=date]').first().fill(dayFromToday(-20))
    await dialog.getByRole('button', { name: 'Änderungen speichern' }).click()

    await expect(dialog.getByRole('article')).toContainText(['Der neuere', 'Der ältere'])
  })

  test(`${kind.path}: an entry somebody else has deleted leaves the list and the form`, { tag: '@F13' }, async ({ page }) => {
    const { entries } = await openVehicles(page)
    const gone = entries.find(({ path }) => path === kind.path)!
    entries.push({ ...gone, id: 12, [kind.text]: 'Der andere' })
    const dialog = await editVehicle(page, 1, kind.tab)
    const article = dialog.getByRole('article').filter({ hasText: gone[kind.text] as string })
    await article.getByRole('button', { name: 'Bearbeiten' }).click()
    const form = await fillEntry(page, kind, 'Zu spät')
    entries.splice(entries.indexOf(gone), 1)
    await dialog.getByRole('button', { name: 'Änderungen speichern' }).click()

    await expect(form.getByText(kind.gone)).toBeVisible()
    await expect(dialog.getByRole('article')).toHaveText([/Der andere/])
    // The form is one for a new entry again.
    await expect(form.getByRole('button', { name: kind.add })).toBeVisible()
    await expect(form.getByRole('button', { name: /^Neue/ })).toHaveCount(0)
    await expect(form.locator('input[type=date]').first()).toHaveValue('')
    if (kind.path !== 'damages') return
    await close(page)
    await expect(card(page, 'Bürgerbus 1')).toContainText(/Offene Schäden\s*1/)
  })

  test(`${kind.path}: the form keeps a new entry when the vehicle is gone`, { tag: '@F13' }, async ({ page }) => {
    await openVehicles(page, async (route, key) => {
      if (!key.startsWith('POST')) return
      await route.fulfill({ status: 404, json: 'Fahrzeug wurde nicht gefunden.' })
      return true
    })
    const dialog = await editVehicle(page, 1, kind.tab)
    const form = await fillEntry(page, kind, 'Neu')
    await form.getByRole('button', { name: kind.add }).click()

    await expect(form.getByText('Fahrzeug wurde nicht gefunden.')).toBeVisible()
    await expect(form.locator('input[type=date]').first()).toHaveValue(dayFromToday(-1))
    await expect(dialog.getByRole('article')).toHaveCount(1)
  })

  test(`${kind.path}: the form says so when the vehicle went together with the entry`, { tag: '@F13' }, async ({ page }) => {
    let isGone = false
    const { sent } = await openVehicles(page, async (route, key) => {
      if (!isGone || !/^(PUT|GET vehicles$)/.test(key)) return
      await route.fulfill(key.startsWith('PUT') ? { status: 404, json: kind.gone } : { json: [buses[1]] })
      return true
    })
    const dialog = await editVehicle(page, 1, kind.tab)
    await dialog.getByRole('article').getByRole('button', { name: 'Bearbeiten' }).click()
    const form = await fillEntry(page, kind, 'Zu spät')
    isGone = true
    await dialog.getByRole('button', { name: 'Änderungen speichern' }).click()
    await expect(form.getByText(kind.gone)).toBeVisible()
    await expect(card(page, 'Bürgerbus 1')).toHaveCount(0)

    await fillEntry(page, kind, 'Neu')
    await form.getByRole('button', { name: kind.add }).click()
    await expect(form.getByText('Dieses Fahrzeug gibt es nicht mehr.')).toBeVisible()
    expect(sent.filter(key => key.startsWith('POST'))).toEqual([])
  })

  for (const isKnown of [false, true]) {
    test(`${kind.path}: an entry saved while the list is on its way is there once, also when the list ${isKnown ? 'has it' : 'does not have it yet'}`, { tag: '@F13' }, async ({ page }) => {
      const { goOn, allowed } = hold()
      await openVehicles(page, async (route, key) => {
        if (key !== `GET vehicles/1/${kind.path}`) return
        await allowed
        if (isKnown) return
        await route.fulfill({ json: [kind.entry] })
        return true
      })
      const dialog = await editVehicle(page, 1, kind.tab)
      const form = await fillEntry(page, kind, 'Gerade eingetragen')
      await form.getByRole('button', { name: kind.add }).click()
      await expect(dialog.getByText(kind.saved)).toBeVisible()
      goOn()

      await expect(dialog.getByRole('article')).toHaveText([/Gerade eingetragen/, new RegExp(kind.entry[kind.text as never])])
    })
  }

  test(`${kind.path}: nothing of another vehicle is shown when it cannot be loaded`, { tag: '@F13' }, async ({ page }) => {
    await openVehicles(page, async (route, key) => {
      if (key !== 'GET vehicles/2/damages') return
      await route.fulfill({ status: 503 })
      return true
    })
    await expect((await editVehicle(page, 1, kind.tab)).getByRole('article')).toHaveCount(1)
    await close(page)

    const second = await editVehicle(page, 2, kind.tab)
    await expect(second.getByText('Wartungen oder Schäden konnten nicht geladen werden.')).toBeVisible()
    await expect(second.getByRole('article')).toHaveCount(0)
  })
}

test('a blocked period entered while the others are on their way stays', { tag: ['@F13', '@F19'] }, async ({ page }) => {
  const { goOn, allowed } = hold()
  await openVehicles(page)
  api.blockedPeriods = [{ id: 1, fahrzeugId: 1, von: `${dayFromToday(5)}T00:00:00`, bis: `${dayFromToday(6)}T00:00:00`, grund: 'Hauptuntersuchung' }]
  await page.route(url => url.pathname === '/api/v1/blocked-periods', async route => {
    // As they were when the page asked.
    const json = structuredClone(api.blockedPeriods)
    await allowed
    return route.fulfill({ json })
  })
  const dialog = await editVehicle(page, 1, 'Sperrzeiten')
  await dialog.getByLabel('Gesperrt von').fill(dayFromToday(8))
  await dialog.getByLabel('Grund').fill('Werkstatt')
  await dialog.getByRole('button', { name: 'Sperrzeit eintragen' }).click()
  const list = dialog.getByRole('region', { name: 'Eingetragene Sperrzeiten' })
  await expect(list.getByRole('status')).toHaveText('Die Sperrzeit wurde eingetragen.')
  goOn()

  await expect(list.getByRole('listitem')).toHaveText([/Hauptuntersuchung/, /Werkstatt/])
})

test('the list shows the open damages and the next maintenance of the entries', { tag: '@F13' }, async ({ page }) => {
  await openVehicles(page)
  const dialog = await editVehicle(page, 2, 'Schäden')
  await fillEntry(page, kinds[1], 'Beule')
  await dialog.getByRole('button', { name: 'Schaden anlegen' }).click()
  await expect(dialog.getByRole('article')).toHaveCount(1)
  await dialog.getByRole('button', { name: 'Wartungen' }).click()
  const form = await fillEntry(page, kinds[0], 'Werkstatt Süd')
  await form.locator('input[type=date]').nth(1).fill('2031-02-03')
  await dialog.getByRole('button', { name: 'Wartung anlegen' }).click()
  await expect(dialog.getByRole('article')).toHaveCount(1)
  await close(page)

  await expect(card(page, 'Bürgerbus 2')).toContainText('3.2.2031')
  await expect(card(page, 'Bürgerbus 2')).toContainText(/Offene Schäden\s*1/)
})

test('the list says when the next maintenance is due, the entries only what was planned', { tag: '@F20' }, async ({ page }) => {
  await page.clock.setFixedTime(new Date('2026-12-25T10:00:00+01:00'))
  await openVehicles(page)
  for (const [vehicle, date] of [[1, '2027-01-24'], [2, '2026-12-24']] as const) {
    const dialog = await editVehicle(page, vehicle, 'Wartungen')
    const form = await fillEntry(page, kinds[0], 'Werkstatt Süd')
    await form.locator('input[type=date]').nth(1).fill(date)
    await dialog.getByRole('button', { name: 'Wartung anlegen' }).click()
    await expect(dialog.getByRole('status')).toHaveText('Wartung wurde erfolgreich angelegt.')
    await expect(dialog.getByRole('article').or(dialog.getByRole('row')).filter({ hasText: 'fällig' })).toHaveCount(0)
    await close(page)
  }

  await expect(card(page, 'Bürgerbus 1')).toContainText('24.1.2027 bald fällig')
  await expect(card(page, 'Bürgerbus 2')).toContainText('24.12.2026 fällig')
  // The colour is there as well.
  const colour = (vehicle: string) => card(page, vehicle).getByText(/fällig$/).evaluate(element => getComputedStyle(element).backgroundColor)
  expect(await colour('Bürgerbus 1')).not.toBe('rgba(0, 0, 0, 0)')
  expect(await colour('Bürgerbus 2')).not.toBe(await colour('Bürgerbus 1'))
})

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

for (const isNew of [true, false]) {
  test(`the form of ${isNew ? 'a new' : 'a'} vehicle waits for the answer`, { tag: '@F13' }, async ({ page }) => {
    const { goOn, allowed } = hold()
    let isRefused = true
    const { sent } = await openVehicles(page, async (route, key) => {
      if (!/^(POST|PUT)/.test(key)) return
      if (!isRefused) return
      await allowed
      await route.fulfill({ status: 400, json: 'Kennzeichen ist schon vergeben.' })
      return true
    })
    const dialog = isNew ? await fillNewVehicle(page) : await editVehicle(page, 2)
    const submit = dialog.getByRole('button', { name: isNew ? 'Fahrzeug hinzufügen' : 'Änderungen speichern' })
    await dialog.getByRole('textbox').nth(1).fill('Neuer Name')
    await submit.click()

    await expectToStayOpen(page)
    goOn()
    await expect(dialog.getByRole('alert')).toHaveText('Kennzeichen ist schon vergeben.')
    await expect(dialog.getByRole('textbox').nth(1)).toHaveValue('Neuer Name')

    isRefused = false
    await submit.click()
    await expect(dialog).toBeHidden()
    await expect(card(page, 'Neuer Name')).toHaveCount(1)
    expect(sent).toEqual(Array(2).fill(isNew ? 'POST vehicles' : 'PUT vehicles/2'))
  })
}

test('a mileage with a dot for the thousands is saved as it is meant', { tag: '@F20' }, async ({ page }) => {
  const { sent } = await openVehicles(page)
  const dialog = await editVehicle(page, 2)
  await mileageField(dialog).fill('')
  await mileageField(dialog).pressSequentially('123.000')
  await dialog.getByRole('button', { name: 'Änderungen speichern' }).click()

  await expect(dialog).toBeHidden()
  await expect(card(page, 'Bürgerbus 2')).toContainText('123.000 km')
  expect(sent).toEqual(['PUT vehicles/2'])
})

test('a mileage that could mean another number is not saved, and the form says how to enter it', { tag: '@F20' }, async ({ page }) => {
  const { sent } = await openVehicles(page)
  const dialog = await editVehicle(page, 2)
  for (const [text, message] of [
    ['123,5', 'Bitte den Kilometerstand in ganzen Kilometern eingeben, zum Beispiel 123000 oder 123.000.'],
    ['-5', 'Bitte den Kilometerstand in ganzen Kilometern eingeben, zum Beispiel 123000 oder 123.000.'],
    ['99999999999', 'Der Kilometerstand ist zu hoch. Bitte die Zahl prüfen.'],
  ]) {
    await mileageField(dialog).fill('')
    await mileageField(dialog).pressSequentially(text)
    await mileageField(dialog).press('Enter')
    await expect(dialog.getByRole('alert')).toHaveText(message)
    await expect(mileageField(dialog)).toBeFocused()
    await expect(mileageField(dialog)).toHaveValue(text)
  }
  expect(sent).toEqual([])
})

const names = {
  maintenance: ['Letzter Termin', 'Nächster Termin', 'Grund', 'Ort', 'Kosten'],
  damages: ['Beschreibung', 'Entstanden am', 'Behoben am', 'Status'],
} as const

// Nothing lies over it, such as the bar with the buttons or the head of the table.
const isUncovered = (locator: Locator) => locator.evaluate(element => {
  const { left, right, top, bottom } = element.getBoundingClientRect()
  return [top + 2, (top + bottom) / 2, bottom - 2].every(y => element.contains(document.elementFromPoint((left + right) / 2, y)))
})

for (const kind of kinds) {
  const { path, tab, add } = kind

  test(`a refused entry is said next to the button: ${path}`, { tag: '@F20' }, async ({ page }) => {
    const { sent } = await openVehicles(page)
    const dialog = await editVehicle(page, 1, tab)
    const form = dialog.locator('form').filter({ visible: true })
    for (const name of names[path]) await expect(form.getByLabel(name, { exact: true })).toBeVisible()

    await dialog.getByRole('button', { name: add }).click()
    const message = dialog.getByRole('alert')
    await expect(message).toHaveText(/ ist erforderlich\.$/)
    await expect.poll(() => isUncovered(message)).toBe(true)
    expect(sent).toEqual([])
  })

  test(`with the keyboard, editing an entry goes on in the form: ${path}`, { tag: '@F20' }, async ({ page }) => {
    await openVehicles(page)
    const dialog = await editVehicle(page, 1, tab)
    const first = dialog.locator('form').filter({ visible: true }).getByLabel(names[path][0], { exact: true })
    for (const [width, height] of [[360, 640], [768, 600], [1280, 900]]) {
      await page.setViewportSize({ width, height })
      await dialog.getByRole('button', { name: /^Bearbeiten: / }).focus()
      await page.keyboard.press('Enter')
      await expect(first).toBeFocused()
      await expect.poll(() => isUncovered(first)).toBe(true)
      await dialog.getByRole('button', { name: /^Neue/ }).focus()
      await page.keyboard.press('Enter')
      await expect(first).toBeFocused()
      await expect(first).toHaveValue('')
    }
  })

  // The entries of the first vehicle, so many that the table scrolls.
  const openTable = async (page: Page) => {
    const { entries, sent } = await openVehicles(page)
    for (let id = 21; id <= 28; id++) entries.push({ ...kind.entry, path, id, [kind.text]: `Eintrag ${id}` })
    const dialog = await editVehicle(page, 1, tab)
    // From 768 px on the entries are a table.
    await page.setViewportSize({ width: 1280, height: 720 })
    const edit = dialog.getByRole('row').getByRole('button', { name: /^Bearbeiten: / })
    await expect(edit).toHaveCount(9)
    return { dialog, edit, sent, form: dialog.locator('form').filter({ visible: true }), own: entries.filter(one => one.path === path) }
  }

  test(`long texts neither widen nor squeeze the table: ${path}`, { tag: '@F20' }, async ({ page }) => {
    const { entries } = await openVehicles(page)
    const text = 'Hauptuntersuchung und Wechsel der Bremsen, der Reifen und der Batterie. '.repeat(4)
    Object.assign(entries.find(one => one.path === path)!, path === 'maintenance'
      ? { grund: text, letzterTermin: '2026-11-24T00:00:00', naechsterTermin: '2027-11-24T00:00:00', kosten: 12345.67 }
      : { beschreibung: text, status: 'Nicht reparierbar', entstandenAm: '2026-11-24T00:00:00', behobenAm: '2026-12-24T00:00:00' })
    const dialog = await editVehicle(page, 1, tab)
    for (const width of [768, 1280]) {
      await page.setViewportSize({ width, height: 900 })
      const table = dialog.getByRole('table')
      await expect(table).toBeVisible()
      expect(await table.evaluate(element => element.scrollWidth - element.parentElement!.clientWidth)).toBeLessThanOrEqual(0)
      expect(await findSqueezedText(page)).toEqual([])
    }
  })

  test(`an entry can be changed with the keyboard alone: ${path}`, { tag: '@F20' }, async ({ page }) => {
    const { dialog, edit, form, own } = await openTable(page)
    const field = (name: string) => form.getByLabel(name, { exact: true })
    // A date has a stop for each of its parts.
    const tabTo = async (target: Locator) => {
      for (let stop = 0; stop < 6 && !(await target.evaluate(element => element === document.activeElement)); stop++) await page.keyboard.press('Tab')
      await expect(target).toBeFocused()
    }

    await field(names[path][0]).focus()
    for (let row = 8; row >= 0; row--) {
      await page.keyboard.press('Shift+Tab')
      await expect(edit.nth(row)).toBeFocused()
      await expect.poll(() => isUncovered(edit.nth(row)), `row ${row}`).toBe(true)
    }
    await page.keyboard.press('Tab')
    await page.keyboard.press('Enter')
    const required = field(path === 'maintenance' ? 'Ort' : 'Beschreibung')
    await expect(required).toHaveValue(own[1][kind.text] as string)
    for (const name of names[path]) {
      await tabTo(field(name))
      await expect.poll(() => isUncovered(field(name)), name).toBe(true)
    }

    // The message makes the bar with the buttons higher.
    await required.fill('')
    const last = field(path === 'maintenance' ? 'Ort' : 'Behoben am')
    await last.focus()
    await page.keyboard.press('Enter')
    await expect(dialog.getByRole('alert')).toBeVisible()
    await expect.poll(() => isUncovered(last)).toBe(true)

    await required.fill('Geändert')
    const save = dialog.getByRole('button', { name: /^(Änderungen speichern|Speichern\.\.\.|.* anlegen)$/ })
    await save.focus()
    await page.keyboard.press('Enter')
    await expect(dialog.getByRole('status')).toHaveText(/ wurde erfolgreich aktualisiert\.$/)
    expect(own[1]).toMatchObject({ [kind.text]: 'Geändert' })
    await expect(save).toBeFocused()
    // In a low window the message is above. Going there is not undone.
    await page.setViewportSize({ width: 1280, height: 600 })
    await page.keyboard.down('Home')
    await expect(dialog.getByRole('button', { name: tab })).toBeInViewport({ ratio: 1 })
    await page.keyboard.up('Home')
    await expect.poll(() => isUncovered(dialog.getByRole('button', { name: tab }))).toBe(true)
    await expect(dialog.getByRole('status')).toBeInViewport({ ratio: 1 })
    // The keyboard is still in the dialog.
    await expect(dialog.locator(':focus')).toHaveCount(1)
  })

  // Nothing moves under the pointer after the first click, neither another entry nor the bar with the buttons.
  test(`a double click opens the entry that was meant: ${path}`, { tag: '@F20' }, async ({ page }) => {
    const { edit, sent, form, own } = await openTable(page)
    await page.setViewportSize({ width: 1280, height: 580 })
    for (let row = 0; row < 9; row++) {
      await edit.nth(row).dblclick()
      await expect(form.getByLabel(path === 'maintenance' ? 'Ort' : 'Beschreibung', { exact: true })).toHaveValue(own[row][kind.text] as string)
      await expect(edit.nth(row)).toBeFocused()
    }
    expect(sent).toEqual([])
  })

  // By the second click the question is gone, and what lies under it then can be another entry.
  test(`so does a double click on the answer that gives up what was begun: ${path}`, { tag: '@F13' }, async ({ page }) => {
    const { edit, form, own } = await openTable(page)
    const field = form.getByLabel(path === 'maintenance' ? 'Ort' : 'Beschreibung', { exact: true })
    for (const [height, clickCount] of [[720, 2], [900, 2], [720, 3]]) {
      await page.setViewportSize({ width: 1280, height })
      for (let row = 0; row < 9; row++) {
        await field.fill('Angefangen')
        await edit.nth(row).click()
        await question(page).getByRole('button', { name: 'Eingaben verwerfen' }).click({ clickCount })
        await expect(field, `row ${row} at ${height} after ${clickCount} clicks`).toHaveValue(own[row][kind.text] as string)
      }
    }
  })
}

const question = (page: Page) => page.getByRole('dialog', { name: 'Eingaben verwerfen' })

for (const kind of kinds) {
  const { path, tab } = kind
  const [day, text] = path === 'maintenance' ? ['Letzter Termin', 'Ort'] : ['Entstanden am', 'Beschreibung']

  test.describe(`what was begun in the form is not lost without a question: ${path}`, () => {
    // A second entry, and something begun for a new one.
    const begin = async (page: Page) => {
      const { entries, sent } = await openVehicles(page)
      entries.push({ ...kind.entry, path, id: 21, [kind.text]: 'Eintrag 21' })
      const dialog = await editVehicle(page, 1, tab)
      const form = dialog.locator('form').filter({ visible: true })
      await form.getByLabel(day, { exact: true }).fill(dayFromToday(-1))
      await form.getByLabel(text, { exact: true }).fill('Angefangen')
      return { dialog, sent, field: form.getByLabel(text, { exact: true }), date: form.getByLabel(day, { exact: true }) }
    }

    test('on a phone', { tag: '@F13' }, async ({ page }) => {
      const { dialog, sent, field, date } = await begin(page)
      const edit = dialog.getByRole('article').filter({ hasText: 'Eintrag 21' }).getByRole('button', { name: /^Bearbeiten: / })
      await edit.click()
      await expect(question(page)).toBeVisible()
      await question(page).getByRole('button', { name: 'Abbrechen' }).click()
      await expect(question(page)).toHaveCount(0)
      await expect(edit).toBeFocused()
      await expect(field).toHaveValue('Angefangen')
      await expect(date).toHaveValue(dayFromToday(-1))

      // With the keyboard, editing goes on in the form. Escape only closes the question.
      await page.keyboard.press('Enter')
      await expect(question(page)).toBeVisible()
      await page.keyboard.press('Escape')
      await expect(question(page)).toHaveCount(0)
      await expect(field).toHaveValue('Angefangen')
      await page.keyboard.press('Enter')
      await question(page).getByRole('button', { name: 'Eingaben verwerfen' }).focus()
      await page.keyboard.press('Enter')
      await expect(question(page)).toHaveCount(0)
      await expect(field).toHaveValue('Eintrag 21')
      await expect(dialog.locator('form').filter({ visible: true }).getByLabel(names[path][0], { exact: true })).toBeFocused()
      expect(sent).toEqual([])
    })

    test('with a click on a row', { tag: '@F13' }, async ({ page }) => {
      const { dialog, field } = await begin(page)
      await page.setViewportSize({ width: 1280, height: 720 })
      const row = dialog.getByRole('row').filter({ hasText: 'Eintrag 21' })
      // The second click of a double click does not answer the question.
      await row.getByRole('cell').first().dblclick()
      await expect(question(page)).toBeVisible()
      await expect(field).toHaveValue('Angefangen')
      await question(page).getByRole('button', { name: 'Eingaben verwerfen' }).click()
      await expect(question(page)).toHaveCount(0)
      await expect(field).toHaveValue('Eintrag 21')

      // Nothing was changed since then.
      await dialog.getByRole('row').nth(2).click()
      await expect(question(page)).toHaveCount(0)
      await row.click()
      await expect(field).toHaveValue('Eintrag 21')
      // Something was, and it would be gone with a click on the same row, too.
      await field.fill('Geändert')
      await row.click()
      await question(page).getByRole('button', { name: 'Abbrechen' }).click()
      await expect(field).toHaveValue('Geändert')
    })
  })
}

test('a blocked period that was begun is not lost without a question', { tag: ['@F13', '@F19'] }, async ({ page }) => {
  await openVehicles(page)
  api.blockedPeriods.push({ id: 900, fahrzeugId: 1, von: `${dayFromToday(5)}T00:00:00`, bis: `${dayFromToday(6)}T00:00:00`, grund: 'Hauptuntersuchung' })
  const dialog = await editVehicle(page, 1, 'Sperrzeiten')
  const edit = dialog.getByRole('button', { name: /^Bearbeiten: / })
  const reason = dialog.getByRole('textbox', { name: 'Grund' })
  await reason.fill('Angefangen')

  await edit.click()
  await expect(question(page)).toBeVisible()
  await question(page).getByRole('button', { name: 'Abbrechen' }).click()
  await expect(reason).toHaveValue('Angefangen')
  await edit.click()
  await question(page).getByRole('button', { name: 'Eingaben verwerfen' }).click()
  await expect(reason).toHaveValue('Hauptuntersuchung')
  await expect(dialog.getByLabel('Gesperrt von')).toBeFocused()

  await edit.click()
  await expect(question(page)).toHaveCount(0)
})

// The field is free text. What is no single number would call somebody else, or nobody.
for (const { list, path, open } of [
  {
    list: 'passengers', path: '/fahrgastinfos',
    open: (page: Page, phones: string[]) => page.route(url => url.pathname === '/api/v1/passengers', route =>
      route.fulfill({ json: phones.map((telefonnummer, index) => ({ ...people[0], id: index + 1, telefonnummer })) })),
  },
  {
    list: 'drivers', path: '/fahrerinfos',
    open: async (_: Page, phones: string[]) => {
      api.drivers = phones.map((telefonnummer, index) => ({ ...api.drivers[0], fahrerId: 7 + index, telefonnummer }))
    },
  },
]) {
  test(`a phone number in the list dials what is meant: ${list}`, { tag: ['@F13', '@F15'] }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'disponent' })
    await open(page, ['+49 (0)170 1234567', 'Tel. 06151 / 123456', '06151 123456 / 0170 7654321', 'nur abends'])
    for (const width of [360, 1280]) {
      await page.setViewportSize({ width, height: 900 })
      await page.goto(path)
      const links = page.locator('a[href^="tel:"]').filter({ visible: true })
      await expect(links).toHaveText(['+49 (0)170 1234567', 'Tel. 06151 / 123456'])
      expect(await links.evaluateAll(all => all.map(link => link.getAttribute('href')))).toEqual(['tel:+491701234567', 'tel:06151123456'])
      for (const text of ['06151 123456 / 0170 7654321', 'nur abends']) await expect(page.getByText(text).filter({ visible: true })).toBeVisible()
    }
  })
}

test('the costs of a maintenance are saved as they are meant', { tag: '@F20' }, async ({ page }) => {
  const { entries } = await openVehicles(page)
  const dialog = await editVehicle(page, 1, 'Wartungen')
  const costs = dialog.locator('form').filter({ visible: true }).locator('input[inputmode=decimal]')
  for (const [text, shown, saved, again] of [
    ['1.250', '1.250,00 €', 1250, '1250'],
    ['1.250,50', '1.250,50 €', 1250.5, '1250,50'],
    ['12,50', '12,50 €', 12.5, '12,50'],
  ] as const) {
    await dialog.getByRole('article').getByRole('button', { name: 'Bearbeiten' }).click()
    await costs.fill('')
    await costs.pressSequentially(text)
    await dialog.getByRole('button', { name: 'Änderungen speichern' }).click()
    await expect(dialog.getByRole('article')).toContainText(shown)
    expect(entries.find(({ id }) => id === 11)).toMatchObject({ kosten: saved })

    // Saved again without a change, the amount stays.
    await dialog.getByRole('article').getByRole('button', { name: 'Bearbeiten' }).click()
    await expect(costs).toHaveValue(again)
    await dialog.getByRole('button', { name: 'Änderungen speichern' }).click()
    await expect(costs).toHaveValue('')
    expect(entries.find(({ id }) => id === 11)).toMatchObject({ kosten: saved })
  }

  await dialog.getByRole('article').getByRole('button', { name: 'Bearbeiten' }).click()
  await costs.fill('1,250')
  await dialog.getByRole('button', { name: 'Änderungen speichern' }).click()
  await expect(dialog.getByText('Bitte die Kosten in Euro eingeben, zum Beispiel 1250 oder 1.250,50.')).toBeVisible()
  expect(entries.find(({ id }) => id === 11)).toMatchObject({ kosten: 12.5 })
})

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
async function openPassengers(page: Page, answer: (route: Route, method: string) => Promise<void>, role: 'disponent' | 'admin' = 'disponent') {
  api = await mockApi(page, { signedIn: true, role })
  await page.route(url => /^\/api\/v1\/passengers(\/\d+)?$/.test(url.pathname), route => {
    const method = route.request().method()
    return method === 'GET' ? route.fulfill({ json: people }) : answer(route, method)
  })
  await page.goto('/fahrgastinfos')
}

async function editPassenger(page: Page, name: string) {
  await card(page, name).getByRole('button', { name: 'Details' }).click()
  await page.getByRole('button', { name: 'Bearbeiten' }).click()
  return page.getByRole('dialog', { name: 'Fahrgast bearbeiten' })
}

for (const isNew of [true, false]) {
  test(`the form of ${isNew ? 'a new' : 'a'} passenger waits for the answer`, { tag: '@F13' }, async ({ page }) => {
    const { goOn, allowed } = hold()
    let isRefused = true
    await openPassengers(page, async route => {
      if (!isRefused) return route.fulfill({ json: { ...people[1], ...route.request().postDataJSON() as object, id: isNew ? 3 : 2 } })
      await allowed
      return route.fulfill({ status: 400, json: 'Bitte gib eine gültige E-Mail-Adresse an.' })
    })
    if (isNew) await page.getByRole('button', { name: 'Fahrgast hinzufügen' }).click()
    const dialog = isNew ? page.getByRole('dialog', { name: 'Fahrgast hinzufügen' }) : await editPassenger(page, 'Beispiel')
    const submit = dialog.getByRole('button', { name: isNew ? 'Fahrgast anlegen' : 'Änderungen speichern' })
    await dialog.getByRole('textbox').nth(0).fill('Clara')
    await dialog.getByRole('textbox').nth(1).fill('Neumann')
    await submit.click()

    await expectToStayOpen(page)
    goOn()
    await expect(dialog.getByRole('alert')).toHaveText('Bitte gib eine gültige E-Mail-Adresse an.')
    await expect(dialog.getByRole('textbox').nth(1)).toHaveValue('Neumann')

    isRefused = false
    await submit.click()
    await expect(dialog).toBeHidden()
    await expect(card(page, 'Neumann')).toContainText('Clara')
    await expect(page.getByRole('article').filter({ hasText: 'Beispiel' })).toHaveCount(isNew ? 1 : 0)
  })
}

test('the form of a passenger that is gone says so', { tag: '@F13' }, async ({ page }) => {
  const { goOn, allowed } = hold()
  const sent: string[] = []
  await openPassengers(page, async (route, method) => {
    sent.push(method)
    await allowed
    return route.fulfill({ status: 204 })
  })
  await card(page, 'Musterfrau').getByRole('button', { name: 'Details' }).click()
  await page.getByRole('button', { name: 'Fahrgast löschen' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Fahrgast löschen' }).click()
  await page.getByRole('button', { name: 'Bearbeiten' }).click()
  const dialog = page.getByRole('dialog', { name: 'Fahrgast bearbeiten' })
  goOn()
  await expect(page.getByRole('article', { includeHidden: true }).filter({ hasText: 'Musterfrau' })).toHaveCount(0)
  await dialog.getByRole('button', { name: 'Änderungen speichern' }).click()

  await expect(dialog.getByRole('alert')).toHaveText('Diesen Fahrgast gibt es nicht mehr.')
  expect(sent).toEqual(['DELETE'])
})

// That it is in sight and told is in answersInSight.spec.ts.
test('what happened to a passenger is said until the next form opens', { tag: '@F20' }, async ({ page }) => {
  await openPassengers(page, (route, method) => route.fulfill(method === 'DELETE' ? { status: 204 } : { json: people[0] }))
  const saved = page.getByText('Die Angaben zu Anna Musterfrau wurden gespeichert.')
  const save = async () => {
    await page.getByRole('dialog').getByRole('button', { name: 'Änderungen speichern' }).click()
    await expect(saved).toBeVisible()
  }
  await editPassenger(page, 'Musterfrau')
  await save()
  for (const next of ['Fahrgast hinzufügen', 'Fahrgast löschen', 'Bearbeiten']) {
    await page.getByRole('button', { name: next }).click()
    await expect(saved).toHaveCount(0)
    await page.getByRole('dialog').getByRole('button', { name: 'Abbrechen' }).click()
    await expect(page.getByRole('dialog')).toHaveCount(0)
    await expect(saved).toHaveCount(0)
    await page.getByRole('button', { name: 'Bearbeiten' }).click()
    await save()
  }
})

test('what happened to a target address is said until the next form opens', { tag: '@F20' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true, role: 'disponent' })
  api.targetAddresses.push(targetAddress(501, 'Ärztehaus am Markt'))
  await page.goto('/zieladressen')
  await page.getByRole('button', { name: 'Ärztehaus am Markt auswählen' }).click()
  await page.getByRole('button', { name: 'Bearbeiten' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Änderungen speichern' }).click()
  const saved = page.getByText('Zieladresse „Ärztehaus am Markt“ wurde gespeichert.')
  await expect(saved).toBeVisible()
  for (const next of ['Zieladresse hinzufügen', 'Zieladresse löschen', 'Bearbeiten']) {
    await page.getByRole('button', { name: next }).click()
    await expect(saved).toHaveCount(0)
    await page.getByRole('dialog').getByRole('button', { name: 'Abbrechen' }).click()
    await expect(page.getByRole('dialog')).toHaveCount(0)
    await expect(saved).toHaveCount(0)
    await page.getByRole('button', { name: 'Bearbeiten' }).click()
    await page.getByRole('dialog').getByRole('button', { name: 'Änderungen speichern' }).click()
    await expect(saved).toBeVisible()
  }
})

test('the list of users says once that a profile was deleted, and long enough to read it', { tag: '@F20' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true, role: 'admin' })
  const user = { ...driver, id: 9, isActive: true }
  const remaining = { ...user, id: 10, username: 'bleibt.test', email: 'bleibt@example.invalid' }
  for (const [path, json] of Object.entries({
    '/api/v1/users/9': user, '/api/v1/initiatives/options': initiatives, '/api/v1/roles': [{ id: 3, name: 'fahrer' }],
    '/api/v1/users': { items: [remaining], page: 1, pageSize: 25, totalItems: 1, totalPages: 1 },
  })) await page.route(url => url.pathname === path, route => route.fulfill({ json }))
  await page.clock.install()
  await page.goto('/users/9/profile')
  await page.getByRole('button', { name: 'Profil löschen' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Profil löschen' }).click()

  const deleted = page.getByText('Das Profil von Erika Beispiel wurde gelöscht.')
  await expect(deleted).toBeVisible()
  await page.clock.fastForward(4_000)
  await expect(deleted).toBeVisible()
  await page.clock.fastForward(4_000)
  await expect(deleted).toHaveCount(0)

  await page.reload()
  await expect(page.getByText(remaining.email).filter({ visible: true })).toBeVisible()
  await expect(deleted).toHaveCount(0)
})

test('the list of users no longer shows profiles that are deleted while it is open, and stays as it is otherwise', { tag: '@F20' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true, role: 'admin' })
  let users = ['anna', 'bert', 'clara'].map((name, index) => ({ ...driver, id: 9 + index, isActive: true, vorname: name, username: `${name}.test`, email: `${name}@example.invalid` }))
  const [anna, bert, clara] = users
  const deletions = new Map([anna, bert].map(({ id }) => [id, hold()]))
  for (const user of users) {
    await page.route(url => url.pathname === `/api/v1/users/${user.id}`, async route => {
      if (route.request().method() !== 'DELETE') return route.fulfill({ json: user })
      await deletions.get(user.id)!.allowed
      users = users.filter(({ id }) => id !== user.id)
      await route.fulfill({ status: 204 })
    })
  }
  for (const [path, json] of Object.entries({ '/api/v1/initiatives/options': initiatives, '/api/v1/roles': [{ id: 3, name: 'fahrer' }] })) {
    await page.route(url => url.pathname === path, route => route.fulfill({ json }))
  }
  await page.route(url => url.pathname === '/api/v1/users', route => route.fulfill({ json: { items: users, page: 1, pageSize: 25, totalItems: users.length, totalPages: 1 } }))
  const shown = ({ email }: { email: string }) => page.getByText(email).filter({ visible: true })
  const deleteProfile = async () => {
    await page.getByRole('button', { name: 'Profil löschen' }).click()
    await page.getByRole('dialog').getByRole('button', { name: 'Profil löschen' }).click()
  }

  await page.goto(`/users/${anna.id}/profile`)
  await deleteProfile()
  await page.getByRole('button', { name: 'Zurück zur Rollenverteilung' }).click()
  await expect(shown(clara)).toBeVisible()
  await expect(shown(anna)).toBeVisible()
  await page.getByRole('button', { name: 'Profil anzeigen' }).filter({ visible: true }).nth(1).click()
  await expect(page).toHaveURL(new RegExp(`/users/${bert.id}/profile$`))
  await deleteProfile()

  // The first answer leads to the list, the second one finds it open.
  deletions.get(anna.id)!.goOn()
  await expect(page.getByText(/^Das Profil von anna .* wurde gelöscht\.$/)).toBeVisible()
  await expect(shown(anna)).toHaveCount(0)
  await expect(shown(bert)).toBeVisible()
  const kept = await shown(clara).elementHandle()
  deletions.get(bert.id)!.goOn()
  await expect(page.getByText(/^Das Profil von bert .* wurde gelöscht\.$/)).toBeVisible()
  await expect(shown(bert)).toHaveCount(0)
  await expect(page.getByText('Treffer: 1')).toBeVisible()
  // Not loaded anew: whoever has scrolled down or opened a selection stays there.
  expect(await kept!.evaluate(element => element.isConnected)).toBe(true)
})

test('a new passenger belongs to the initiative the list shows, and is in sight afterwards', { tag: '@F02' }, async ({ page }) => {
  const all = [people[0], { ...people[1], initiativeId: 2, initiativeName: initiatives[1].name }]
  await openPassengers(page, async route => {
    const sent = route.request().postDataJSON() as { initiativeId: number }
    all.push({ ...people[0], ...sent, id: all.length + 1, initiativeName: initiatives.find(({ id }) => id === sent.initiativeId)!.name })
    return route.fulfill({ status: 201, json: all.at(-1) })
  }, 'admin')
  const filter = page.getByLabel('Initiative filtern')
  const search = page.getByLabel('Fahrgäste suchen')
  // A card on a phone, a row on a wide screen.
  const entry = (text: string) => page.getByRole('article').or(page.getByRole('row')).filter({ hasText: text, visible: true })
  const add = async (vorname: string) => {
    await page.getByRole('button', { name: 'Fahrgast hinzufügen' }).click()
    const dialog = page.getByRole('dialog', { name: 'Fahrgast hinzufügen' })
    await dialog.getByLabel('Vorname').fill(vorname)
    await dialog.getByLabel('Nachname').fill('Neumann')
    return { dialog, initiative: dialog.getByLabel('Initiative'), submit: dialog.getByRole('button', { name: 'Fahrgast anlegen' }) }
  }
  await expect(entry('Musterfrau')).toBeVisible()

  // Nobody can tell which one is meant.
  const first = await add('Clara')
  await expect(first.initiative).toHaveValue('')
  await first.submit.click()
  await expect(first.dialog.getByRole('alert')).toHaveText('Bitte eine Initiative auswählen.')
  expect(all).toHaveLength(2)
  await close(page)

  await filter.selectOption('2')
  const second = await add('Dora')
  await expect(second.initiative).toHaveValue('2')
  await second.submit.click()
  await expect(entry('Dora')).toBeVisible()
  await expect(filter).toHaveValue('2')

  await search.fill('Beispiel')
  await page.getByLabel('Status').selectOption('active')
  const third = await add('Emil')
  await third.initiative.selectOption('1')
  await third.submit.click()
  await expect(entry('Emil')).toBeVisible()
  await expect(filter).toHaveValue('')
  await expect(search).toHaveValue('')
  await expect(page.getByLabel('Status')).toHaveValue('all')
  expect(all.slice(2).map(({ vorname, initiativeId }) => [vorname, initiativeId])).toEqual([['Dora', 2], ['Emil', 1]])
})

// Of the vehicles and the passengers: why it cannot be deleted, and somebody else was faster.
for (const [page_, path, button, open] of [
  ['vehicles', '/fahrzeuginfos', 'Fahrzeug löschen', openVehicles],
  ['passengers', '/fahrgastinfos', 'Fahrgast löschen', null],
] as const) {
  for (const status of [409, 404]) {
    const reason = status === 409 ? 'Das geht gerade nicht. Bitte versuche es später noch einmal.' : 'Diesen Eintrag gibt es nicht mehr.'
    test(`${page_}: ${status === 409 ? 'the reason why nothing was deleted is next to the button' : 'what somebody else has deleted leaves the list'}`, { tag: '@F13' }, async ({ page }) => {
      let isGone = false
      if (open) await open(page, async (route, key) => {
        if (key === 'GET vehicles' && isGone) {
          await route.fulfill({ json: [buses[1]] })
          return true
        }
        if (!key.startsWith('DELETE')) return
        isGone = status === 404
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

// Rides or rentals are planned with it: the server names them, and only the second question deletes.
const planned = {
  vehicles: { button: 'Fahrzeug löschen', first: 'Bürgerbus 1', named: 'XX-BB 101: ', deleted: 'Fahrzeug wurde gelöscht.',
    detail: 'Das Fahrzeug ist noch für 3 Fahrten eingeplant. Dort ist danach kein Fahrzeug mehr eingetragen.' },
  passengers: { button: 'Fahrgast löschen', first: 'Musterfrau', named: 'Anna Musterfrau: ', deleted: 'Die Angaben zu Anna Musterfrau wurden gelöscht.',
    detail: 'Der Fahrgast ist noch für 3 Fahrten eingeplant. Dort steht danach „Gelöschter Fahrgast“ ohne Adressen und Telefonnummern.' },
}

async function askToDelete(page: Page, kind: keyof typeof planned, before: () => Promise<void> = async () => {}) {
  const { button, first, detail } = planned[kind]
  const sent: string[] = []
  // The answer to a deletion, or none if it is confirmed.
  const question = async (route: Route) => {
    const { pathname, searchParams } = new URL(route.request().url())
    const isConfirmed = searchParams.get('confirmPlannedRides') === 'true'
    sent.push(`${pathname.split('/').slice(3).join('/')}${isConfirmed ? ' confirmed' : ''}`)
    if (isConfirmed) return false
    await before()
    await route.fulfill({ status: 409, json: { title: 'Noch eingeplant', status: 409, detail, geplanteFahrten: 3 } })
    return true
  }
  if (kind === 'vehicles') await openVehicles(page, async (route, key) => key.startsWith('DELETE') ? question(route) : false)
  else await openPassengers(page, async route => { if (!await question(route)) await route.fulfill({ json: 'Fahrgast wurde deaktiviert und anonymisiert.' }) })
  const entry = page.getByRole('article', { includeHidden: true }).filter({ hasText: first })
  await entry.getByRole('checkbox').or(entry.getByRole('button', { name: 'Details' })).click()
  const ask = async () => {
    await page.getByRole('button', { name: button }).click()
    await page.getByRole('dialog', { name: button }).getByRole('button', { name: button }).click()
  }
  return { sent, entry, ask, question: page.getByRole('dialog', { name: 'Noch eingeplant' }) }
}

for (const kind of ['vehicles', 'passengers'] as const) {
  test(`${kind}: whoever deletes what is still planned is asked again`, { tag: '@F13' }, async ({ page }) => {
    const { sent, entry, ask, question } = await askToDelete(page, kind)
    const { named, detail, deleted } = planned[kind]
    await ask()
    await expect(question).toHaveAccessibleDescription(named + detail)
    await expect(question.getByRole('button', { name: 'Abbrechen' })).toBeFocused()
    await page.keyboard.press('Escape')

    await expect(question).toBeHidden()
    await expect(entry).toHaveCount(1)
    await expect(page.getByRole('alert')).toHaveCount(0)
    expect(sent).toEqual([`${kind}/1`])

    await ask()
    await question.getByRole('button', { name: 'Trotzdem löschen' }).click()
    await expect(page.getByText(deleted)).toBeInViewport({ ratio: 1 })
    await expect(entry).toHaveCount(0)
    await expect(question).toBeHidden()
    expect(sent).toEqual([`${kind}/1`, `${kind}/1`, `${kind}/1 confirmed`])
  })
}

test('the question about planned rides is not answered by a double click on the button before', { tag: '@F13' }, async ({ page }) => {
  const { sent, entry, ask, question } = await askToDelete(page, 'vehicles')
  await ask()
  const { x, y, width, height } = (await question.getByRole('button', { name: 'Trotzdem löschen' }).boundingBox())!
  await page.mouse.move(x + width / 2, y + height / 2)
  // The second click of a double click, which the browser counts wherever it goes.
  await page.mouse.down({ clickCount: 2 })
  await page.mouse.up({ clickCount: 2 })

  await expect(question).toBeVisible()
  await expect(entry).toHaveCount(1)
  expect(sent).toEqual(['vehicles/1'])
})

test('a late question about planned rides belongs to the vehicle that was to be deleted', { tag: '@F13' }, async ({ page }) => {
  const { goOn, allowed } = hold()
  const { sent, entry, ask, question } = await askToDelete(page, 'vehicles', () => allowed)
  await ask()
  await card(page, 'Bürgerbus 2').getByRole('checkbox').check()
  goOn()
  await expect(question).toContainText('XX-BB 101')
  await question.getByRole('button', { name: 'Trotzdem löschen' }).click()

  await expect(entry).toHaveCount(0)
  await expect(card(page, 'Bürgerbus 2').getByRole('checkbox')).toBeChecked()
  expect(sent).toEqual(['vehicles/1', 'vehicles/1 confirmed'])
})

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

// Without loading the page again, as somebody goes on working.
async function goTo(page: Page, name: string) {
  await page.getByRole('button', { name: 'Navigation öffnen' }).click()
  await page.getByRole('navigation', { name: 'Seiten' }).getByRole('button', { name, exact: true }).click()
}

for (const deleted of ['here', 'here, although the list does not load after that', 'by somebody else', 'by somebody else, which only the calendar notices']) {
  test(`the calendar leaves an initiative that was deleted ${deleted}`, { tag: '@F14' }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'admin' })
    let existing = initiatives.map(({ id, name }) => ({ id, name, beschreibung: null, angelegtAm: '2026-11-05T00:00:00Z', geaendertAm: null }))
    const remove = () => { existing = existing.filter(({ id }) => id !== 2) }
    let isListBroken = false
    await page.route(url => url.pathname === '/api/v1/admin/initiatives', route =>
      isListBroken ? route.fulfill({ status: 500, json: 'Die Initiativen konnten gerade nicht geladen werden.' }) : route.fulfill({ json: existing }))
    await page.route(url => url.pathname === '/api/v1/admin/initiatives/2/delete-preview', route => route.fulfill({ json: {
      initiativeId: 2, initiativeName: initiatives[1].name, canDelete: true, isDefault: false, reason: null,
      affected: { users: 0, vehicles: 0, maintenanceRecords: 0, damageReports: 0, rides: 0, passengers: 0, rideSegments: 0, notices: 0, rentalRequests: 0, blockedPeriods: 0, targetAddresses: 0 },
    } }))
    await page.route(url => url.pathname === '/api/v1/admin/initiatives/2', route => {
      remove()
      isListBroken = deleted.includes('does not load')
      return route.fulfill({ status: 204 })
    })
    const asked: (string | null)[] = []
    await page.route(url => url.pathname === '/api/v1/rides', route => {
      asked.push(new URL(route.request().url()).searchParams.get('initiativeId'))
      return asked.at(-1) === '1' ? route.fallback() : route.fulfill({ json: [] })
    })
    await page.goto('/dashboard')
    const initiative = page.getByRole('combobox', { name: /^Initiative/ })
    await initiative.selectOption('2')
    await expect.poll(() => asked.at(-1)).toBe('2')

    const isOwn = deleted.startsWith('here')
    const isUnseen = deleted.includes('only the calendar')
    if (!isOwn && !isUnseen) remove()
    await goTo(page, 'Initiativen')
    if (isOwn) {
      await page.getByRole('button', { name: 'Löschen', exact: true }).filter({ visible: true }).nth(1).click()
      const dialog = page.getByRole('dialog', { name: 'Initiative löschen' })
      await dialog.getByRole('button', { name: 'Löschen', exact: true }).click()
      await expect(dialog).toBeHidden()
    }
    await expect(page.getByRole('button', { name: 'Bearbeiten', exact: true }).filter({ visible: true })).toHaveCount(isListBroken ? 0 : existing.length)
    isListBroken = false
    if (isUnseen) remove()
    await goTo(page, 'Dashboard')

    await expect(initiative).toHaveValue('1')
    await expect.poll(() => asked.at(-1)).toBe('1')
  })
}

test('after an initiative is deleted the other pages go on with the own one, too', { tag: '@F14' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true, role: 'admin' })
  const me = { ...driver, activeRole: 'admin', roles: ['admin'], initiative: initiatives[1] }
  let existing = [...initiatives, { id: 3, name: 'Testinitiative Süd' }].map(({ id, name }) => ({ id, name, beschreibung: null, angelegtAm: '2026-11-05T00:00:00Z', geaendertAm: null }))
  await page.route(url => url.pathname === '/api/v1/users/me', route => route.fulfill({ json: me }))
  await page.route(url => url.pathname === '/api/v1/admin/initiatives', route => route.fulfill({ json: existing }))
  await page.route(url => url.pathname === '/api/v1/admin/initiatives/3/delete-preview', route => route.fulfill({ json: {
    initiativeId: 3, initiativeName: 'Testinitiative Süd', canDelete: true, isDefault: false, reason: null,
    affected: { users: 0, vehicles: 0, maintenanceRecords: 0, damageReports: 0, rides: 0, passengers: 0, rideSegments: 0, notices: 0, rentalRequests: 0, blockedPeriods: 0, targetAddresses: 0 },
  } }))
  await page.route(url => url.pathname === '/api/v1/admin/initiatives/3', route => {
    existing = existing.filter(({ id }) => id !== 3)
    return route.fulfill({ status: 204 })
  })
  const asked: (string | null)[] = []
  await page.route(url => url.pathname === '/api/v1/drivers', route => {
    asked.push(new URL(route.request().url()).searchParams.get('initiativeId'))
    return route.fulfill({ json: [] })
  })
  await page.goto('/dashboard')
  await page.getByRole('combobox', { name: /^Initiative/ }).selectOption('3')
  await expect.poll(() => asked.at(-1)).toBe('3')

  await goTo(page, 'Initiativen')
  await page.getByRole('button', { name: 'Löschen', exact: true }).filter({ visible: true }).nth(2).click()
  const dialog = page.getByRole('dialog', { name: 'Initiative löschen' })
  await dialog.getByRole('button', { name: 'Löschen', exact: true }).click()
  await expect(dialog).toBeHidden()
  asked.length = 0
  await goTo(page, 'Fahrerinfos')
  await expect.poll(() => [...new Set(asked)]).toEqual(['2'])
  await goTo(page, 'Dashboard')
  await expect(page.getByRole('combobox', { name: /^Initiative/ })).toHaveValue('2')
})

test('admins who move themselves go on with their new initiative', { tag: '@F14' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true, role: 'admin' })
  const me = { ...driver, activeRole: 'admin', roles: ['admin'] }
  await page.route(url => url.pathname === '/api/v1/users/me', route => route.fulfill({ json: me }))
  await page.route(url => url.pathname === '/api/v1/initiatives/options', route => route.fulfill({ json: initiatives }))
  await page.route(url => url.pathname === '/api/v1/roles', route => route.fulfill({ json: [{ id: 1, name: 'Admin' }] }))
  await page.route(url => url.pathname === '/api/v1/users', route =>
    route.fulfill({ json: { items: [me], page: 1, pageSize: 25, totalItems: 1, totalPages: 1 } }))
  await page.route(url => url.pathname === `/api/v1/users/${driver.id}/initiative`, route => {
    me.initiative = initiatives[1]
    return route.fulfill({ json: me.initiative })
  })
  await page.goto('/rollenverteilung')
  const saved = page.waitForResponse(response => response.url().endsWith('/initiative'))
  await page.getByLabel(`Initiative von ${driver.username}`).filter({ visible: true }).selectOption('2')
  await saved

  await goTo(page, 'Dashboard')
  await expect(page.getByRole('combobox', { name: /^Initiative(?! von)/ })).toHaveValue('2')
  await goTo(page, 'Fahrzeuginfos')
  await page.getByRole('button', { name: 'Fahrzeug hinzufügen' }).first().click()
  await expect(page.getByRole('dialog', { name: 'Fahrzeug hinzufügen' }).getByLabel('Initiative')).toHaveValue('2')
})

// The server reads the initiative of a driver from the login. With the one from before nobody could take over a ride there.
test('admins who move themselves get a login for their new initiative, and stay signed in if that fails', { tag: '@F18' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true, role: 'admin' })
  const me = { ...driver, activeRole: 'admin', roles: ['admin', 'fahrer'] }
  const askedWith: (string | undefined)[] = []
  let [logins, isDown] = [0, false]
  await page.route(url => url.pathname === '/api/v1/auth/refresh', route =>
    isDown ? route.fulfill({ status: 500 }) : route.fulfill({ json: { token: `login-${++logins}` } }))
  await page.route(url => url.pathname === '/api/v1/users/me', route => {
    askedWith.push(route.request().headers().authorization)
    return route.fulfill({ json: me })
  })
  for (const [path, json] of Object.entries({ '/api/v1/initiatives/options': initiatives, '/api/v1/roles': [{ id: 1, name: 'Admin' }], '/api/v1/users': { items: [me], page: 1, pageSize: 25, totalItems: 1, totalPages: 1 } })) {
    await page.route(url => url.pathname === path, route => route.fulfill({ json }))
  }
  await page.route(url => url.pathname === `/api/v1/users/${driver.id}/initiative`, route => {
    me.initiative = initiatives.find(({ id }) => id === route.request().postDataJSON().initiativeId)!
    return route.fulfill({ json: me.initiative })
  })
  await page.goto('/rollenverteilung')
  const own = page.getByLabel(`Initiative von ${driver.username}`).filter({ visible: true })
  await expect(own).toBeEnabled()
  askedWith.length = 0

  await own.selectOption('2')
  await expect.poll(() => askedWith).toEqual(['Bearer login-2'])

  isDown = true
  await own.selectOption('1')
  await expect.poll(() => askedWith).toEqual(['Bearer login-2', 'Bearer login-2'])
  await goTo(page, 'Dashboard')
  await expect(page.getByRole('combobox', { name: /^Initiative(?! von)/ })).toHaveValue('1')
})

test('the change log can be narrowed to each kind of master data', { tag: '@F14' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true, role: 'admin' })
  const asked: (string | null)[] = []
  await page.route(url => url.pathname === '/api/v1/admin/audit-logs', route => {
    asked.push(new URL(route.request().url()).searchParams.get('entityType'))
    return route.fulfill({ json: { items: [], page: 1, pageSize: 25, totalCount: 0 } })
  })
  await page.goto('/admin/audit-logs')

  for (const [label, entityType] of [
    ['Stammgäste', 'Passenger'], ['Zieladressen', 'TargetAddress'], ['Fahrzeuge', 'Vehicle'], ['Wartungen', 'Maintenance'], ['Schäden', 'Damage'],
    ['Seiten', 'SitePage'], ['Footer-Links', 'FooterLink'], ['Serien', 'RideSeries'], ['Einstellungen', 'SystemSettings'], ['Löschläufe', 'Retention'],
    ['Abwesenheiten', 'DriverAbsence'], ['Dienstzeiten', 'DriverDutyTime'], ['Mitteilungen', 'AdminNotification'], ['Mailvorlagen', 'EmailTemplate'],
  ]) {
    await page.getByLabel('Bereich').selectOption({ label })
    await expect.poll(() => asked.at(-1)).toBe(entityType)
  }
  // The search finds only this.
  await expect(page.getByLabel('Audit-Logs durchsuchen')).toHaveAttribute('placeholder', 'Person, Initiative oder Nummer suchen ...')
})

// Answers with one entry to a search and with two without one. before is asked first and may wait.
async function openChangeLog(page: Page, before: (search: string) => Promise<void> = async () => {}) {
  api = await mockApi(page, { signedIn: true, role: 'admin' })
  const asked: string[] = []
  const entry = (id: number) => ({ id, timestampUtc: '2026-12-01T10:00:00Z', action: 'Updated', entityType: 'Passenger', entityId: `${id}`, result: 'Success' })
  await page.route(url => url.pathname === '/api/v1/admin/audit-logs', async route => {
    const search = new URL(route.request().url()).searchParams.get('search') ?? ''
    asked.push(search)
    await before(search)
    const items = search ? [entry(1)] : [entry(1), entry(2)]
    return route.fulfill({ json: { items, page: 1, pageSize: 25, totalCount: items.length } })
  })
  await page.goto('/admin/audit-logs')
  await expect(page.getByText('2 Einträge', { exact: true })).toBeVisible()
  return { asked, search: page.getByLabel('Audit-Logs durchsuchen'), loading: page.getByText('Lade Audit-Logs ...') }
}

const isSearchFor = (text: string) => (response: Response) => new URL(response.url()).searchParams.get('search') === text

test('an old search of the change log does not replace the list after it', { tag: '@F14' }, async ({ page }) => {
  const { goOn, allowed } = hold()
  const { asked, search } = await openChangeLog(page, async text => { if (text) await allowed })
  await search.fill('Müller')
  await expect.poll(() => asked.at(-1)).toBe('Müller')
  await search.fill('')
  await expect(page.getByText('2 Einträge', { exact: true })).toBeVisible()

  const answered = page.waitForResponse(isSearchFor('Müller'))
  goOn()
  await (await answered).finished()
  await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))))
  await expect(page.getByText('2 Einträge', { exact: true })).toBeVisible()
})

test('the change log says that it is loading until the answer to the last search is there', { tag: '@F14' }, async ({ page }) => {
  const first = hold()
  const last = hold()
  const { asked, search, loading } = await openChangeLog(page, async text => { if (text) await (text === 'M' ? first : last).allowed })
  await search.fill('M')
  await expect.poll(() => asked.at(-1)).toBe('M')
  await search.fill('Müller')
  const answered = page.waitForResponse(isSearchFor('M'))
  first.goOn()
  await (await answered).finished()
  await expect.poll(() => asked.at(-1)).toBe('Müller')
  await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))))
  await expect(loading).toBeVisible()
  await expect(page.getByRole('row')).toHaveCount(0)

  last.goOn()
  await expect(page.getByText('1 Eintrag', { exact: true })).toBeVisible()
  await expect(loading).toHaveCount(0)
})

// The server reads the whole log for every search.
test('the change log is not searched for every single letter', { tag: '@F14' }, async ({ page }) => {
  await page.clock.install()
  const { asked, search } = await openChangeLog(page)
  await page.clock.pauseAt(Date.now() + 60_000)
  const before = asked.length

  await search.pressSequentially('Müller')
  await page.clock.runFor(300)
  await expect(page.getByText('1 Eintrag', { exact: true })).toBeVisible()
  expect(asked.slice(before)).toEqual(['Müller'])

  // Enter does not wait, and the search does not run a second time after it.
  await search.pressSequentially(' A')
  await search.press('Enter')
  await expect.poll(() => asked.slice(before)).toEqual(['Müller', 'Müller A'])
  await page.clock.runFor(1000)
  await expect(page.getByText('1 Eintrag', { exact: true })).toBeVisible()
  expect(asked.slice(before)).toEqual(['Müller', 'Müller A'])

  // A filter counts at once.
  await page.getByLabel('Bereich').selectOption({ label: 'Fahrzeuge' })
  await expect.poll(() => asked.slice(before)).toEqual(['Müller', 'Müller A', 'Müller A'])
})

test('an entry without an account does not claim that the application made the change', { tag: '@F14' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true, role: 'admin' })
  const entry = { id: 7, timestampUtc: '2026-12-01T10:00:00Z', action: 'Deleted', entityType: 'Passenger', entityId: '3', initiativeName: 'Testinitiative', result: 'Success' }
  await page.route(url => url.pathname === '/api/v1/admin/audit-logs', route => route.fulfill({ json: { items: [entry], page: 1, pageSize: 25, totalCount: 1 } }))
  await page.route(url => url.pathname === '/api/v1/admin/audit-logs/7', route => route.fulfill({ json: { ...entry, metadata: {} } }))
  await page.goto('/admin/audit-logs')

  await expect(page.getByRole('row').filter({ hasText: 'Passenger #3' })).toContainText('Ohne Konto')
  await page.getByRole('button', { name: 'Details öffnen' }).click()
  await expect(page.getByRole('dialog', { name: 'Deleted' })).toContainText('Ohne Konto')
})

test('a failed action does not look like a successful one in the change log', { tag: '@F14' }, async ({ page }) => {
  api = await mockApi(page, { signedIn: true, role: 'admin' })
  // The server writes the results of the different areas in more than one way.
  const results = ['Success', 'success', 'failed', 'failure', 'retry', 'cancelled']
  const items = results.map((result, index) => ({ id: index + 1, timestampUtc: '2026-12-01T10:00:00Z', action: 'login', entityType: 'Benutzer', entityId: `${index + 1}`, result }))
  await page.route(url => url.pathname === '/api/v1/admin/audit-logs', route => route.fulfill({ json: { items, page: 1, pageSize: 25, totalCount: items.length } }))
  await page.goto('/admin/audit-logs')

  const colorOf = (index: number) => page.getByRole('row').filter({ hasText: `Benutzer #${index + 1}` }).getByText(results[index], { exact: true })
    .evaluate(badge => { const { color, backgroundColor } = getComputedStyle(badge); return `${color} on ${backgroundColor}` })
  await expect(page.getByRole('row')).toHaveCount(results.length + 1)
  const [success, sameSuccess, failed, failure, retry, cancelled] = await Promise.all(results.map((_, index) => colorOf(index)))

  expect(sameSuccess).toBe(success)
  expect(failure).toBe(failed)
  expect(cancelled).toBe(retry)
  expect(new Set([success, failed, retry]).size, 'successful, failed and unfinished differ').toBe(3)
  await expect(page.getByRole('row').filter({ hasText: 'Benutzer #3' }).getByText('failed', { exact: true })).toHaveClass(/\bbg-rose-50\b/)
})

// Every field says what it is, and a key pressed by mistake does not throw away what was entered.
for (const kind of ['vehicle', 'passenger'] as const) {
  test(`the form of a ${kind} names its fields and stays open`, { tag: '@F20' }, async ({ page }) => {
    if (kind === 'vehicle') await openVehicles(page)
    else await openPassengers(page, async route => route.fulfill({ status: 500 }))
    await page.getByRole('button', { name: kind === 'vehicle' ? 'Fahrzeug hinzufügen' : 'Fahrgast hinzufügen' }).first().click()
    const dialog = page.getByRole('dialog')
    const fields = kind === 'vehicle'
      ? { textbox: ['Kennzeichen', 'Bezeichnung', 'Kilometerstand', 'Betriebsaufnahme', 'Status', 'Bemerkung'], spinbutton: ['Kapazität'], combobox: ['Initiative'] }
      : { textbox: ['Vorname', 'Nachname', 'Adresse', 'E-Mail', 'Telefonnummer', 'Festnetznummer', 'Handynummer', 'Letzte Nutzung', 'Initiative', 'Hinweise', 'Bemerkungen'], combobox: ['Aktiv'] }
    for (const [role, labels] of Object.entries(fields)) {
      await expect(dialog.getByRole(role as 'textbox')).toHaveCount(labels.length)
      for (const name of labels) await expect(dialog.getByRole(role as 'textbox', { name, exact: true })).toBeVisible()
    }

    const second = dialog.getByRole('textbox', { name: fields.textbox[1], exact: true })
    await second.fill('Schon getippt')
    await second.press('Escape')
    await expect(second).toHaveValue('Schon getippt')
    await dialog.getByRole('button', { name: 'Abbrechen' }).click()
    await expect(dialog).toBeHidden()
  })
}

test('saving a vehicle keeps what was begun in its other tabs', { tag: '@F13' }, async ({ page }) => {
  const { sent } = await openVehicles(page)
  const dialog = await editVehicle(page, 1, 'Sperrzeiten')
  await dialog.getByLabel('Grund').fill('Werkstatt')
  await dialog.getByRole('button', { name: 'Wartungen' }).click()
  await fillEntry(page, kinds[0], 'Werkstatt Süd')
  await dialog.getByRole('button', { name: 'Stammdaten' }).click()
  await dialog.getByRole('textbox').nth(1).fill('Umbenannt')
  await dialog.getByRole('button', { name: 'Änderungen speichern' }).click()

  // The vehicle is saved, and the dialog goes on with the first of them.
  const notice = dialog.getByRole('alert')
  await expect(notice).toHaveText('Das Fahrzeug ist gespeichert. Noch nicht gespeichert: Wartung, Sperrzeit.')
  await expect(notice).toBeInViewport({ ratio: 1 })
  await expect(dialog.locator(':focus').or(dialog.and(page.locator(':focus')))).toHaveCount(1)
  // Backwards too, the keyboard does not get behind the dialog.
  await page.keyboard.press('Shift+Tab')
  await expect(dialog.locator(':focus')).toHaveCount(1)
  expect(sent).toEqual(['PUT vehicles/1'])
  await expect(dialog.locator('form').filter({ visible: true }).locator('input[type=text]').nth(1)).toHaveValue('Werkstatt Süd')
  await dialog.getByRole('button', { name: 'Wartung anlegen' }).click()
  await expect(dialog.getByRole('status')).toHaveText('Wartung wurde erfolgreich angelegt.')
  await expect(notice).toHaveText('Das Fahrzeug ist gespeichert. Noch nicht gespeichert: Sperrzeit.')
  await dialog.getByRole('button', { name: 'Sperrzeiten' }).click()
  await expect(dialog.getByLabel('Grund')).toHaveValue('Werkstatt')
  await dialog.getByLabel('Grund').fill('')
  await expect(notice).toHaveCount(0)
  // The times of a whole day are not shown and do not count.
  await dialog.getByRole('checkbox', { name: 'Ganztägig' }).uncheck()
  await dialog.getByLabel('Uhrzeit von: Stunde').selectOption('09')
  await expect(notice).toBeVisible()
  await dialog.getByRole('checkbox', { name: 'Ganztägig' }).check()
  await expect(notice).toHaveCount(0)

  // With nothing left, saving closes the dialog as before. A damage opened, but not changed, is nothing.
  await dialog.getByRole('button', { name: 'Schäden' }).click()
  await dialog.getByRole('button', { name: /^Bearbeiten: / }).click()
  await dialog.getByRole('button', { name: 'Stammdaten' }).click()
  await dialog.getByRole('button', { name: 'Änderungen speichern' }).click()
  await expect(dialog).toBeHidden()
  await expect(page.getByText('Fahrzeug wurde erfolgreich gespeichert.')).toBeVisible()
  await expect(card(page, 'Umbenannt')).toHaveCount(1)
})

test('a damage that was changed stays when the vehicle is saved', { tag: '@F13' }, async ({ page }) => {
  await openVehicles(page)
  const dialog = await editVehicle(page, 1, 'Schäden')
  await dialog.getByRole('button', { name: /^Bearbeiten: / }).click()
  await dialog.getByLabel('Status').selectOption('Behoben')
  await dialog.getByRole('button', { name: 'Stammdaten' }).click()
  await dialog.getByRole('button', { name: 'Änderungen speichern' }).click()
  await expect(dialog.getByRole('alert')).toHaveText('Das Fahrzeug ist gespeichert. Noch nicht gespeichert: Schaden.')
  await expect(dialog.getByLabel('Status')).toHaveValue('Behoben')
  await dialog.getByRole('button', { name: 'Neuer Schaden' }).click()
  await expect(dialog.getByRole('alert')).toHaveCount(0)
})

// What was typed after sending would be neither in the request nor in the message.
test('nothing changes in the dialog of a vehicle while it is saved', { tag: '@F13' }, async ({ page }) => {
  const { goOn, allowed } = hold()
  await openVehicles(page, async (route, key) => {
    if (key !== 'PUT vehicles/1') return
    await allowed
    await route.fulfill({ status: 400, json: 'Dieses Kennzeichen gibt es schon.' })
    return true
  })
  const dialog = await editVehicle(page, 1)
  const name = dialog.getByRole('textbox', { name: 'Bezeichnung', exact: true })
  await name.fill('Umbenannt')
  await name.press('Enter')
  for (const tab of ['Stammdaten', 'Wartungen', 'Schäden', 'Sperrzeiten']) await expect(dialog.getByRole('button', { name: tab })).toBeDisabled()
  await expect(name).toBeDisabled()
  // The only one left for the keyboard.
  for (const key of ['Shift+Tab', 'Tab']) {
    await page.keyboard.press(key)
    await expect(dialog.getByRole('button', { name: 'Speichern...' })).toBeFocused()
  }
  goOn()

  await expect(dialog.getByRole('alert')).toHaveText('Dieses Kennzeichen gibt es schon.')
  await expect(dialog.getByRole('button', { name: 'Änderungen speichern' })).toBeFocused()
  await expect(name).toHaveValue('Umbenannt')
  await expect(name).toBeEnabled()
  await expect(dialog.getByRole('button', { name: 'Wartungen' })).toBeEnabled()
})
