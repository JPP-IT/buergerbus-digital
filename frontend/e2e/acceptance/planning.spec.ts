import type { Locator, Page } from '@playwright/test'

import { createAccount, uniqueSuffix } from './api'
import { expect, test } from './fixtures'
import { addPassengers, chooseDriver, closeForm, editRide, expectTime, openRideDay, rideDate, save, setTime, signIn, startNewRide } from './planner'

// What the disposition plans beyond a single ride: a series, a bus or a driver that is not available, and two people
// at the same ride. The details are in the tests of the interface and of the server, here both work together.

const button = (scope: Page | Locator, name: string | RegExp) => scope.getByRole('button', { name, exact: typeof name === 'string' })

test('a series is planned, changed from one date on and deleted from there', { tag: '@F09' }, async ({ page, initiative }) => {
  test.slow()
  // Loaded again each time, so that nothing comes from the calendar before.
  const day = async (daysLater: number) => {
    await page.goto('/dashboard')
    return openRideDay(page, daysLater)
  }
  const change = async (daysLater: number, departure: string, { andFollowing }: { andFollowing: boolean }) => {
    await page.goto('/dashboard')
    const { form } = await editRide(page, daysLater)
    await form.getByRole('radio', { name: andFollowing ? 'Diesen und alle folgenden Termine ändern' : 'Nur diesen Termin ändern' }).check()
    await setTime(form, 'Abfahrt', departure)
    await save(form, andFollowing ? 'Ab diesem Termin übernehmen' : 'Änderungen übernehmen')
  }

  await test.step('three dates in one go', async () => {
    await signIn(page, initiative.disposition)
    const form = await startNewRide(page)
    await form.getByLabel('Fahrzeug', { exact: true }).selectOption(String(initiative.bus.id))
    await setTime(form, 'Abfahrt', '09:00')
    await addPassengers(form, [{ name: 'Anna Testgast', from: 'Testweg 1', to: 'Testpraxis', pickup: '09:15' }])
    await form.getByLabel('Wiederholung').selectOption({ label: 'Täglich' })
    await form.getByRole('spinbutton', { name: 'Anzahl Termine' }).fill('3')
    await expect(form.getByText('3 Termine:')).toBeVisible()
    await save(form, 'Serie erstellen')
    for (const later of [0, 1, 2]) await expect((await day(later)).getByRole('article')).toContainText('09:00')
    await expect(await day(3)).toContainText('Keine Fahrten an diesem Tag')
  })

  await test.step('a change from the second date on leaves the first one alone', async () => {
    await change(1, '08:50', { andFollowing: true })
    await expect((await day(0)).getByRole('article')).toContainText('09:00')
    for (const later of [1, 2]) await expect((await day(later)).getByRole('article')).toContainText('08:50')
  })

  await test.step('a date with a change of its own keeps it, and the planner is told', async () => {
    await change(2, '08:40', { andFollowing: false })
    await change(1, '08:30', { andFollowing: true })
    await expect(page.getByRole('status').filter({ hasText: '1 Termin blieb unverändert' })).toBeVisible()
    await expect((await day(1)).getByRole('article')).toContainText('08:30')
    await expect((await day(2)).getByRole('article')).toContainText('08:40')
  })

  await test.step('deleted from the second date on, the first one stays', async () => {
    const second = await day(1)
    await button(second, 'Löschen').click()
    await button(second, 'Diesen und alle folgenden').click()
    await expect(second.getByRole('article')).toHaveCount(0)
    await expect(await day(2)).toContainText('Keine Fahrten an diesem Tag')
    await expect((await day(0)).getByRole('article')).toContainText('09:00')
  })
})

