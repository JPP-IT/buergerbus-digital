import { expect, test, type Locator, type Page } from '@playwright/test'

import { findSqueezedText } from './layout'
import { dayFromToday, driver as person, mockApi, type MockApi } from './mockApi'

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
  // Who is signed in, the disposition unless it says something else.
  role?: 'fahrer' | 'admin'
  // Where the entry is loaded, if not under its number.
  read?: string
  entry: Entry
  open: (page: Page) => Promise<Locator>
  // The field that is changed here and by somebody else, and one that only the other one changes.
  both: { label: string; key: string }
  theirs: { label: string; key: string; text: string }
  changed: string
  // The form is a page of its own. It stays open after saving and says this.
  saved?: string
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

// Two forms for the same account, which are no dialogs: the own profile, and the administration.
const profile = {
  role: 'fahrer', url: '/profil', path: '/api/v1/users', read: '/api/v1/users/me',
  entry: person,
  async open(page) {
    await expect(page.getByLabel('E-Mail-Adresse')).toHaveValue(person.email)
    return page.getByRole('main')
  },
  name: 'own profile',
  both: { label: 'Bemerkung', key: 'bemerkung' }, theirs: { label: 'Ort', key: 'ort', text: 'Neustadt' },
  changed: 'Diese Angaben wurden inzwischen geändert.', saved: 'Profil wurde gespeichert.',
} satisfies Kind
const account = {
  ...profile, name: 'account', role: 'admin', url: '/users/9/profile', read: undefined, entry: { ...person, id: 9 },
  async open(page) {
    await page.getByRole('button', { name: 'Profil bearbeiten' }).click()
    return page.getByRole('main')
  },
} satisfies Kind
kinds.push(profile, account)

// In the own profile and under "Fahrerinfos".
const absence = {
  name: 'absence', role: 'fahrer', url: '/profil', path: '/api/v1/absences',
  entry: { id: 1, fahrerId: 7, art: 'Urlaub', von: `${dayFromToday(3)}T00:00:00`, bis: `${dayFromToday(6)}T00:00:00` },
  async open(page) {
    await page.getByRole('button', { name: /^Bearbeiten: Urlaub/ }).click()
    return page.getByRole('form', { name: 'Abwesenheit ändern' })
  },
  both: { label: 'Art', key: 'art' }, theirs: { label: 'Ende', key: 'bis', text: `${dayFromToday(9)}T12:00:00` },
  changed: 'Diese Abwesenheit wurde inzwischen geändert.', saved: 'Die Abwesenheit wurde geändert.',
} satisfies Kind

