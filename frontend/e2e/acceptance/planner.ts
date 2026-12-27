import { expect, type Locator, type Page } from '@playwright/test'

import type { Account } from './api'

// What a person does in the browser, in the words of the interface. If the interface changes, this file
// changes and the scenarios stay.

const [year, month, today] = new Intl.DateTimeFormat('sv-SE', { timeZone: 'Europe/Berlin' }).format(new Date()).split('-').map(Number)

// As in Date.UTC: the month counts from 0, and a day after its last one is in the next month.
function dayOf(ofYear: number, ofMonth: number, ofDay: number) {
  const date = new Date(Date.UTC(ofYear, ofMonth, ofDay))
  return {
    iso: date.toISOString().slice(0, 10),
    label: new Intl.DateTimeFormat('de-DE', { day: 'numeric', month: 'long', year: 'numeric', timeZone: 'UTC' }).format(date),
  }
}

// The 10th of the next month and the days after it: always ahead, and never the day the clock changes.
export const rideDate = (daysLater: number) => dayOf(year, month, 10 + daysLater)
export const rideDay = rideDate(0)

// So soon that a mail about it is urgent. About a later day it can wait for others for up to an hour (F12.6).
export const tomorrow = dayOf(year, month - 1, today + 1)

export type Passenger = {
  name: string
  // Takes over the data of a regular passenger from the suggestions.
  regular?: boolean
  phone?: string
  notes?: string
  from?: string
  to?: string
  pickup?: string
  appointment?: string
  dropOff?: string
  companion?: boolean
  aid?: string
  returnTrip?: { from?: string; to?: string; pickup: string }
}

export async function signIn(page: Page, account: Account) {
  await page.goto('/')
  await page.getByLabel('E-Mail-Adresse').fill(account.email)
  await page.getByLabel('Passwort', { exact: true }).fill(account.password)
  await page.getByRole('button', { name: 'Login', exact: true }).click()
}

export async function signOut(page: Page) {
  await openMenu(page)
  await page.getByRole('button', { name: 'Abmelden' }).click()
  await expect(page.getByRole('heading', { name: 'Login' })).toBeVisible()
}

export async function openMenu(page: Page) {
  await page.getByRole('button', { name: 'Navigation öffnen' }).click()
}

// The day in the calendar with all its rides.
export async function openRideDay(page: Page, date: number | typeof tomorrow = 0) {
  const { label } = typeof date === 'number' ? rideDate(date) : date
  const day = page.getByRole('button', { name: new RegExp(`(^|\\D)${label}`) })
  // The calendar opens on the current month, after saving a ride on the month of the ride.
  const dayDialog = page.getByRole('dialog', { name: new RegExp(label) })
  await expect(page.getByRole('button', { name: 'Nächster Zeitraum' })).toBeVisible()
  if (await day.count() === 0) await page.getByRole('button', { name: 'Nächster Zeitraum' }).click()
  await day.click()
  await expect(dayDialog).toBeVisible()
  return dayDialog
}

export async function startNewRide(page: Page) {
  await page.getByRole('button', { name: 'Fahrt', exact: true }).click()
  const form = page.getByRole('dialog', { name: 'Neue Fahrt erstellen' })
  await form.getByLabel('Datum der Fahrt').fill(rideDay.iso)
  return form
}

export async function chooseDriver(form: Locator, driver: Account, state: 'Fahrer zugewiesen' | 'Fahrer abwesend' = 'Fahrer zugewiesen') {
  await form.getByPlaceholder('Name des Fahrers').fill(driver.name)
  await form.getByRole('option', { name: driver.name }).click()
  await expect(form.getByText(state, { exact: true })).toBeVisible()
}

// "09:30" in the two lists for hour and minute.
export async function setTime(form: Locator, label: string, time: string) {
  const [hour, minute] = time.split(':')
  await form.getByLabel(`${label}: Stunde`, { exact: true }).selectOption(hour)
  await form.getByLabel(`${label}: Minute`, { exact: true }).selectOption(minute)
}

export async function expectTime(form: Locator, label: string, time: string) {
  const [hour, minute] = time.split(':')
  await expect(form.getByLabel(`${label}: Stunde`, { exact: true })).toHaveValue(hour)
  await expect(form.getByLabel(`${label}: Minute`, { exact: true })).toHaveValue(minute)
}

const passengerNames = (form: Locator) => form.getByPlaceholder('Name des Fahrgasts')

// The fields of one passenger, counted from 1 as in the form.
function passengerFields(form: Locator, number: number) {
  const field = (placeholder: string) => form.getByPlaceholder(placeholder, { exact: true }).nth(number - 1)
  const box = (name: string) => form.getByRole('checkbox', { name }).nth(number - 1)
  return {
    name: passengerNames(form).nth(number - 1),
    phone: field('Telefonnummer'),
    notes: field('Hinweise'),
    from: field('Abholadresse'),
    to: field('Zieladresse'),
    aid: field('z. B. Rollator'),
    companion: box('Begleitperson fährt mit'),
    returnTrip: box('Rückfahrt in dieser Fahrt'),
    remove: form.getByRole('button', { name: 'Entfernen' }).nth(number - 1),
  }
}

