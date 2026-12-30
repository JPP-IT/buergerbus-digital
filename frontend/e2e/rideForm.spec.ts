import { expect, test, type Page } from '@playwright/test'

import { MIN_TARGET_PX } from './layout'
import { dayFromToday, mockApi, ride, today, type MockApi } from './mockApi'

// Choosing a driver and a regular guest in the form of a ride (F09).

let api: MockApi

test.afterEach(() => {
  expect(api.unhandled, 'every request of the page is answered by the mock').toEqual([])
})

const guest = {
  id: 5, anrede: '', vorname: 'Anna', nachname: 'Stammgast', geburtsdatum: '', adresse: 'Musterweg 1, Musterstadt',
  telefonnummer: '', festnetznummer: '06000 111', handynummer: '', hinweise: 'Klingel links', aktiv: true, initiativeId: 1,
}
const guests = [guest, { ...guest, id: 6, vorname: 'Annette', adresse: 'Musterweg 2, Musterstadt', festnetznummer: '06000 222' }]
const drivers = [['Erika Beispiel', 7], ['Erik Muster', 8], ['Erna Test', 9]].map(([name, fahrerId]) => ({
  fahrerId, benutzerId: fahrerId, name, telefonnummer: '06000 333', email: '', aktiv: true, initiativeId: 1, initiativeName: 'Testinitiative',
}))

async function openForm(page: Page, answer: { status?: number; guests?: number } = {}) {
  api = await mockApi(page, { signedIn: true, role: 'disponent' })
  await page.route(url => url.pathname === '/api/v1/passengers', route => answer.guests ? route.fulfill({ status: answer.guests }) : route.fulfill({ json: guests }))
  await page.route(url => url.pathname === '/api/v1/drivers', route => answer.status ? route.fulfill({ status: answer.status }) : route.fulfill({ json: drivers }))
  await page.goto('/dashboard')
  await page.getByRole('button', { name: 'Fahrt', exact: true }).click()
  const form = page.getByRole('dialog', { name: 'Neue Fahrt erstellen' })
  await form.getByLabel('Datum der Fahrt').fill(today())
  return form
}

test('a regular guest is taken over once, and what is changed for today stays', { tag: '@F09' }, async ({ page }) => {
  const form = await openForm(page)
  const name = form.getByPlaceholder(/^Name des Fahrgasts/)
  const choices = form.getByRole('listbox', { name: 'Stammgäste' })
  await name.fill('Anna')
  await choices.getByRole('option', { name: /^Anna Stammgast/ }).click()
  await expect(name).toHaveValue('Anna Stammgast')
  await expect(choices).toHaveCount(0)

  const pickup = form.getByPlaceholder('Abholadresse')
  await pickup.fill('Heute vom Bahnhof')
  await name.focus()
  await expect(choices).toHaveCount(0)
  await expect(pickup).toHaveValue('Heute vom Bahnhof')
  // Somebody else can still be chosen.
  await name.fill('Annette')
  await choices.getByRole('option', { name: /^Annette Stammgast/ }).click()
  await expect(pickup).toHaveValue('Musterweg 2, Musterstadt')
})

// Whoever saves a ride with a new regular guest and goes on with the next one.
async function saveWithNewGuest(page: Page) {
  const form = page.getByRole('dialog', { name: 'Neue Fahrt erstellen' })
  await form.getByPlaceholder(/^Name des Fahrgasts/).fill('Petra Neugast')
  await form.getByPlaceholder('Abholadresse').fill('Musterweg 7, Musterstadt')
  await form.getByRole('checkbox', { name: 'Als Stammgast speichern' }).check()
  await form.getByRole('button', { name: 'Entwurf speichern' }).click()
}
const newGuest = { ...guest, id: 7, vorname: 'Petra', nachname: 'Neugast', adresse: 'Musterweg 7, Musterstadt' }