// The page with one entry. As on the server, a change has to name the version it is based on.
async function openPage(page: Page, kind: Kind, isLoading: () => boolean = () => true) {
  api = await mockApi(page, { signedIn: true, role: kind.role ?? 'disponent' })
  const stored = structuredClone(kind.entry)
  let count = 1
  const sent: Entry[] = []
  const withVersion = () => ({ ...stored, version: `Stand ${count}` })
  await page.route(url => url.pathname === '/api/v1/initiatives/options', route => route.fulfill({ json: [{ id: 1, name: 'Testinitiative' }] }))
  await page.route(url => /^\/api\/v1\/vehicles\/1\/(maintenance|damages)$/.test(url.pathname), route => route.fulfill(route.request().method() === 'GET'
    ? { json: [] }
    : { status: 201, json: { id: 11, fahrzeugId: 1, initiativeId: 1, naechsterTermin: null, ...route.request().postDataJSON() as object } }))
  await page.route(url => [kind.path, kind.read, `${kind.path}/${stored.id}`].includes(url.pathname), async route => {
    if (route.request().method() === 'PUT') {
      const { version, ...form } = route.request().postDataJSON() as Entry
      sent.push({ ...form, version } as Entry)
      if (version !== withVersion().version) {
        return route.fulfill({ status: 409, contentType: 'application/problem+json', json: { title: 'Angaben inzwischen geändert', detail: kind.changed, inzwischenGeaendert: true } })
      }
      Object.assign(stored, form, form.fahrer ? { fahrer: { ...person.fahrer, ...form.fahrer } } : {})
      count++
      return route.fulfill({ json: kind === driver ? { ...api.drivers[0], telefonnummer: stored.telefonnummer, bemerkung: stored.bemerkung } : withVersion() })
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
const expectSaved = (dialog: Locator, { saved }: Kind) => saved
  ? expect(dialog.page().getByText(saved)).toBeInViewport({ ratio: 1 })
  : expect(dialog).toBeHidden()
const field = (dialog: Locator, { label }: { label: string }) => dialog.getByRole('textbox', { name: label, exact: true })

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
    if (!kind.saved) await expect(dialog.getByRole('button', { name: /speichern/i })).toBeInViewport({ ratio: 1 })
    expect(await findSqueezedText(page)).toEqual([])
    await expect(field(dialog, kind.both)).toHaveValue('Von mir')
    await expect(field(dialog, kind.theirs)).toHaveValue(kind.theirs.text)
    await page.keyboard.press('Tab')
    await expect(dialog.locator(':focus')).toBeInViewport({ ratio: 1 })
    expect(stored[kind.both.key]).toBe('Von jemand anderem')

    await save(dialog)
    await expectSaved(dialog, kind)
    await expect(dialog.getByRole('alert')).toHaveCount(0)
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

  // The two pages for an account and the absences have tests of their own.
  if (!kind.saved) test(`${kind.name}: nothing changes in the form while it is being saved`, { tag: '@F13' }, async ({ page }) => {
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

// Closed before the answer, the refusal would be told to nobody, and the entries would be gone.
for (const kind of [passenger, targetAddress, vehicle, driver]) {
  test(`${kind.name}: the form stays until the answer is there`, { tag: ['@F13', '@F20'] }, async ({ page }) => {
    const { bySomebodyElse } = await openPage(page, kind)
    let answer = () => {}
    const isAnswered = new Promise<void>(resolve => { answer = resolve })
    await page.route(url => url.pathname.startsWith(`${kind.path}/`), async route => {
      if (route.request().method() === 'PUT') await isAnswered
      return route.fallback()
    })
    const dialog = await kind.open(page)
    const [cancel, close] = [dialog.getByRole('button', { name: 'Abbrechen' }), dialog.getByRole('button', { name: /schließen/i })]
    await field(dialog, kind.both).fill('Von mir')
    bySomebodyElse({ [kind.both.key]: 'Von jemand anderem' })
    await save(dialog)

    await expect(cancel).toBeDisabled()
    await expect(close).toBeDisabled()
    await page.keyboard.press('Escape')
    answer()
    await expect(dialog.getByRole('alert')).toContainText(kind.changed)
    await expect(field(dialog, kind.both)).toHaveValue('Von mir')

    await cancel.click()
    await expect(dialog).toBeHidden()
  })
}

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

// The mails, the calendar and the menu use the same data, which can be as old as the login.
test('the own profile opens with the current state, also long after the login', { tag: '@F13' }, async ({ page }) => {
  const { sent, bySomebodyElse } = await openPage(page, { ...profile, url: '/dashboard' })
  await expect(page.getByRole('button', { name: 'Monat', exact: true })).toBeVisible()
  bySomebodyElse({ ort: 'Neustadt' })
  await page.evaluate(() => {
    history.pushState({}, '', '/profil')
    dispatchEvent(new PopStateEvent('popstate'))
  })
  const form = await profile.open(page)
  await expect(field(form, profile.theirs)).toHaveValue('Neustadt')

  await field(form, profile.both).fill('Von mir')
  await save(form)
  await expectSaved(form, profile)
  expect(sent.map(({ version }) => version)).toEqual(['Stand 2'])
})

test('whoever opens the own profile after the session has ended reads why', { tag: ['@F13', '@F15'] }, async ({ page }) => {
  await openPage(page, { ...profile, url: '/dashboard' })
  await expect(page.getByRole('button', { name: 'Monat', exact: true })).toBeVisible()
  await page.route(url => /\/api\/v1\/(users|absences|duty-times|auth\/refresh)/.test(url.pathname), route => route.fulfill({ status: 401 }))
  await page.evaluate(() => {
    history.pushState({}, '', '/profil')
    dispatchEvent(new PopStateEvent('popstate'))
  })

  await expect(page.getByRole('heading', { name: 'Login' })).toBeVisible()
  await expect(page.getByText('Deine Sitzung ist abgelaufen. Bitte melde dich erneut an.')).toBeVisible()
  await expect(page.getByText('Profil konnte nicht geladen werden.')).toHaveCount(0)
})

// After saving, the profile is loaded again. What it brings is from somebody else, and the person has gone on typing.
test('a change that arrives while the own profile is being edited is not overwritten unseen', { tag: '@F13' }, async ({ page }) => {
  const { stored, bySomebodyElse } = await openPage(page, profile)
  const form = await profile.open(page)
  let answer = () => {}
  const isAnswered = new Promise<void>(resolve => { answer = resolve })
  await page.route(url => url.pathname === profile.read, async route => {
    await isAnswered
    return route.fallback()
  })
  await field(form, profile.both).fill('Von mir')
  await save(form)
  await expectSaved(form, profile)
  await field(form, profile.theirs).fill('Mein Ort')
  bySomebodyElse({ ort: 'Neustadt', telefonnummer: '0222 222' })
  const loaded = page.waitForResponse(response => new URL(response.url()).pathname === profile.read)
  answer()
  await (await loaded).finished()
  await expect(field(form, profile.theirs)).toHaveValue('Mein Ort')
  await save(form)

  await expect(form.getByRole('alert')).toContainText('Neu im Formular: Telefonnummer')
  await expect(form.getByRole('alert').getByRole('listitem')).toHaveText(['Ort: Neustadt'])
  expect(stored).toMatchObject({ ort: 'Neustadt', bemerkung: 'Von mir' })
})

test('what is typed while the own profile is being refused stays', { tag: '@F13' }, async ({ page }) => {
  const { stored, bySomebodyElse } = await openPage(page, profile)
  const form = await profile.open(page)
  let answer = () => {}
  const isAnswered = new Promise<void>(resolve => { answer = resolve })
  await page.route(url => url.pathname === `${profile.path}/${person.id}`, async route => {
    await isAnswered
    return route.fallback()
  })
  await field(form, profile.both).fill('Von mir')
  bySomebodyElse({ ort: 'Neustadt' })
  await save(form)
  await field(form, { label: 'Straße' }).fill('Neuer Weg 2')
  answer()

  await expect(form.getByRole('alert')).toContainText('Neu im Formular: Ort')
  await expect(field(form, profile.both)).toHaveValue('Von mir')
  await expect(field(form, { label: 'Straße' })).toHaveValue('Neuer Weg 2')
  await save(form)
  await expectSaved(form, profile)
  expect(stored).toMatchObject({ bemerkung: 'Von mir', ort: 'Neustadt', strasse: 'Neuer Weg 2' })
})

// The answer goes on from what was sent.
test('nothing changes in the account while it is being saved', { tag: '@F13' }, async ({ page }) => {
  await openPage(page, account)
  const form = await account.open(page)
  let answer = () => {}
  const isAnswered = new Promise<void>(resolve => { answer = resolve })
  await page.route(url => url.pathname === '/api/v1/users/9', async route => {
    await isAnswered
    return route.fallback()
  })
  const fields = form.locator('input, textarea, select')
  await expect(fields).toHaveCount(13)
  await field(form, account.both).fill('Von mir')
  await save(form)

  for (const entry of await fields.all()) await expect(entry).toBeDisabled()
  answer()
  await expectSaved(form, account)
})

// Otherwise the account would be open again without anybody wanting it.
test('an account that was blocked meanwhile stays blocked', { tag: '@F13' }, async ({ page }) => {
  const { stored, bySomebodyElse } = await openPage(page, account)
  const form = await account.open(page)
  await field(form, account.both).fill('Von mir')
  bySomebodyElse({ aktiv: false, accountStatus: 'inactive' })
  await save(form)

  await expect(form.getByRole('alert')).toContainText('Neu im Formular: Status')
  await expect(form.getByRole('combobox', { name: 'Status' })).toHaveValue('false')
  await save(form)
  await expectSaved(form, account)
  expect(stored).toMatchObject({ bemerkung: 'Von mir', aktiv: false })
})

test('the account has the current state, also when nothing is saved in the end', { tag: '@F13' }, async ({ page }) => {
  const { bySomebodyElse } = await openPage(page, account)
  const form = await account.open(page)
  await field(form, account.both).fill('Von mir')
  bySomebodyElse({ nachname: 'Neumann' })
  await save(form)
  await expect(form.getByRole('alert')).toContainText('Neu im Formular: Nachname')
  await form.getByRole('button', { name: 'Abbrechen' }).click()

  await expect(page.getByRole('heading', { name: 'Erika Neumann' })).toBeVisible()
  await account.open(page)
  await expect(form.getByRole('alert')).toHaveCount(0)
  await expect(field(form, account.both)).toHaveValue('')
})

for (const [place, kind] of [['the own profile', absence], ['the list of drivers', {
  ...absence, role: undefined, url: '/fahrerinfos',
  async open(page: Page) {
    await page.getByRole('checkbox', { name: 'Erika Beispiel auswählen' }).check()
    await page.getByRole('button', { name: 'Abwesenheiten', exact: true }).click()
    return absence.open(page)
  },
}]] as Array<[string, Kind]>) {
  test(`absence in ${place}: whoever saves later keeps the own entries and overwrites nothing unseen`, { tag: '@F13' }, async ({ page }) => {
    await page.setViewportSize({ width: 320, height: 568 })
    const { sent, stored, bySomebodyElse } = await openPage(page, kind)
    const form = await kind.open(page)
    await form.getByLabel('Art').selectOption('Fortbildung')
    bySomebodyElse({ art: 'Krank', bis: kind.theirs.text })
    await save(form)

    const notice = form.getByRole('alert')
    await expect(notice).toContainText(`${kind.changed} Der aktuelle Stand ist geladen, deine Eingaben sind noch da.`)
    await expect(notice).toContainText('Neu im Formular: Ende')
    await expect(notice.getByRole('listitem')).toHaveText(['Art: Krank'])
    await expect(notice).toBeFocused()
    await expect(notice.getByText(kind.changed)).toBeInViewport({ ratio: 1 })
    expect(await findSqueezedText(page)).toEqual([])
    await expect(form.getByLabel('Art')).toHaveValue('Fortbildung')
    await expect(form.getByLabel('Datum bis')).toHaveValue(dayFromToday(9))
    await expect(form.getByLabel('Uhrzeit bis (optional): Stunde')).toHaveValue('12')
    // The list next to the form has the current state as well, also behind the dialog.
    // One is the choice in the form.
    await expect(page.getByText('Krank', { exact: true })).toHaveCount(place === 'the own profile' ? 2 : 4)
    expect(stored.art).toBe('Krank')

    await save(form)
    await expectSaved(form, kind)
    expect(stored).toMatchObject({ art: 'Fortbildung', bis: kind.theirs.text })
    expect(sent.map(({ version }) => version)).toEqual(['Stand 1', 'Stand 2'])
  })
}

test('absence: the end that both have changed is named with its time', { tag: '@F13' }, async ({ page }) => {
  const { stored, bySomebodyElse } = await openPage(page, absence)
  const form = await absence.open(page)
  await form.getByLabel('Datum bis').fill(dayFromToday(7))
  bySomebodyElse({ bis: absence.theirs.text })
  await save(form)

  await expect(form.getByRole('alert').getByRole('listitem')).toHaveText([/^Ende: .+, 12:00 Uhr$/])
  // The day and its time belong together, so the time of the other end is not taken over.
  await expect(form.getByLabel('Datum bis')).toHaveValue(dayFromToday(7))
  await expect(form.getByLabel('Uhrzeit bis (optional): Stunde')).toHaveValue('')
  await save(form)
  await expectSaved(form, absence)
  expect(stored.bis).toBe(`${dayFromToday(8)}T00:00:00`)
})

test('absence: without the current state the entries stay, and saving tries again', { tag: '@F13' }, async ({ page }) => {
  let isLoading = true
  const { bySomebodyElse } = await openPage(page, absence, () => isLoading)
  const form = await absence.open(page)
  await form.getByLabel('Art').selectOption('Fortbildung')
  bySomebodyElse({ bis: absence.theirs.text })
  isLoading = false
  await save(form)
  await expect(form.getByRole('alert')).toHaveText(`${absence.changed} Der aktuelle Stand konnte nicht geladen werden. Bitte versuche es noch einmal.`)
  await expect(form.getByLabel('Art')).toHaveValue('Fortbildung')

  isLoading = true
  await save(form)
  await expect(form.getByRole('alert')).toContainText('Neu im Formular: Ende')
  // Also next to the list.
  await expect(page.getByRole('alert')).toHaveCount(1)
})

// The list has only the current and the coming ones.
test('an absence that is deleted or over by now does not take the entries with it', { tag: '@F13' }, async ({ page }) => {
  const { bySomebodyElse } = await openPage(page, absence)
  const form = await absence.open(page)
  await form.getByLabel('Art').selectOption('Fortbildung')
  bySomebodyElse({ art: 'Krank' })
  await page.route(url => url.pathname === absence.path, route => route.fulfill({ json: [] }))
  await save(form)

  await expect(form.getByRole('alert')).toHaveText('Diese Abwesenheit wurde inzwischen gelöscht oder ist schon vorbei.')
  await expect(form.getByLabel('Art')).toHaveValue('Fortbildung')
})

// Entering another one afterwards starts afresh, without the hint and without the version of the changed one.
test('a new absence knows nothing of the one before', { tag: '@F13' }, async ({ page }) => {
  const { bySomebodyElse } = await openPage(page, absence)
  const form = await absence.open(page)
  await form.getByLabel('Art').selectOption('Fortbildung')
  bySomebodyElse({ bis: absence.theirs.text })
  await save(form)
  await expect(form.getByRole('alert')).toContainText('Neu im Formular: Ende')
  await form.getByRole('button', { name: 'Abbrechen' }).click()

  await page.getByRole('button', { name: 'Abwesenheit eintragen' }).click()
  const added = page.getByRole('form', { name: 'Abwesenheit eintragen' })
  await expect(added.getByRole('alert')).toHaveCount(0)
  await expect(added.getByLabel('Art')).toHaveValue('')
})
