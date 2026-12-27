import { expect, test, type Locator, type Page } from '@playwright/test'

import { footerLink, inList, invited, mail, notification, openAsAdmin, settings, sitePage } from './adminPages'
import { setBrowserFontSize, widenLetters } from './layout'
import { initiatives, mockApi } from './mockApi'

// F20: the button may be far down the page, and its answer stands further up or below the screen. Whoever pressed it
// sees the answer without searching for it, also when the same answer comes once more.

const sizes = [
  { percent: 100, width: 360, height: 740 },
  { percent: 200, width: 360, height: 740 },
  { percent: 200, width: 740, height: 360 },
]

type Answer = { title: string; open: (page: Page) => Promise<unknown>; press: (page: Page) => Promise<void>; answer: (page: Page) => Locator; once?: boolean }

const click = (name: string) => (page: Page) => page.getByRole('button', { name, exact: true }).click()
const text = (words: string) => (page: Page) => page.getByText(words, { exact: true })
const many = <T extends object>(entry: T, change: (index: number) => Partial<T>) => Array.from({ length: 8 }, (_, index) => ({ ...entry, ...change(index + 1) }))
const refuse = (page: Page, method: string, path: string) =>
  page.route(url => url.pathname === path, route => route.request().method() === method ? route.fulfill({ status: 500 }) : route.fallback())

const openMails = (page: Page) => openAsAdmin(page, '/admin/email', {
  '/api/v1/admin/settings': settings,
  '/api/v1/admin/email/templates': [],
  '/api/v1/admin/email/dashboard': { pending: 0, processing: 0, sentToday: 1, failed: 1, activeAutomaticEmails: 2 },
  '/api/v1/admin/email/outbox': { items: many({ ...mail, status: 'Failed', lastError: 'Postfach voll' }, index => ({ id: `m${index}` })), page: 1, pageSize: 25, totalCount: 8 },
  '/api/v1/admin/email/outbox/m8/retry': {},
  '/api/v1/admin/broadcast-emails': { recipientCount: 3 },
})

const answers: Answer[] = [
  {
    title: 'settings that are saved',
    open: page => openAsAdmin(page, '/admin/einstellungen', { '/api/v1/admin/settings': settings }),
    press: click('Speichern'), answer: text('Einstellungen gespeichert.'),
  },
  {
    title: 'settings that are refused',
    open: async page => {
      await openAsAdmin(page, '/admin/einstellungen', { '/api/v1/admin/settings': settings })
      await refuse(page, 'PUT', '/api/v1/admin/settings')
    },
    press: click('Speichern'), answer: text('Einstellungen konnten nicht gespeichert werden.'),
  },
  {
    title: 'a mail to everybody without a subject',
    open: openMails, press: click('Versand vorbereiten'), answer: text('Betreff und Nachricht sind erforderlich.'),
  },
  {
    title: 'a mail to everybody that is sent',
    open: openMails,
    press: async page => {
      await page.getByLabel('Betreff').fill('Winterfahrplan')
      await page.getByLabel('Nachricht').fill('Ab Januar gelten neue Zeiten.')
      await click('Versand vorbereiten')(page)
      await click('Jetzt senden')(page)
    },
    answer: text('Rundmail an 3 Empfänger zur Zustellung eingereiht.'),
  },
  {
    title: 'a mail that is sent again',
    open: openMails, press: page => page.getByRole('button', { name: 'Erneut senden' }).last().click(), answer: text('E-Mail erneut in die Warteschlange eingereiht.'),
  },
  {
    title: 'a notice that is switched off',
    open: page => openAsAdmin(page, '/admin/benachrichtigungen', {
      '/api/v1/admin/notifications': many(notification, index => ({ id: `n${index}` })), '/api/v1/admin/notifications/n8/deactivate': { ...notification, id: 'n8', isActive: false },
    }),
    press: page => page.getByRole('button', { name: 'Deaktivieren' }).last().click(), answer: text('Mitteilung deaktiviert.'), once: true,
  },
  {
    title: 'a notice that is saved',
    open: page => openAsAdmin(page, '/admin/benachrichtigungen', {
      '/api/v1/admin/notifications': many(notification, index => ({ id: `n${index}` })), '/api/v1/admin/notifications/n8': { ...notification, id: 'n8' },
    }),
    press: async page => {
      await page.getByRole('button', { name: 'Bearbeiten' }).last().click()
      await click('Änderungen speichern')(page)
    },
    answer: text('Mitteilung gespeichert.'),
  },
  {
    title: 'a page of the footer',
    open: page => openAsAdmin(page, '/admin/seiten', { '/api/v1/admin/pages': { pages: many(sitePage, index => ({ id: `p${index}` })) }, '/api/v1/admin/pages/p8': { ...sitePage, id: 'p8' } }),
    press: async page => {
      await page.getByRole('button', { name: 'Bearbeiten' }).last().click()
      await page.getByRole('button', { name: /speichern/i }).click()
    },
    answer: text('Seite wurde aktualisiert.'),
  },
  {
    title: 'a link of the footer',
    open: page => openAsAdmin(page, '/admin/footer-links', {
      '/api/v1/admin/pages': { pages: [sitePage] }, '/api/v1/admin/footer-links': { links: many(footerLink, index => ({ id: `f${index}` })) }, '/api/v1/admin/footer-links/f8': { ...footerLink, id: 'f8' },
    }),
    press: async page => {
      await page.getByRole('button', { name: 'Bearbeiten' }).last().click()
      await page.getByRole('button', { name: /speichern/i }).click()
    },
    answer: text('Footer-Link wurde aktualisiert.'),
  },
  {
    title: 'a vehicle that is deleted',
    open: async page => {
      await openAsAdmin(page, '/fahrzeuginfos', { '/api/v1/initiatives/options': initiatives })
      await page.route(url => url.pathname === '/api/v1/vehicles/1', route => route.request().method() === 'DELETE' ? route.fulfill({ status: 204 }) : route.fallback())
    },
    press: async page => {
      await inList(page.getByRole('checkbox')).check()
      await click('Fahrzeug löschen')(page)
      await page.getByRole('dialog').getByRole('button', { name: 'Fahrzeug löschen' }).click()
    },
    answer: text('Fahrzeug wurde gelöscht.'), once: true,
  },
  {
    title: 'an initiative that is changed',
    open: page => openAsAdmin(page, '/initiativen', { '/api/v1/admin/initiatives': many(initiatives[0], index => ({ id: index, name: `Testinitiative ${index}` })), '/api/v1/admin/initiatives/8': initiatives[0] }),
    press: async page => {
      await page.getByRole('button', { name: 'Bearbeiten' }).filter({ visible: true }).last().click()
      await page.getByRole('dialog').getByRole('button', { name: /speichern/i }).click()
    },
    answer: text('Initiative wurde erfolgreich aktualisiert.'),
  },
  {
    title: 'the profile of a user',
    open: page => openAsAdmin(page, `/users/${invited.id}/profile`, { [`/api/v1/users/${invited.id}`]: invited }),
    press: async page => {
      await click('Profil bearbeiten')(page)
      await click('Profil speichern')(page)
    },
    answer: text('Profil wurde gespeichert.'),
  },
  {
    title: 'what the drivers may do',
    open: async page => {
      await mockApi(page, { signedIn: true, role: 'disponent' })
      await page.goto('/fahrerinfos')
    },
    press: page => page.getByRole('checkbox', { name: /selbst übernehmen und wieder abgeben/ }).click(), answer: page => page.getByText(/^Gespeichert\. Fahr/),
  },
  {
    title: 'a kind of mail that cannot be chosen',
    open: async page => {
      await mockApi(page, { signedIn: true })
      await refuse(page, 'PUT', '/api/v1/users/me/mail-settings')
      await page.goto('/profil')
    },
    press: page => page.getByRole('region', { name: 'E-Mails' }).getByRole('checkbox').last().click(), answer: page => page.getByRole('region', { name: 'E-Mails' }).getByRole('alert'),
  },
]

