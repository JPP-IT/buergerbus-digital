import { expect, test, type Page } from '@playwright/test'

import { findMails } from './adminPages'
import { mockApi, type MockApi } from './mockApi'

// F12: the administration sees what became of each mail, and why one has failed.

let api: MockApi

test.afterEach(() => {
  expect(api.unhandled, 'every request of the page is answered by the mock').toEqual([])
})

const settings = {
  temporaryParticipantRetentionDays: 30, inactivePassengerRetentionDays: 365, enableDriverAssignmentEmails: true,
  enableSelfRegistrationEmails: true, defaultRideDurationMinutes: 60, showDashboardNotifications: true,
  maxEmailAttempts: 5, emailHistoryRetentionDays: 90, maxEmailsPerMinute: 30, enableEmailHistoryCleanup: true,
  auditLogRetentionDays: 365, notificationRetentionDays: 90, updatedAtUtc: '2026-12-01T00:00:00Z',
}

const unclear = 'Unklar, ob die E-Mail angekommen ist: Der Versand wurde unterbrochen.'
const refused = 'SMTP-Versand fehlgeschlagen.'

const mails = [
  { subject: 'Rundmail unklar', status: 'Failed', attempts: 1, lastError: unclear },
  { subject: 'Rundmail abgelehnt', status: 'Failed', attempts: 5, lastError: refused },
  { subject: 'Rundmail angekommen', status: 'Sent', attempts: 0, lastError: null },
  // Is tried again by itself.
  { subject: 'Rundmail wartet', status: 'Pending', attempts: 1, lastError: refused },
].map((mail, index) => ({
  ...mail, id: `00000000-0000-0000-0000-00000000000${index + 1}`, emailType: 'GeneralInfo', recipient: 'e***@example.invalid',
  createdAtUtc: '2026-12-01T08:00:00Z', sentAtUtc: mail.status === 'Sent' ? '2026-12-01T08:01:00Z' : null, nextAttemptUtc: '2026-12-01T08:05:00Z',
}))

async function openMails(page: Page) {
  api = await mockApi(page, { signedIn: true, role: 'admin' })
  const answers: Record<string, unknown> = {
    dashboard: { pending: 1, processing: 0, sentToday: 1, failed: 2, activeAutomaticEmails: 2 },
    outbox: { items: mails, page: 1, pageSize: 25, totalCount: mails.length },
    templates: [],
  }
  await page.route(url => url.pathname === '/api/v1/admin/settings', route => route.fulfill({ json: settings }))
  await page.route(url => /^\/api\/v1\/admin\/email\/(dashboard|outbox|templates)$/.test(url.pathname),
    route => route.fulfill({ json: answers[new URL(route.request().url()).pathname.split('/').at(-1)!] }))
  await page.goto('/admin/email')
  await expect(page.getByText('4 Einträge', { exact: true })).toBeVisible()
}

const row = (page: Page, subject: string) => page.getByRole('row').filter({ hasText: subject })
const status = (page: Page, subject: string) => row(page, subject).getByRole('cell').nth(3)

test('a failed mail says why, so that nobody sends it twice without knowing', { tag: '@F12' }, async ({ page }) => {
  await openMails(page)

  await expect(row(page, 'Rundmail unklar').getByRole('button', { name: 'Erneut senden' })).toBeVisible()
  const reason = status(page, 'Rundmail unklar').getByText(unclear, { exact: true })
  await expect(reason).toBeVisible()
  // It wraps, so that a phone shows all of it at once.
  await reason.scrollIntoViewIfNeeded()
  await expect(reason).toBeInViewport({ ratio: 1 })
  await expect(status(page, 'Rundmail abgelehnt').getByText(refused, { exact: true })).toBeVisible()
  await expect(page.getByText('Bei 2 E-Mails ist der Versand gescheitert oder unklar. Der Grund steht in der Liste.', { exact: true })).toBeVisible()
})

test('a mail that was sent or is still waiting shows no reason', { tag: '@F12' }, async ({ page }) => {
  await openMails(page)

  await expect(status(page, 'Rundmail angekommen')).toHaveText('Gesendet')
  await expect(status(page, 'Rundmail wartet')).toHaveText('Wartend')
})

test('the details say that failed attempts are counted', { tag: '@F12' }, async ({ page }) => {
  await openMails(page)
  await row(page, 'Rundmail angekommen').getByRole('button', { name: 'Details öffnen' }).click()

  const attempts = page.getByRole('dialog', { name: 'Versandinformationen' }).getByRole('term').filter({ hasText: 'ersuche' })
  await expect(attempts).toHaveText('Fehlversuche')
  await expect(attempts.locator('xpath=following-sibling::dd[1]')).toHaveText('0 von höchstens 5')
})