test('a new regular guest is suggested in the next form', { tag: ['@F02', '@F09'] }, async ({ page }) => {
  const form = await openForm(page)
  const known = [...guests]
  let answer!: () => void
  const held = new Promise<void>(resolve => { answer = resolve })
  await page.route(url => url.pathname === '/api/v1/passengers', async route => {
    await held
    await route.fulfill({ json: known })
  })
  await page.route(url => url.pathname === '/api/v1/rides', route => {
    if (route.request().method() !== 'POST') return route.fallback()
    known.push(newGuest)
    return route.fulfill({ status: 201, json: ride(90, today(), '09:00', { nurUebersicht: false }) })
  })
  await saveWithNewGuest(page)
  await expect(form).toHaveCount(0)

  await page.getByRole('button', { name: 'Fahrt', exact: true }).click()
  const name = form.getByPlaceholder(/^Name des Fahrgasts/)
  const choices = form.getByRole('listbox', { name: 'Stammgäste' }).getByRole('option')
  // Those known before are there meanwhile.
  await name.fill('Ann')
  await expect(choices).toHaveCount(2)
  answer()
  await name.fill('Petra')
  await choices.filter({ hasText: 'Petra Neugast' }).click()
  await expect(form.getByPlaceholder('Abholadresse')).toHaveValue('Musterweg 7, Musterstadt')
  await expect(form.getByRole('checkbox', { name: 'Als Stammgast speichern' })).toHaveCount(0)
})

for (const late of ['the saved ride', 'the list']) {
  test(`${late} of the initiative before does not change the regular guests`, { tag: ['@F02', '@F09'] }, async ({ page }) => {
    api = await mockApi(page, { signedIn: true, role: 'admin' })
    let answer!: () => void
    const held = new Promise<void>(resolve => { answer = resolve })
    const known = [...guests]
    await page.route(url => url.pathname === '/api/v1/passengers', async route => {
      if (new URL(route.request().url()).searchParams.get('initiativeId') === '2') return route.fulfill({ json: [{ ...guest, id: 8, vorname: 'Bert' }] })
      if (late === 'the list' && known.includes(newGuest)) await held
      return route.fulfill({ json: known })
    })
    await page.route(url => url.pathname === '/api/v1/rides', async route => {
      if (route.request().method() !== 'POST') return route.fallback()
      known.push(newGuest)
      if (late === 'the saved ride') await held
      return route.fulfill({ status: 201, json: ride(90, today(), '09:00', { nurUebersicht: false }) })
    })
    await page.goto('/dashboard')
    const form = page.getByRole('dialog', { name: 'Neue Fahrt erstellen' })
    const open = () => page.getByRole('button', { name: 'Fahrt', exact: true }).click()
    await open()
    await saveWithNewGuest(page)
    if (late === 'the saved ride') await form.getByRole('button', { name: 'Abbrechen' }).click()
    await expect(form).toHaveCount(0)

    const isLoaded = page.waitForResponse(response => response.url().includes('/api/v1/passengers') && response.url().endsWith('=2'))
    await page.getByRole('combobox', { name: /^Initiative/ }).selectOption('2')
    await isLoaded
    const last = page.waitForResponse(response => response.url().includes('/api/v1/passengers'))
    answer()
    await (await last).finished()
    await open()
    const choices = form.getByRole('listbox', { name: 'Stammgäste' }).getByRole('option')
    await form.getByPlaceholder(/^Name des Fahrgasts/).fill('Stammgast')
    await expect(choices).toHaveText([/^Bert Stammgast/])
    await form.getByPlaceholder(/^Name des Fahrgasts/).fill('Petra')
    await expect(choices).toHaveCount(0)
  })
}

test('a regular guest is chosen with the keyboard, and Enter alone keeps what was typed', { tag: ['@F09', '@F20'] }, async ({ page }) => {
  const form = await openForm(page)
  const name = form.getByRole('combobox', { name: 'Name Fahrgast 1' })
  await name.fill('Ann')
  await expect(form.getByRole('listbox', { name: 'Stammgäste' }).getByRole('option')).toHaveCount(2)
  await page.keyboard.press('Enter')
  await expect(name).toHaveValue('Ann')
  await page.keyboard.press('ArrowDown')
  await page.keyboard.press('ArrowDown')
  await page.keyboard.press('Enter')
  await expect(name).toHaveValue('Annette Stammgast')
  await expect(name).toBeFocused()
})

test('a chosen vehicle can be taken out again', { tag: '@F09' }, async ({ page }) => {
  const form = await openForm(page)
  const vehicle = form.getByLabel('Fahrzeug', { exact: true })
  for (const type of ['Standardfahrt', 'Vermietung']) {
    await form.getByRole('button', { name: type }).click()
    // The only one is chosen from the start.
    await expect(vehicle).toHaveValue('1')
    await vehicle.selectOption({ label: 'Fahrzeug auswählen' })
    await expect(vehicle).toHaveValue('')
  }
})

