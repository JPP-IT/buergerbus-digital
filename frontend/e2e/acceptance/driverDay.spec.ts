import type { Locator } from '@playwright/test'

import { expect, test } from './fixtures'
import { addPassengers, editRide, openRideDay, save, setTime, signIn, startNewRide } from './planner'

// From an open ride to the last passenger checked off. The planner sees at another device what the driver does.

const button = (scope: Locator, name: string) => scope.getByRole('button', { name, exact: true })

test('a driver takes an open ride and completes it', { tag: ['@F15', '@F06'] }, async ({ page, browser, initiative }) => {
  test.slow()
  const planned = async () => (await openRideDay(page)).getByRole('article')

  await test.step('the planner enters a ride without a driver', async () => {
    await signIn(page, initiative.disposition)
    const form = await startNewRide(page)
    await form.getByLabel('Fahrzeug', { exact: true }).selectOption(String(initiative.bus.id))
    await setTime(form, 'Abfahrt', '08:30')
    await addPassengers(form, [
      { name: 'Anna Testgast', from: 'Testweg 1', to: 'Testpraxis', pickup: '08:45' },
      { name: 'Bernd Testgast', from: 'Testweg 2', to: 'Testmarkt', pickup: '09:00' },
    ])
    await save(form, 'Fahrt erstellen')
    await expect(await planned()).toContainText('Offen')
  })

  const phone = await (await browser.newContext()).newPage()
  await signIn(phone, initiative.fahrer)
  const ride = (await openRideDay(phone)).getByRole('article')
  const passenger = (name: string) => ride.getByRole('checkbox', { name })

  await test.step('the driver signs up and the planner sees it', async () => {
    await button(ride, 'Anmelden').click()
    await expect(button(ride, 'Abmelden')).toBeVisible()
    await page.reload()
    await expect(await planned()).toContainText(`Fahrer: ${initiative.fahrer.name}`)
  })

  await test.step('one check mark does not complete the ride', async () => {
    await ride.getByRole('button', { name: 'Fahrgäste anzeigen' }).click()
    await passenger('Anna Testgast').click()
    await expect(passenger('Anna Testgast')).toBeChecked()
    await page.reload()
    const { form, stored } = await editRide(page)
    expect(stored).toMatchObject({ status: 'Zugewiesen', teilnehmer: [{ istAbgehakt: true }, { istAbgehakt: false }] })
    await button(form, 'Abbrechen').click()
  })

  await test.step('the last one completes it, taken back it is open again', async () => {
    await passenger('Bernd Testgast').click()
    await expect(ride).toContainText('Abgeschlossen')
    await page.reload()
    await expect(await planned()).toContainText('Abgeschlossen')

    await passenger('Bernd Testgast').click()
    await expect(passenger('Bernd Testgast')).not.toBeChecked()
    await page.reload()
    await expect(await planned()).not.toContainText('Abgeschlossen')
    await expect(passenger('Anna Testgast')).toBeChecked()
  })
})
