import type { Browser, Locator, Page } from '@playwright/test'

import { createAccount, createInitiative, uniqueSuffix, type Account } from './api'
import { expect, test } from './fixtures'
import { openMenu, signIn, tomorrow } from './planner'

// What an admin writes for the start page reaches the people it is meant for, and nobody else.

const button = (scope: Page | Locator, name: string) => scope.getByRole('button', { name, exact: true })

type Notice = { title: string }

// The answer tells when the notices are there. Otherwise a page that is still loading would look like one without any.
async function loadNotices(page: Page, load: () => Promise<unknown>) {
  const answer = page.waitForResponse(response => response.url().endsWith('/api/v1/notifications/active'))
  await load()
  return await (await answer).json() as Notice[]
}

async function openDevice(browser: Browser, account: Account) {
  const page = await (await browser.newContext()).newPage()
  await loadNotices(page, () => signIn(page, account))
  return page
}

test('a notice is seen by the people it is meant for and by nobody else', { tag: '@F14' }, async ({ page, browser, initiative }) => {
  test.slow()
  const title = `Umleitung ${uniqueSuffix()}`
  const [admin, neighbour] = await Promise.all([
    createAccount('Admin', initiative.id, `Test Leitung ${uniqueSuffix()}`),
    createInitiative(8),
  ])
  const devices = {
    driver: await openDevice(browser, initiative.fahrer),
    disposition: await openDevice(browser, initiative.disposition),
    driverOfTheNeighbours: await openDevice(browser, neighbour.fahrer),
  }

  // Everybody opens the calendar again. Whoever is not named must not see the notice.
  async function expectSeenBy(names: Array<keyof typeof devices>, text = '') {
    for (const [name, device] of Object.entries(devices)) {
      const notices = await loadNotices(device, () => device.goto('/dashboard'))
      const isMeant = names.includes(name as keyof typeof devices)
      expect(notices.filter(notice => notice.title === title), name).toHaveLength(isMeant ? 1 : 0)
      const shown = device.getByRole('article').filter({ hasText: title })
      await expect(shown).toHaveCount(isMeant ? 1 : 0)
      if (isMeant) await expect(shown).toContainText(text)
    }
  }

  const row = page.getByRole('row').filter({ hasText: title })
  const saved = page.getByText('Mitteilung gespeichert.')

  await test.step('an admin writes to the drivers of one initiative', async () => {
    await signIn(page, admin)
    await openMenu(page)
    await button(page, 'Benachrichtigungen').click()
    await button(page, 'Neue Mitteilung').click()
    const form = page.getByRole('dialog', { name: 'Neue Mitteilung' })
    await form.getByLabel('Titel').fill(title)
    await form.getByLabel('Zielgruppe').selectOption({ label: 'Fahrer' })
    await form.getByLabel('Initiative (optional)').selectOption({ label: initiative.name })
    await form.getByLabel('Priorität').selectOption({ label: 'Warnung' })
    await form.getByLabel('Nachricht').fill('Die Testbrücke ist gesperrt.')
    await button(form, 'Mitteilung erstellen').click()
    await expect(saved).toBeVisible()
    await expect(row).toContainText('Aktiv')
    await expectSeenBy(['driver'], '(Warnung)')
  })

  const edit = async () => {
    await button(row, 'Bearbeiten').click()
    return page.getByRole('dialog', { name: 'Mitteilung bearbeiten' })
  }

  await test.step('changed, it reaches everybody of this initiative', async () => {
    const form = await edit()
    await form.getByLabel('Zielgruppe').selectOption({ label: 'Alle' })
    await form.getByLabel('Nachricht').fill('Die Testbrücke ist wieder frei.')
    await button(form, 'Änderungen speichern').click()
    await expect(saved).toBeVisible()
    await expectSeenBy(['driver', 'disposition'], 'Die Testbrücke ist wieder frei.')
  })

  await test.step('switched off it is gone, switched on it is back', async () => {
    await button(row, 'Deaktivieren').click()
    await expect(page.getByText('Mitteilung deaktiviert.')).toBeVisible()
    await expect(row).toContainText('Deaktiviert')
    await expectSeenBy([])
    await button(row, 'Aktivieren').click()
    await expect(page.getByText('Mitteilung aktiviert.')).toBeVisible()
    await expectSeenBy(['driver', 'disposition'])
  })

  await test.step('nobody sees it before its time', async () => {
    const form = await edit()
    await form.getByLabel('Gültig ab').fill(`${tomorrow.iso}T08:00`)
    await button(form, 'Änderungen speichern').click()
    await expect(saved).toBeVisible()
    await expect(row).toContainText('Geplant')
    await expectSeenBy([])
  })
})
