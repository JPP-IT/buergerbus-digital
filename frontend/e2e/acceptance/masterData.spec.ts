import type { Locator, Page } from '@playwright/test'

import { createRegularPassenger, createTargetAddress, type Initiative } from './api'
import { expect, test } from './fixtures'
import { rideDate, signIn } from './planner'

// Two people have the same form open. The details are in changedMeanwhile.spec.ts, here the forms meet the real server.

test.skip(({ isMobile }) => !isMobile, 'Einmal genügt.')

const button = (scope: Page | Locator, name: string | RegExp) => scope.getByRole('button', { name, exact: typeof name === 'string' })
const card = (page: Page, text: string) => page.getByRole('article').filter({ hasText: text })
const text = (dialog: Locator, name: string) => dialog.getByRole('textbox', { name })

type Form = { url: string; open: (page: Page, initiative: Initiative) => Promise<void>; mine: string; theirs: string }

const forms: Record<string, Form> = {
  passenger: {
    url: '/fahrgastinfos', mine: 'Hinweise', theirs: 'Adresse',
    async open(page) {
      await button(card(page, 'Musterfrau'), 'Details').click()
      await button(page, 'Bearbeiten').click()
    },
  },
  'target address': {
    url: '/zieladressen', mine: 'Hinweise', theirs: 'Adresse',
    async open(page) {
      await card(page, 'Testklinik').getByRole('button').click()
      await button(page, 'Bearbeiten').click()
    },
  },
  vehicle: {
    url: '/fahrzeuginfos', mine: 'Bemerkung', theirs: 'Status',
    async open(page) {
      await card(page, 'Testbus').getByRole('checkbox').check()
      await button(page, 'Daten bearbeiten').click()
    },
  },
  driver: {
    url: '/fahrerinfos', mine: 'Bemerkung', theirs: 'Ort',
    async open(page, { fahrer }) {
      await page.getByRole('checkbox', { name: `${fahrer.name} auswählen` }).check()
      await button(page, 'Bearbeiten').click()
    },
  },
}

test('nobody overwrites what somebody else has saved meanwhile', { tag: '@F13' }, async ({ page, context, initiative }) => {
  test.slow()
  await createRegularPassenger(initiative.id, { vorname: 'Anna', nachname: 'Musterfrau', adresse: 'Testweg 1' })
  await createTargetAddress(initiative.id, { bezeichnung: 'Testklinik', adresse: 'Testweg 1' })
  await signIn(page, initiative.disposition)
  await expect(button(page, 'Navigation öffnen')).toBeVisible()

  const somebodyElse = await context.newPage()
  for (const [name, form] of Object.entries(forms)) {
    await test.step(name, async () => {
      const [mine, theirs] = [page, somebodyElse].map(tab => tab.getByRole('dialog'))
      for (const tab of [page, somebodyElse]) {
        await tab.goto(form.url)
        await form.open(tab, initiative)
      }
      await text(theirs, form.theirs).fill('Von jemand anderem')
      await button(theirs, /speichern/i).click()
      await expect(theirs).toHaveCount(0)

      await text(mine, form.mine).fill('Von mir')
      await button(mine, /speichern/i).click()
      await expect(mine.getByRole('alert')).toContainText('inzwischen geändert')
      await expect(text(mine, form.theirs)).toHaveValue('Von jemand anderem')
      await button(mine, /speichern/i).click()
      await expect(mine).toHaveCount(0)

      await page.goto(form.url)
      await form.open(page, initiative)
      await expect(text(mine, form.mine)).toHaveValue('Von mir')
      await expect(text(mine, form.theirs)).toHaveValue('Von jemand anderem')
    })
  }
})

// The same data in two different forms: the own profile of the driver, and "Fahrerinfos".
test('a driver and the disposition do not overwrite each other', { tag: ['@F04', '@F13'] }, async ({ page, browser, initiative }) => {
  test.slow()
  const phone = await (await browser.newContext()).newPage()
  await signIn(page, initiative.disposition)
  await signIn(phone, initiative.fahrer)
  for (const device of [page, phone]) await expect(button(device, 'Navigation öffnen')).toBeVisible()
  const profile = phone.getByRole('main')
  const dialog = page.getByRole('dialog')
  const openDriver = async (name: string) => {
    await page.goto('/fahrerinfos')
    await page.getByRole('checkbox', { name: `${initiative.fahrer.name} auswählen` }).check()
    await button(page, name).click()
  }

  await test.step('the profile', async () => {
    await phone.goto('/profil')
    await expect(phone.getByLabel('E-Mail-Adresse')).toHaveValue(initiative.fahrer.email)
    await text(profile, 'Straße').fill('Vom Fahrer')
    await openDriver('Bearbeiten')
    await text(dialog, 'Telefonnummer').fill('0170 1234567')
    await button(dialog, 'Speichern').click()
    await expect(dialog).toHaveCount(0)

    await button(profile, 'Speichern').click()
    await expect(profile.getByRole('alert')).toContainText('Neu im Formular: Telefonnummer')
    await button(profile, 'Speichern').click()
    await expect(profile.getByText('Profil wurde gespeichert.')).toBeVisible()
    await openDriver('Bearbeiten')
    await expect(text(dialog, 'Straße und Hausnummer')).toHaveValue('Vom Fahrer')
    await expect(text(dialog, 'Telefonnummer')).toHaveValue('0170 1234567')
  })

  await test.step('an absence', async () => {
    await button(profile, 'Abwesenheit eintragen').click()
    await profile.getByLabel('Art').selectOption('Urlaub')
    await profile.getByLabel('Datum von').fill(rideDate(0).iso)
    await profile.getByLabel('Datum bis').fill(rideDate(1).iso)
    await button(profile, 'Abwesenheit speichern').click()
    await expect(profile.getByText('Die Abwesenheit wurde eingetragen.')).toBeVisible()

    await openDriver('Abwesenheiten')
    for (const place of [profile, dialog]) await button(place, /^Bearbeiten: Urlaub/).click()
    await profile.getByLabel('Datum bis').fill(rideDate(2).iso)
    await button(profile, 'Abwesenheit speichern').click()
    await expect(profile.getByText('Die Abwesenheit wurde geändert.')).toBeVisible()

    await dialog.getByLabel('Art').selectOption('Fortbildung')
    await button(dialog, 'Abwesenheit speichern').click()
    await expect(dialog.getByRole('alert')).toContainText('Neu im Formular: Ende')
    await expect(dialog.getByLabel('Datum bis')).toHaveValue(rideDate(2).iso)
    await button(dialog, 'Abwesenheit speichern').click()
    await expect(dialog.getByText('Die Abwesenheit wurde geändert.')).toBeVisible()
  })
})
