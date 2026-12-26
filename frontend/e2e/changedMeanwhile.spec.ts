import { expect, test, type Locator, type Page } from '@playwright/test'

import { findSqueezedText } from './layout'
import { mockApi, type MockApi } from './mockApi'

// Two people have the same form open. Whoever saves later is told what the other one has changed, keeps the own
// entries and saves again. Rides have the same, see mobile.spec.ts.

let api: MockApi

test.afterEach(() => {
  expect(api.unhandled, 'every request of the page is answered by the mock').toEqual([])
})

type Entry = Record<string, unknown> & { id: number }

type Kind = {
  name: string
  url: string
  path: string
  entry: Entry
  open: (page: Page) => Promise<Locator>
  // The field that is changed here and by somebody else, and one that only the other one changes.
  both: { label: string; key: string }
  theirs: { label: string; key: string; text: string }
  changed: string
}

const initiative = { initiativeId: 1, initiativeName: 'Testinitiative' }

const kinds: Kind[] = [
  {
    name: 'passenger', url: '/fahrgastinfos', path: '/api/v1/passengers',
    entry: { id: 1, vorname: 'Anna', nachname: 'Musterfrau', adresse: 'Testweg 1', hinweise: null, aktiv: true, ...initiative },
    async open(page) {
      await page.getByRole('article').filter({ hasText: 'Musterfrau' }).getByRole('button', { name: 'Details' }).click()
      await page.getByRole('button', { name: 'Bearbeiten' }).click()
      return page.getByRole('dialog', { name: 'Fahrgast bearbeiten' })
    },
    both: { label: 'Hinweise', key: 'hinweise' }, theirs: { label: 'Adresse', key: 'adresse', text: 'Neuer Weg 2' },
    changed: 'Dieser Fahrgast wurde inzwischen geändert.',
  },
  {
    name: 'target address', url: '/zieladressen', path: '/api/v1/target-addresses',
    entry: { id: 1, bezeichnung: 'Testklinik', adresse: 'Testweg 1', hinweise: null, ...initiative },
    async open(page) {
      await page.getByRole('article').filter({ hasText: 'Testklinik' }).getByRole('button').click()
      await page.getByRole('button', { name: 'Bearbeiten', exact: true }).click()
      return page.getByRole('dialog', { name: 'Zieladresse bearbeiten' })
    },
    both: { label: 'Hinweise', key: 'hinweise' }, theirs: { label: 'Adresse', key: 'adresse', text: 'Neuer Weg 2' },
    changed: 'Diese Zieladresse wurde inzwischen geändert.',
  },
  {
    name: 'vehicle', url: '/fahrzeuginfos', path: '/api/v1/vehicles',
    entry: {
      id: 1, kennzeichen: 'XX-BB 101', bezeichnung: 'Bürgerbus 1', kapazitaet: 8, kilometerstand: 1000, betriebsaufnahme: '2024-01-01T00:00:00', bemerkung: null,
      status: 'Aktiv', aktiv: true, letzteWartung: null, naechsteWartung: null, offeneSchaeden: 0, ...initiative,
    },
    async open(page) {
      await page.getByRole('article').filter({ hasText: 'Bürgerbus 1' }).getByRole('checkbox').check()
      await page.getByRole('button', { name: 'Daten bearbeiten' }).click()
      return page.getByRole('dialog', { name: 'Fahrzeugdaten bearbeiten' })
    },
    both: { label: 'Bemerkung', key: 'bemerkung' }, theirs: { label: 'Status', key: 'status', text: 'In der Werkstatt' },
    changed: 'Dieses Fahrzeug wurde inzwischen geändert.',
  },
  {
    name: 'driver', url: '/fahrerinfos', path: '/api/v1/drivers',
    entry: { id: 7, telefonnummer: null, strasse: 'Testweg 1', postleitzahl: '00000', ort: 'Testort', bemerkung: null },
    async open(page) {
      await page.getByRole('checkbox', { name: 'Erika Beispiel auswählen' }).check()
      await page.getByRole('button', { name: 'Bearbeiten', exact: true }).click()
      return page.getByRole('dialog', { name: /^Profil von/ })
    },
    both: { label: 'Bemerkung', key: 'bemerkung' }, theirs: { label: 'Ort', key: 'ort', text: 'Neustadt' },
    changed: 'Diese Angaben wurden inzwischen geändert.',
  },
]
const [passenger, targetAddress, vehicle, driver] = kinds