test('a blocked bus and an absent driver are named, and the ride can still be saved', { tag: ['@F04', '@F09', '@F18', '@F19'] }, async ({ page, browser, initiative }) => {
  test.slow()
  const phone = await (await browser.newContext()).newPage()

  await test.step('the driver enters an absence', async () => {
    await signIn(phone, initiative.fahrer)
    await expect(button(phone, 'Navigation öffnen')).toBeVisible()
    await phone.goto('/profil')
    await button(phone, 'Abwesenheit eintragen').click()
    const form = phone.getByRole('form', { name: 'Abwesenheit eintragen' })
    await form.getByLabel('Art').selectOption('Urlaub')
    await form.getByLabel('Datum von').fill(rideDate(0).iso)
    await form.getByLabel('Datum bis').fill(rideDate(0).iso)
    await button(form, 'Abwesenheit speichern').click()
    await expect(phone.getByText('Die Abwesenheit wurde eingetragen.')).toBeVisible()
  })

  await test.step('the disposition blocks the bus for the same day', async () => {
    await signIn(page, initiative.disposition)
    await expect(button(page, 'Navigation öffnen')).toBeVisible()
    await page.goto('/fahrzeuginfos')
    await page.getByRole('checkbox', { name: /auswählen$|^Ausgewählt$/ }).check()
    await button(page, 'Daten bearbeiten').click()
    const vehicle = page.getByRole('dialog')
    await button(vehicle, 'Sperrzeiten').click()
    await vehicle.getByLabel('Gesperrt von').fill(rideDate(0).iso)
    await vehicle.getByLabel('Letzter Tag').fill(rideDate(0).iso)
    await vehicle.getByLabel('Grund').fill('Werkstatt')
    await button(vehicle, 'Sperrzeit eintragen').click()
    await expect(vehicle.getByText('Die Sperrzeit wurde eingetragen.')).toBeVisible()
  })

  await test.step('both are asked about before the ride is saved', async () => {
    await page.goto('/dashboard')
    const form = await startNewRide(page)
    await form.getByLabel('Fahrzeug', { exact: true }).selectOption(String(initiative.bus.id))
    await chooseDriver(form, initiative.fahrer, 'Fahrer abwesend')
    await setTime(form, 'Abfahrt', '10:00')
    await addPassengers(form, [{ name: 'Anna Testgast', from: 'Testweg 1', to: 'Testpraxis', pickup: '10:15' }])
    await button(form, 'Fahrt erstellen').click()
    const question = form.getByRole('alert')
    await expect(question).toContainText('Werkstatt')
    await expect(question).toContainText('abwesend (Urlaub)')
    await button(form, 'Trotzdem speichern').click()
    await expect(form).toBeHidden()

    await page.goto('/dashboard')
    const planned = await openRideDay(page)
    await expect(planned.getByRole('region', { name: 'Gesperrte Fahrzeuge' })).toContainText('Werkstatt')
    await expect(planned.getByRole('article')).toContainText('Fahrer abwesend:')
  })

  await test.step('the driver is asked before taking a ride in the own absence', async () => {
    await phone.goto('/dashboard')
    const today = await openRideDay(phone)
    const ride = today.getByRole('article')
    await expect(ride).toContainText('Du bist abwesend:')
    await button(ride, 'Abmelden').click()
    await button(ride, 'Anmelden').click()
    await button(today, 'Abbrechen').click()
    await expect(button(ride, 'Anmelden')).toBeVisible()
    await button(ride, 'Anmelden').click()
    await button(today, 'Trotzdem anmelden').click()
    await expect(button(ride, 'Abmelden')).toBeVisible()
  })
})

test('two people change the same ride and no change is lost', { tag: '@F13' }, async ({ page, browser, initiative }) => {
  test.slow()
  await signIn(page, initiative.disposition)
  const form = await startNewRide(page)
  await form.getByLabel('Fahrzeug', { exact: true }).selectOption(String(initiative.bus.id))
  await setTime(form, 'Abfahrt', '09:00')
  await addPassengers(form, [
    { name: 'Anna Testgast', from: 'Testweg 1', to: 'Testpraxis', pickup: '09:15' },
    { name: 'Bernd Testgast', from: 'Testweg 2', to: 'Testmarkt', pickup: '09:20' },
  ])
  await save(form, 'Fahrt erstellen')

  const colleague = await createAccount('Disponent', initiative.id, `Test Vertretung ${uniqueSuffix()}`)
  const somebodyElse = await (await browser.newContext()).newPage()
  await signIn(somebodyElse, colleague)
  const mine = (await editRide(page)).form
  const theirs = (await editRide(somebodyElse)).form

  await setTime(theirs, 'Abfahrt', '08:45')
  await theirs.getByPlaceholder('Hinweise', { exact: true }).nth(1).fill('Klingelt an der Tür')
  await save(theirs, 'Änderungen übernehmen')

  await mine.getByPlaceholder('Hinweise', { exact: true }).first().fill('Kommt mit Hund')
  await button(mine, 'Änderungen übernehmen').click()
  await expect(mine.getByRole('alert')).toContainText('Diese Fahrt wurde inzwischen geändert.')
  await expect(mine.getByRole('alert')).toContainText(`von ${colleague.name}`)
  await button(mine, 'Aktuellen Stand laden').click()
  await expect(mine.getByRole('alert')).toContainText('Deine Eingaben sind noch da.')
  await expectTime(mine, 'Abfahrt', '08:45')
  await expect(mine.getByPlaceholder('Hinweise', { exact: true }).first()).toHaveValue('Kommt mit Hund')
  await save(mine, 'Änderungen übernehmen')

  await page.goto('/dashboard')
  const stored = (await editRide(page)).form
  await expectTime(stored, 'Abfahrt', '08:45')
  await expect(stored.getByPlaceholder('Hinweise', { exact: true }).first()).toHaveValue('Kommt mit Hund')
  await expect(stored.getByPlaceholder('Hinweise', { exact: true }).nth(1)).toHaveValue('Klingelt an der Tür')
  await closeForm(stored)
})