test('another type of ride starts empty, but on the chosen day', { tag: '@F09' }, async ({ page }) => {
  const form = await openForm(page)
  const choose = (type: string) => form.getByRole('button', { name: type }).click()
  const [date, from, to] = ['Datum der Fahrt', 'Datum von', 'Datum bis'].map(name => form.getByLabel(name))
  await form.getByLabel('Bemerkungen').fill('Nur bei der Standardfahrt')
  // Also back in time: a rental does not last until the day the form was opened for.
  for (const day of [dayFromToday(7), dayFromToday(-3)]) {
    await date.fill(day)
    await choose('Themenfahrt')
    await expect(date).toHaveValue(day)
    await expect(form.getByLabel('Bemerkungen')).toHaveValue('')
    await choose('Vermietung')
    await expect(from).toHaveValue(day)
    await expect(to).toHaveValue(day)
    await choose('Standardfahrt')
  }

  // A rental keeps its length, and what was changed there goes along too.
  await choose('Vermietung')
  await from.fill(dayFromToday(10))
  await to.fill(dayFromToday(12))
  await choose('Standardfahrt')
  await expect(date).toHaveValue(dayFromToday(10))
  await expect(form.getByLabel('Bemerkungen')).toHaveValue('Nur bei der Standardfahrt')
  await date.fill(dayFromToday(20))
  await choose('Vermietung')
  await expect(from).toHaveValue(dayFromToday(20))
  await expect(to).toHaveValue(dayFromToday(22))

  // A field without a date has nothing to take along.
  await from.fill('')
  await choose('Themenfahrt')
  await expect(date).toHaveValue(dayFromToday(-3))
})

test('hours and minutes of a rental have a name', { tag: ['@F09', '@F20'] }, async ({ page }) => {
  const form = await openForm(page)
  await form.getByRole('button', { name: 'Vermietung' }).click()
  for (const name of ['Uhrzeit von', 'Uhrzeit bis']) {
    await form.getByRole('combobox', { name: `${name}: Stunde`, exact: true }).selectOption('10')
    await form.getByRole('combobox', { name: `${name}: Minute`, exact: true }).selectOption('30')
  }
})

test('the way back leads to the guest who is in the row, unless it was changed by hand', { tag: '@F08' }, async ({ page }) => {
  const form = await openForm(page)
  const choose = async (vorname: string) => {
    await form.getByPlaceholder(/^Name des Fahrgasts/).fill(vorname)
    await form.getByRole('listbox', { name: 'Stammgäste' }).getByRole('option', { name: new RegExp(`^${vorname} Stammgast`) }).click()
  }
  const wayBackTo = form.getByLabel('Ziel Rückfahrt')
  await choose('Anna')
  await form.getByRole('checkbox', { name: 'Rückfahrt in dieser Fahrt' }).check()
  await expect(wayBackTo).toHaveValue('Musterweg 1, Musterstadt')
  await choose('Annette')
  await expect(wayBackTo).toHaveValue('Musterweg 2, Musterstadt')

  const pickup = form.getByPlaceholder('Abholadresse')
  await pickup.fill('Musterweg 3, Musterstadt')
  await expect(wayBackTo).toHaveValue('Musterweg 3, Musterstadt')
  await wayBackTo.fill('Musterweg')
  await pickup.fill('')
  await pickup.pressSequentially('Musterweg 4')
  await expect(wayBackTo).toHaveValue('Musterweg')
})