// The page with one entry. As on the server, a change has to name the version it is based on.
async function openPage(page: Page, kind: Kind, isLoading: () => boolean = () => true) {
  api = await mockApi(page, { signedIn: true, role: 'disponent' })
  const stored = structuredClone(kind.entry)
  let count = 1
  const sent: Entry[] = []
  const withVersion = () => ({ ...stored, version: `Stand ${count}` })
  await page.route(url => url.pathname === '/api/v1/initiatives/options', route => route.fulfill({ json: [{ id: 1, name: 'Testinitiative' }] }))
  await page.route(url => /^\/api\/v1\/vehicles\/1\/(maintenance|damages)$/.test(url.pathname), route => route.fulfill(route.request().method() === 'GET'
    ? { json: [] }
    : { status: 201, json: { id: 11, fahrzeugId: 1, initiativeId: 1, naechsterTermin: null, ...route.request().postDataJSON() as object } }))
  await page.route(url => url.pathname === kind.path || url.pathname === `${kind.path}/${stored.id}`, async route => {
    if (route.request().method() === 'PUT') {
      const { version, ...form } = route.request().postDataJSON() as Entry
      sent.push({ ...form, version } as Entry)
      if (version !== withVersion().version) {
        return route.fulfill({ status: 409, contentType: 'application/problem+json', json: { title: 'Angaben inzwischen geändert', detail: kind.changed, inzwischenGeaendert: true } })
      }
      Object.assign(stored, form)
      count++
      if (kind === driver) return route.fallback()
      return route.fulfill({ json: withVersion() })
    }
    // The drivers come from the mock. Their form loads the profile.
    if (kind === driver) return route.fallback()
    if (!isLoading()) return route.abort()
    return route.fulfill({ json: new URL(route.request().url()).pathname === kind.path ? [withVersion()] : withVersion() })
  })
  if (kind === driver) {
    await page.route(url => /^\/api\/v1\/users\/\d+$/.test(url.pathname), async route => {
      if (!isLoading()) return route.abort()
      const { version } = withVersion()
      return route.fulfill({ json: { ...stored, id: 2, username: 'fahrer', email: 'fahrer@example.org', aktiv: true, roles: ['Fahrer'], fahrer: { id: 7, bemerkung: stored.bemerkung, aktiv: true, version } } })
    })
  }
  await page.goto(kind.url)
  return {
    sent, stored,
    bySomebodyElse(changes: Record<string, unknown>) {
      Object.assign(stored, changes)
      count++
    },
  }
}

const save = (dialog: Locator) => dialog.getByRole('button', { name: /speichern/i }).click()
const field = (dialog: Locator, { label }: { label: string }) => dialog.getByRole('textbox', { name: label })