// The fields for the way back exist only for passengers who have one.
async function returnTripFields(form: Locator, number: number) {
  let index = 0
  for (let other = 1; other < number; other++) {
    if (await passengerFields(form, other).returnTrip.isChecked()) index++
  }
  return {
    from: form.getByLabel('Abholort Rückfahrt').nth(index),
    to: form.getByLabel('Ziel Rückfahrt').nth(index),
  }
}

const textFields = ['phone', 'notes', 'from', 'to', 'aid'] as const
const timeFields = { pickup: 'Abholung', appointment: 'Termin oder Ankunft', dropOff: 'Ausstieg' } as const

// A new ride starts with one empty passenger, which is filled first.
export async function addPassengers(form: Locator, passengers: Passenger[]) {
  for (const passenger of passengers) {
    const names = passengerNames(form)
    const isLastEmpty = await names.count() > 0 && await names.last().inputValue() === ''
    if (!isLastEmpty) await form.getByRole('button', { name: '+ Fahrgast hinzufügen' }).click()
    await fillPassenger(form, await names.count(), passenger)
  }
}

// Changes only what is given.
export async function fillPassenger(form: Locator, number: number, passenger: Partial<Passenger>) {
  const fields = passengerFields(form, number)
  if (passenger.name !== undefined) await fields.name.fill(passenger.name)
  if (passenger.regular) await form.getByRole('option', { name: passenger.name }).click()
  for (const key of textFields) {
    const value = passenger[key]
    if (value !== undefined) await fields[key].fill(value)
  }
  for (const [key, label] of Object.entries(timeFields)) {
    const value = passenger[key as keyof typeof timeFields]
    if (value !== undefined) await setTime(form, `${label} Fahrgast ${number}`, value)
  }
  if (passenger.companion !== undefined) await fields.companion.setChecked(passenger.companion)
  if (passenger.returnTrip) {
    await fields.returnTrip.check()
    const back = await returnTripFields(form, number)
    if (passenger.returnTrip.from !== undefined) await back.from.fill(passenger.returnTrip.from)
    if (passenger.returnTrip.to !== undefined) await back.to.fill(passenger.returnTrip.to)
    await setTime(form, `Abholung Rückfahrt Fahrgast ${number}`, passenger.returnTrip.pickup)
  }
}

export async function removePassenger(form: Locator, number: number) {
  await passengerFields(form, number).remove.click()
}

// Compares every field that is given, and that nobody else is in the form.
export async function expectPassengers(form: Locator, passengers: Passenger[]) {
  await expect(passengerNames(form)).toHaveCount(passengers.length)
  for (const [index, passenger] of passengers.entries()) {
    const number = index + 1
    const fields = passengerFields(form, number)
    await expect(fields.name).toHaveValue(passenger.name)
    for (const key of textFields) {
      const value = passenger[key]
      if (value !== undefined) await expect(fields[key]).toHaveValue(value)
    }
    for (const [key, label] of Object.entries(timeFields)) {
      const value = passenger[key as keyof typeof timeFields]
      if (value !== undefined) await expectTime(form, `${label} Fahrgast ${number}`, value)
    }
    await expect(fields.companion).toBeChecked({ checked: Boolean(passenger.companion) })
    await expect(fields.returnTrip).toBeChecked({ checked: Boolean(passenger.returnTrip) })
    if (passenger.returnTrip) {
      const back = await returnTripFields(form, number)
      if (passenger.returnTrip.from !== undefined) await expect(back.from).toHaveValue(passenger.returnTrip.from)
      if (passenger.returnTrip.to !== undefined) await expect(back.to).toHaveValue(passenger.returnTrip.to)
      await expectTime(form, `Abholung Rückfahrt Fahrgast ${number}`, passenger.returnTrip.pickup)
    }
  }
}

// Opens the ride of the day with "Bearbeiten". The form loads it again from the server; that answer is what is
// stored, including what the form does not show.
export async function editRide(page: Page, daysLater = 0) {
  const day = await openRideDay(page, daysLater)
  const answer = page.waitForResponse(response =>
    response.request().method() === 'GET' && /\/api\/v1\/rides\/\d+$/.test(new URL(response.url()).pathname))
  await day.getByRole('article').getByRole('button', { name: 'Bearbeiten' }).click()
  const form = page.getByRole('dialog', { name: 'Fahrt bearbeiten' })
  await expect(form).toBeVisible()
  return { form, stored: await (await answer).json() as StoredRide }
}

export type StoredRide = {
  teilnehmer: Array<{ id: number; vorname: string; nachname: string }>
  [field: string]: unknown
}

export async function closeForm(form: Locator) {
  await form.getByRole('button', { name: 'Abbrechen' }).click()
  await expect(form).toBeHidden()
}

// The sections of the ride with their seats, as "09:00 – 09:30 Uhr 2 belegt · 0 frei".
export function seatSections(container: Locator) {
  return container.locator('section', { hasText: 'Plätze je Fahrtabschnitt' }).last().getByRole('listitem')
}

export async function save(
  form: Locator,
  button: 'Fahrt erstellen' | 'Serie erstellen' | 'Änderungen übernehmen' | 'Ab diesem Termin übernehmen',
) {
  await form.getByRole('button', { name: button }).click()
  await expect(form).toBeHidden()
}

// The server refuses the ride: the form stays open with the reason.
export async function expectRefused(form: Locator, button: 'Fahrt erstellen' | 'Änderungen übernehmen', reason: string) {
  await form.getByRole('button', { name: button }).click()
  await expect(form.getByText(reason)).toBeVisible()
}