test('a name of one word is not doubled, and only a draft may keep it', { tag: '@F07' }, async ({ page }) => {
  const form = await openForm(page)
  const sent: Array<{ vorname: string; nachname: string }> = []
  await page.route(url => url.pathname === '/api/v1/rides', async route => {
    if (route.request().method() !== 'POST') return route.fallback()
    const { fahrt, teilnehmer } = route.request().postDataJSON() as { fahrt: { status: string }; teilnehmer: typeof sent }
    sent.push(...teilnehmer.map(({ vorname, nachname }) => ({ vorname, nachname })))
    return fahrt.status === 'Gespeichert' ? route.fulfill({ status: 201, json: ride(90, today(), '09:00', { status: 'Gespeichert' }) }) : route.fulfill({ status: 400, json: 'Teilnehmer benötigen Vorname und Nachname.' })
  })
  const name = form.getByPlaceholder(/^Name des Fahrgasts/)
  await name.fill('Max')
  await form.getByLabel('Abfahrt: Stunde', { exact: true }).selectOption('09')
  await form.getByLabel('Abfahrt: Minute', { exact: true }).selectOption('00')
  await form.getByRole('button', { name: 'Fahrt erstellen' }).click()
  await expect(form.getByText('Teilnehmer benötigen Vorname und Nachname.')).toBeVisible()
  await expect(name).toHaveValue('Max')

  // A regular passenger needs both names in a draft as well.
  const asRegular = form.getByRole('checkbox', { name: 'Als Stammgast speichern' })
  await asRegular.check()
  await form.getByRole('button', { name: 'Entwurf speichern' }).click()
  await expect(form.getByText('Wer als Stammgast gespeichert wird, braucht Vorname und Nachname.')).toBeVisible()
  await asRegular.uncheck()
  await form.getByRole('button', { name: 'Entwurf speichern' }).click()
  await expect(form).toHaveCount(0)
  expect(sent).toEqual([{ vorname: 'Max', nachname: '' }, { vorname: 'Max', nachname: '' }])
})

test('a driver is chosen with the arrow keys, Escape only closes the list', { tag: ['@F09', '@F20'] }, async ({ page }) => {
  const form = await openForm(page)
  const driver = form.getByRole('combobox', { name: /^Fahrer/ })
  const choices = form.getByRole('listbox', { name: 'Fahrer' })
  await driver.fill('Er')
  await expect(choices.getByRole('option')).toHaveCount(3)
  expect((await choices.getByRole('option').first().boundingBox())!.height).toBeGreaterThanOrEqual(MIN_TARGET_PX)
  await page.keyboard.press('Escape')
  await expect(choices).toHaveCount(0)
  await expect(driver).toHaveValue('Er')

  // Enter takes the marked one, at first the best match.
  await page.keyboard.press('ArrowDown')
  await expect(choices.getByRole('option', { selected: true })).toHaveText(/^Erika Beispiel/)
  await page.keyboard.press('ArrowDown')
  await expect(choices.getByRole('option', { selected: true })).toHaveText(/^Erik Muster/)
  await page.keyboard.press('Enter')
  await expect(driver).toHaveValue('Erik Muster')
  await expect(form.getByText('Fahrer zugewiesen')).toBeVisible()
})

test('Enter takes the first driver that fits', { tag: '@F09' }, async ({ page }) => {
  const form = await openForm(page)
  await form.getByLabel('Fahrer (max. 1)').fill('Erna')
  await expect(form.getByRole('listbox', { name: 'Fahrer' }).getByRole('option')).toHaveCount(1)
  await page.keyboard.press('Enter')
  await expect(form.getByText('Fahrer zugewiesen')).toBeVisible()
})

test('a double click into the field of the driver does not assign anybody', { tag: '@F09' }, async ({ page }) => {
  const form = await openForm(page)
  const driver = form.getByLabel('Fahrer (max. 1)')
  const choices = form.getByRole('listbox', { name: 'Fahrer' })
  await driver.fill('Er')
  await expect(choices).toBeVisible()
  await driver.blur()
  // At the lower edge of the form, so that it has to scroll for the suggestions.
  await driver.evaluate(element => element.scrollIntoView({ block: 'end' }))

  const { x, y, width, height } = (await driver.boundingBox())!
  await page.mouse.dblclick(x + width / 2, y + height / 2, { delay: 40 })
  await expect(choices).toBeInViewport({ ratio: 0.5 })
  await expect(driver).toHaveValue('Er')
  await expect(form.getByText('Fahrer zugewiesen')).toHaveCount(0)
})

test('drivers that could not be loaded are not missing without a word', { tag: '@F09' }, async ({ page }) => {
  const form = await openForm(page, { status: 500 })
  await expect(form.getByText('Die Fahrer konnten nicht geladen werden. Bitte die Seite neu laden.')).toBeVisible()
})

test('regular guests that could not be loaded are not missing without a word', { tag: '@F09' }, async ({ page }) => {
  const form = await openForm(page, { guests: 500 })
  await expect(form.getByText('Die Stammgäste konnten nicht geladen werden. Bitte die Seite neu laden.')).toBeVisible()
  await expect(form.getByText('Die Fahrer konnten nicht geladen werden.')).toHaveCount(0)
})