// Scrolling to an answer takes a frame or two.
const settle = (page: Page) => page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(() => requestAnimationFrame(resolve)))))

for (const { percent, width, height } of sizes) {
  test.describe(`letters at ${percent} % on ${width}x${height}`, () => {
    test.beforeEach(async ({ page }) => {
      await page.setViewportSize({ width, height })
      await setBrowserFontSize(page, percent)
      await widenLetters(page)
    })

    for (const { title, open, press, answer, once } of answers) {
      test(`the answer is in sight: ${title}`, { tag: '@F20' }, async ({ page }) => {
        await open(page)
        for (const attempt of once ? ['first'] : ['first', 'second']) {
          await press(page)
          await expect(answer(page), `the ${attempt} answer`).toBeVisible()
          await settle(page)
          await expect(answer(page), `the ${attempt} answer`).toBeInViewport({ ratio: 1 })
        }
      })
    }

    test('a number that is not one is explained where it stands', { tag: '@F20' }, async ({ page }) => {
      await openAsAdmin(page, '/admin/einstellungen', { '/api/v1/admin/settings': settings })
      for (const label of ['Standardfahrtdauer (Minuten)', 'Änderungsprotokoll (Tage)']) {
        const field = page.getByLabel(label)
        await field.fill('1.09')
        await click('Speichern')(page)
        await expect(field).toBeFocused()
        await expect(field).toHaveAccessibleDescription(/^Bitte eine ganze Zahl von \d+ bis \d+ eingeben\.$/)
        await settle(page)
        await expect(field).toBeInViewport({ ratio: 1 })
        await expect(page.getByText(/^Bitte eine ganze Zahl von/)).toBeInViewport({ ratio: 1 })
        await field.fill('60')
      }
    })
  })
}

test('an empty history says so where the screen shows it', { tag: '@F20' }, async ({ page }) => {
  await openMails(page)
  await page.getByLabel('Suche', { exact: true }).fill('nichts davon')
  // The cell is as wide as the table, which scrolls sideways in its box.
  const beyondTheBox = await page.getByRole('cell', { name: 'Keine Versandereignisse gefunden.' }).evaluate(cell => {
    const words = document.createRange()
    words.selectNodeContents(cell)
    return words.getBoundingClientRect().right - cell.closest('table')!.parentElement!.getBoundingClientRect().right
  })
  expect(beyondTheBox).toBeLessThanOrEqual(0)
})
