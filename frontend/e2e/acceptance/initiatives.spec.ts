import type { Browser, Locator, Page } from '@playwright/test'

import {
  createAccount, createInitiative, createRegularPassenger, createTargetAddress, uniqueSuffix, type Account, type Initiative,
} from './api'
import { expect, test } from './fixtures'
import { addPassengers, chooseDriver, openRideDay, save, setTime, signIn, startNewRide } from './planner'

// Two initiatives work side by side. Each one sees only its own data, an admin sees both.

const button = (scope: Page | Locator, name: string) => scope.getByRole('button', { name, exact: true })
// Lists are there twice, as cards for the phone and as a table; one of them is hidden.
const shown = (scope: Page | Locator, text: string) => scope.getByText(text).filter({ visible: true })

async function openDevice(browser: Browser, account: Account) {
  const page = await (await browser.newContext()).newPage()
  await signIn(page, account)
  await expect(button(page, 'Navigation öffnen')).toBeVisible()
  return page
}

// Tells planners the rides of the two apart. Drivers see the bus instead.
const plannedBy = ({ disposition }: Initiative) => `Erstellt von: ${disposition.name}`

type Side = { initiative: Initiative; passenger: string; targetAddress: string }

test('two initiatives see only their own data', { tag: '@F14' }, async ({ page, browser, initiative }) => {
  test.slow()
  const [neighbours, admin] = await Promise.all([
    createInitiative(8),
    createAccount('Admin', initiative.id, `Test Leitung ${uniqueSuffix()}`),
  ])
  const ours: Side = { initiative, passenger: 'Musterfrau', targetAddress: 'Testklinik' }
  const theirs: Side = { initiative: neighbours, passenger: 'Beispielmann', targetAddress: 'Testmarkt' }
  for (const { initiative: { id }, passenger, targetAddress } of [ours, theirs]) {
    await createRegularPassenger(id, { vorname: 'Anna', nachname: passenger, adresse: 'Testweg 1' })
    await createTargetAddress(id, { bezeichnung: targetAddress, adresse: 'Testweg 2' })
  }
  await signIn(page, initiative.disposition)
  const neighbour = await openDevice(browser, neighbours.disposition)
  const sides = [
    { device: page, own: ours, foreign: theirs },
    { device: neighbour, own: theirs, foreign: ours },
  ]

  await test.step('both plan for the same day and time', async () => {
    for (const { device, own, foreign } of sides) {
      const form = await startNewRide(device)
      const vehicle = form.getByLabel('Fahrzeug', { exact: true })
      await expect(vehicle.getByRole('option', { name: new RegExp(own.initiative.bus.kennzeichen) })).toHaveCount(1)
      await expect(vehicle.getByRole('option', { name: new RegExp(foreign.initiative.bus.kennzeichen) })).toHaveCount(0)
      await vehicle.selectOption(String(own.initiative.bus.id))
      // Everybody who drives in these tests is called "Test Fahrer …".
      const driver = form.getByPlaceholder('Name des Fahrers')
      await driver.fill('Test Fahrer')
      await expect(form.getByRole('option', { name: 'Test Fahrer' })).toHaveText([new RegExp(own.initiative.fahrer.name)])
      await driver.fill('')
      // Theirs stays without a ride and changes the initiative at the end.
      if (own === ours) await chooseDriver(form, own.initiative.fahrer)
      await setTime(form, 'Abfahrt', '09:00')
      await addPassengers(form, [{ name: `Anna ${own.passenger}`, from: 'Testweg 1', to: own.targetAddress, pickup: '09:15' }])
      await save(form, 'Fahrt erstellen')
    }
  })

  await test.step('each calendar has only the own ride', async () => {
    for (const { device, own } of sides) {
      await device.goto('/dashboard')
      const rides = (await openRideDay(device)).getByRole('article')
      await expect(rides).toHaveCount(1)
      await expect(rides).toContainText(plannedBy(own.initiative))
    }
  })

  await test.step('so do the lists', async () => {
    const lists: Array<[string, (side: Side) => string]> = [
      ['/fahrgastinfos', side => side.passenger],
      ['/zieladressen', side => side.targetAddress],
      ['/fahrzeuginfos', side => side.initiative.bus.kennzeichen],
      ['/fahrerinfos', side => side.initiative.fahrer.name],
      ['/rollenverteilung', side => side.initiative.fahrer.email],
    ]
    for (const [url, text] of lists) {
      for (const { device, own, foreign } of sides) {
        await device.goto(url)
        await expect(shown(device, text(own)).first(), url).toBeVisible()
        await expect(device.getByText(text(foreign)), url).toHaveCount(0)
      }
    }
  })

  const office = await openDevice(browser, admin)

  await test.step('an admin sees both, one calendar after the other', async () => {
    for (const { own } of sides) {
      await office.goto('/dashboard')
      await office.getByRole('combobox', { name: 'Initiative' }).selectOption({ label: own.initiative.name })
      const rides = (await openRideDay(office)).getByRole('article')
      await expect(rides).toHaveCount(1)
      await expect(rides).toContainText(plannedBy(own.initiative))
    }
  })

  await test.step('a driver who moves sees the rides of the new initiative', async () => {
    const phone = await openDevice(browser, neighbours.fahrer)
    await expect((await openRideDay(phone)).getByRole('article')).toContainText(neighbours.bus.kennzeichen)
    await office.goto('/rollenverteilung')
    const initiativeOf = async ({ name, email }: Account) => {
      await office.getByLabel('Benutzer suchen').fill(email)
      return office.getByLabel(`Initiative von ${name}`).filter({ visible: true })
    }

    // Whoever is planned for a ride stays until somebody else drives it.
    const planned = await initiativeOf(initiative.fahrer)
    await planned.selectOption({ label: neighbours.name })
    await expect(office.getByText('Diese Person ist noch für 1 Fahrt der bisherigen Initiative eingeplant.')).toBeVisible()
    await expect(planned).toHaveValue(String(initiative.id))

    const moving = await initiativeOf(neighbours.fahrer)
    const saved = office.waitForResponse(response => response.request().method() === 'PUT' && response.url().endsWith('/initiative'))
    await moving.selectOption({ label: initiative.name })
    expect((await saved).ok()).toBe(true)
    await office.reload()
    await expect(await initiativeOf(neighbours.fahrer)).toHaveValue(String(initiative.id))

    await phone.goto('/dashboard')
    await signIn(phone, neighbours.fahrer)
    const rides = (await openRideDay(phone)).getByRole('article')
    await expect(rides).toHaveCount(1)
    await expect(rides).toContainText(initiative.bus.kennzeichen)
  })
})
