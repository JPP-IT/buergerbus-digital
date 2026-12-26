import type { Locator, Page } from '@playwright/test'

import { createRegularPassenger, createTargetAddress, type Initiative } from './api'
import { expect, test } from './fixtures'
import { signIn } from './planner'

// Two people have the same form open. The details are in changedMeanwhile.spec.ts, here all four forms meet the real server.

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