test.describe('the search', () => {
  // More than a page of each, the ones about the winter behind all the others.
  const history = Array.from({ length: 60 }, (_, index) => ({
    ...mails[2], id: `m${index + 1}`, subject: `${index < 30 ? 'Sommerfahrplan' : 'Winterfahrplan'} ${index + 1}`,
  }))

  // before is asked first and may wait. Each request is kept with its search and its page.
  async function openHistory(page: Page, before: (search: string) => Promise<void> = async () => {}, entries: typeof mails = history) {
    await openMails(page)
    const asked: string[] = []
    await page.route(url => url.pathname === '/api/v1/admin/email/outbox', async route => {
      const query = new URL(route.request().url()).searchParams
      const search = query.get('search') ?? ''
      asked.push(`${search} ${query.get('page')}`)
      const json = findMails(route.request().url(), entries)
      await before(search)
      return route.fulfill({ json })
    })
    await page.getByRole('button', { name: 'Aktualisieren' }).click()
    await expect(page.getByText(`${entries.length} Einträge`, { exact: true })).toBeVisible()
    return { asked, search: page.getByLabel('Suche', { exact: true }), subjects: page.getByRole('row').getByRole('cell', { name: /fahrplan/ }) }
  }

  const settle = (page: Page) => page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))))

  function hold() {
    let goOn = () => {}
    const allowed = new Promise<void>(resolve => { goOn = resolve })
    return { goOn, allowed }
  }

  test('covers the whole history, starts on its first page and counts what it finds', { tag: '@F12' }, async ({ page }) => {
    const { asked, search, subjects } = await openHistory(page)
    await page.getByRole('button', { name: 'Weiter' }).click()
    await expect(page.getByText('Seite 2', { exact: true })).toBeVisible()

    await search.fill('winter')
    await expect(page.getByText('30 Einträge', { exact: true })).toBeVisible()
    await expect(page.getByText('Seite 1', { exact: true })).toBeVisible()
    await expect(subjects).toHaveCount(25)
    await page.getByRole('button', { name: 'Weiter' }).click()
    await expect(subjects).toHaveCount(5)
    await expect(subjects.last()).toHaveText('Winterfahrplan 60')
    await expect(page.getByRole('button', { name: 'Weiter' })).toBeDisabled()
    expect(asked.slice(-2)).toEqual(['winter 1', 'winter 2'])
  })

  // The server reads the whole history for every search.
  test('does not ask for every single letter', { tag: '@F12' }, async ({ page }) => {
    await page.clock.install()
    const { asked, search } = await openHistory(page)
    await page.clock.pauseAt(Date.now() + 60_000)
    const before = asked.length

    await search.pressSequentially('Winter')
    await page.clock.runFor(300)
    await expect(page.getByText('30 Einträge', { exact: true })).toBeVisible()
    expect(asked.slice(before)).toEqual(['Winter 1'])
  })

  test('an answer that comes late does not take the place of a newer one', { tag: '@F12' }, async ({ page }) => {
    const { goOn, allowed } = hold()
    const { asked, search } = await openHistory(page, async text => { if (text) await allowed })
    await search.fill('winter')
    await expect.poll(() => asked.at(-1)).toBe('winter 1')
    await search.fill('')
    await expect.poll(() => asked.at(-1)).toBe(' 1')
    await expect(page.getByText('60 Einträge', { exact: true })).toBeVisible()

    const answered = page.waitForResponse(response => response.url().includes('search=winter'))
    goOn()
    await (await answered).finished()
    await settle(page)
    await expect(page.getByText('60 Einträge', { exact: true })).toBeVisible()
  })

  test('stays when a mail is on its way again only after it was typed', { tag: '@F12' }, async ({ page }) => {
    const { goOn, allowed } = hold()
    const { search } = await openHistory(page, undefined, [...history, mails[1]])
    await page.route(url => url.pathname.endsWith('/retry'), async route => {
      await allowed
      return route.fulfill({ json: {} })
    })
    await search.fill('abgelehnt')
    await expect(page.getByText('1 Eintrag', { exact: true })).toBeVisible()
    await page.getByRole('button', { name: 'Erneut senden' }).click()
    await search.fill('winter')
    await expect(page.getByText('30 Einträge', { exact: true })).toBeVisible()

    goOn()
    await expect(page.getByText('E-Mail erneut in die Warteschlange eingereiht.')).toBeVisible()
    await page.waitForLoadState('networkidle')
    await settle(page)
    await expect(page.getByText('30 Einträge', { exact: true })).toBeVisible()
  })

  // Its address is stored shortened, and a part of it would find nothing without a word about the reason.
  test('says how to find a mail that was sent', { tag: '@F12' }, async ({ page }) => {
    await openHistory(page)
    // Nor would it say that the mail in the list may have gone to somebody else.
    await expect(page.getByText(/Adressen gesendeter E-Mails sind gekürzt.*ganzen Adresse.*auch Mails an andere Adressen mit demselben Anfangsbuchstaben/)).toBeVisible()
  })

  // The result of another search would look like that of this one, and on a phone the message above the list is out of sight.
  test('a search that cannot be loaded does not show what was found before', { tag: ['@F12', '@F20'] }, async ({ page }) => {
    const { search, subjects } = await openHistory(page)
    await page.route(url => url.searchParams.get('search') === 'winter', route => route.fulfill({ status: 503, json: {} }))
    await search.fill('winter')
    await expect(page.getByRole('cell', { name: 'Die Liste konnte nicht geladen werden.' })).toBeVisible()
    await expect(subjects).toHaveCount(0)
    await expect(page.getByText(/^\d+ Einträge$/)).toHaveCount(0)
    await expect(page.getByRole('button', { name: 'Weiter' })).toBeDisabled()

    await page.unrouteAll({ behavior: 'wait' })
    await search.fill('')
  })
})

test('on a phone only the list scrolls sideways and not the page', { tag: '@F12' }, async ({ page }) => {
  await openMails(page)

  // The card around the list cuts off what the list itself does not scroll.
  await expect(page.getByRole('table').locator('..')).toHaveCSS('overflow-x', 'auto')
  expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBe(0)
})