for (const kind of kinds) {
  test(`${kind.name}: whoever saves later keeps the own entries and overwrites nothing unseen`, { tag: '@F13' }, async ({ page }) => {
    // The smallest phone, where the hint must not take the place of the form or its buttons.
    await page.setViewportSize({ width: 320, height: 568 })
    const { sent, stored, bySomebodyElse } = await openPage(page, kind)
    const dialog = await kind.open(page)
    await field(dialog, kind.both).fill('Von mir')
    bySomebodyElse({ [kind.both.key]: 'Von jemand anderem', [kind.theirs.key]: kind.theirs.text })
    await save(dialog)

    const notice = dialog.getByRole('alert')
    await expect(notice).toContainText(`${kind.changed} Der aktuelle Stand ist geladen, deine Eingaben sind noch da. Bitte prüfe alles und speichere noch einmal.`)
    await expect(notice).toContainText(`Neu im Formular: ${kind.theirs.label}`)
    await expect(notice.getByRole('listitem')).toHaveText([`${kind.both.label}: Von jemand anderem`])
    await expect(notice).toBeFocused()
    await expect(notice.getByText(kind.changed)).toBeInViewport({ ratio: 1 })
    await expect(dialog.getByRole('button', { name: /speichern/i })).toBeInViewport({ ratio: 1 })
    expect(await findSqueezedText(page)).toEqual([])
    await expect(field(dialog, kind.both)).toHaveValue('Von mir')
    await expect(field(dialog, kind.theirs)).toHaveValue(kind.theirs.text)
    await page.keyboard.press('Tab')
    await expect(dialog.locator(':focus')).toBeInViewport({ ratio: 1 })
    expect(stored[kind.both.key]).toBe('Von jemand anderem')

    await save(dialog)
    await expect(dialog).toBeHidden()
    expect(stored).toMatchObject({ [kind.both.key]: 'Von mir', [kind.theirs.key]: kind.theirs.text })
    expect(sent.map(({ version }) => version)).toEqual(['Stand 1', 'Stand 2'])
  })

  // For example when the answer got lost on the way.
  test(`${kind.name}: what is saved already is not asked for again`, { tag: '@F13' }, async ({ page }) => {
    const { bySomebodyElse } = await openPage(page, kind)
    const dialog = await kind.open(page)
    await field(dialog, kind.both).fill('Von mir')
    bySomebodyElse({ [kind.both.key]: 'Von mir' })
    await save(dialog)

    const notice = dialog.getByRole('alert')
    await expect(notice).toHaveText(`${kind.changed} Der aktuelle Stand ist geladen. Was du hier bisher geändert hast, steht schon darin.`)
    await expect(field(dialog, kind.both)).toHaveValue('Von mir')
  })

  test(`${kind.name}: without the current state the entries stay, and saving tries again`, { tag: '@F13' }, async ({ page }) => {
    let isLoading = true
    const { bySomebodyElse } = await openPage(page, kind, () => isLoading)
    const dialog = await kind.open(page)
    await field(dialog, kind.both).fill('Von mir')
    bySomebodyElse({ [kind.theirs.key]: kind.theirs.text })
    isLoading = false
    await save(dialog)

    await expect(dialog.getByRole('alert')).toHaveText(`${kind.changed} Der aktuelle Stand konnte nicht geladen werden. Bitte versuche es noch einmal.`)
    await expect(field(dialog, kind.both)).toHaveValue('Von mir')

    isLoading = true
    await save(dialog)
    await expect(dialog.getByRole('alert')).toContainText('deine Eingaben sind noch da')
    await expect(field(dialog, kind.theirs)).toHaveValue(kind.theirs.text)
  })

  test(`${kind.name}: on a very low screen the hint is read from its start, also a long one`, { tag: '@F13' }, async ({ page }) => {
    await page.setViewportSize({ width: 667, height: 320 })
    const { bySomebodyElse } = await openPage(page, kind)
    const dialog = await kind.open(page)
    await field(dialog, kind.both).fill('Von mir')
    bySomebodyElse({ [kind.both.key]: 'Ein langer Text. '.repeat(56) })
    await save(dialog)

    await expect.poll(() => dialog.getByRole('alert').evaluate(notice => {
      const { left, top } = notice.getBoundingClientRect()
      return notice.contains(document.elementFromPoint(left + 20, top + 4))
    })).toBe(true)
  })

  test(`${kind.name}: nothing changes in the form while it is being saved`, { tag: '@F13' }, async ({ page }) => {
    await openPage(page, kind)
    let answer = () => {}
    const isAnswered = new Promise<void>(resolve => { answer = resolve })
    await page.route(url => url.pathname === `${kind.path}/${kind.entry.id}`, async route => {
      if (route.request().method() === 'PUT') await isAnswered
      return route.fallback()
    })
    const dialog = await kind.open(page)
    await field(dialog, kind.theirs).fill(kind.theirs.text)
    await field(dialog, kind.theirs).press('Enter')

    await expect(field(dialog, kind.both)).toBeDisabled()
    await expect(dialog.getByRole('button', { name: /speicher/i })).toBeFocused()
    answer()
    await expect(dialog).toBeHidden()
  })
}

// The second click would save over what the hint is about, before anybody can read it.
test('a double click does not save past the hint', { tag: '@F13' }, async ({ page }) => {
  const { sent, stored, bySomebodyElse } = await openPage(page, passenger)
  const dialog = await passenger.open(page)
  await field(dialog, passenger.both).fill('Von mir')
  bySomebodyElse({ hinweise: 'Von jemand anderem' })
  const { x, y, width, height } = (await dialog.getByRole('button', { name: 'Änderungen speichern' }).boundingBox())!
  await page.mouse.click(x + width / 2, y + height / 2)
  await page.waitForTimeout(200)
  await page.mouse.click(x + width / 2, y + height / 2)

  await expect(dialog.getByRole('button', { name: 'Änderungen speichern' })).toBeVisible()
  await expect(dialog.getByRole('alert')).toContainText('Hinweise: Von jemand anderem')
  expect(stored.hinweise).toBe('Von jemand anderem')
  await save(dialog)
  await expect(dialog).toBeHidden()
  expect(sent).toHaveLength(2)
})

test('the page behind the form has the current state, also when nothing is saved in the end', { tag: '@F13' }, async ({ page }) => {
  const { bySomebodyElse } = await openPage(page, passenger)
  const dialog = await passenger.open(page)
  await field(dialog, passenger.both).fill('Von mir')
  bySomebodyElse({ nachname: 'Neumann' })
  await save(dialog)
  await expect(dialog.getByRole('alert')).toContainText('Neu im Formular: Nachname')
  await dialog.getByRole('button', { name: 'Abbrechen' }).click()

  await expect(page.getByRole('article').filter({ hasText: 'Neumann' })).toBeVisible()
})

test('the list of drivers has the current number, also when nothing is saved in the end', { tag: '@F13' }, async ({ page }) => {
  const { bySomebodyElse } = await openPage(page, driver)
  const dialog = await driver.open(page)
  await field(dialog, driver.both).fill('Von mir')
  bySomebodyElse({ telefonnummer: '0222 222' })
  await save(dialog)
  await expect(dialog.getByRole('alert')).toContainText('Neu im Formular: Telefonnummer')
  await dialog.getByRole('button', { name: 'Abbrechen' }).click()

  await expect(page.getByRole('link', { name: '0222 222' }).filter({ visible: true })).toBeVisible()
})

test('a target address that is deleted at the same moment does not take the form with it', { tag: '@F13' }, async ({ page }) => {
  const { bySomebodyElse } = await openPage(page, targetAddress)
  const dialog = await targetAddress.open(page)
  await field(dialog, targetAddress.both).fill('Von mir')
  bySomebodyElse({ adresse: 'Neuer Weg 2' })
  await page.route(url => url.pathname === targetAddress.path, route => route.fulfill({ json: [] }))
  await save(dialog)

  await expect(dialog.getByRole('alert')).toHaveText('Diese Zieladresse gibt es nicht mehr.')
  await expect(field(dialog, targetAddress.both)).toHaveValue('Von mir')
})

test('a form stays open when the entry does not fit the search any more', { tag: '@F13' }, async ({ page }) => {
  const { bySomebodyElse } = await openPage(page, targetAddress)
  await page.getByRole('textbox', { name: 'Zieladressen suchen' }).fill('klinik')
  const dialog = await targetAddress.open(page)
  await field(dialog, targetAddress.both).fill('Von mir')
  bySomebodyElse({ bezeichnung: 'Testpraxis' })
  await save(dialog)

  await expect(dialog.getByRole('alert')).toContainText('Neu im Formular: Bezeichnung')
  await expect(field(dialog, targetAddress.both)).toHaveValue('Von mir')
})

// Saving an entry of the vehicle loads the list again. The form still has what it was opened with.
test('a vehicle that was loaded again behind the form is not overwritten either', { tag: '@F13' }, async ({ page }) => {
  const { stored, bySomebodyElse } = await openPage(page, vehicle)
  const dialog = await vehicle.open(page)
  bySomebodyElse({ status: 'In der Werkstatt' })
  await dialog.getByRole('button', { name: 'Schäden' }).click()
  await dialog.getByRole('textbox', { name: 'Beschreibung' }).fill('Kratzer')
  await dialog.getByLabel('Entstanden am').fill('2026-01-01')
  const reloaded = page.waitForResponse(response => new URL(response.url()).pathname === vehicle.path)
  await dialog.getByRole('button', { name: 'Schaden anlegen' }).click()
  await reloaded
  await dialog.getByRole('button', { name: 'Stammdaten' }).click()
  await field(dialog, vehicle.both).fill('Von mir')
  await dialog.getByRole('button', { name: 'Änderungen speichern' }).click()

  await expect(dialog.getByRole('alert')).toContainText('Neu im Formular: Status')
  expect(stored).toMatchObject({ status: 'In der Werkstatt', bemerkung: null })
})

// The dialog stays open for what was begun in another tab.
test('a vehicle can be saved twice in the same form', { tag: '@F13' }, async ({ page }) => {
  const { sent } = await openPage(page, vehicle)
  const dialog = await vehicle.open(page)
  await dialog.getByRole('button', { name: 'Schäden' }).click()
  await dialog.getByRole('textbox', { name: 'Beschreibung' }).fill('Kratzer')
  await dialog.getByRole('button', { name: 'Stammdaten' }).click()
  await field(dialog, vehicle.both).fill('Einmal')
  await dialog.getByRole('button', { name: 'Änderungen speichern' }).click()
  await expect(dialog.getByRole('alert')).toContainText('Das Fahrzeug ist gespeichert.')

  await dialog.getByRole('button', { name: 'Stammdaten' }).click()
  await field(dialog, vehicle.both).fill('Zweimal')
  await dialog.getByRole('button', { name: 'Änderungen speichern' }).click()
  await expect.poll(() => sent.map(({ version, bemerkung }) => [version, bemerkung])).toEqual([['Stand 1', 'Einmal'], ['Stand 2', 'Zweimal']])
})
