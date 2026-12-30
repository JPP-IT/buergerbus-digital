import { expect, test, type Page } from '@playwright/test'

import { expectMobileLayout, setBrowserFontSize } from './layout'
import { driver, mockApi, type MockApi } from './mockApi'

// F13: the dates of the G25 in the own profile and in the administration of the users. What the browser cannot read as a
// date is neither saved nor taken for an empty field.

let api: MockApi

test.afterEach(() => {
  expect(api.unhandled, 'every request of the page is answered by the mock').toEqual([])
})

const incomplete = 'Bitte gib das Datum vollständig ein oder lass das Feld ganz leer.'
const farAway = 'Das Datum muss zwischen 2020 und 2100 liegen.'

// Collects the two dates of each request to save the profile.
async function openForm(page: Page, own: boolean, naechsteG25 = '2029-11-05T00:00:00') {
  api = await mockApi(page, { signedIn: true, role: own ? 'fahrer' : 'admin' })
  const user = { ...driver, letzteG25: '2026-11-05T00:00:00', naechsteG25, version: 'v1' }
  const sent: (string | null)[][] = []
  await page.route(url => url.pathname === '/api/v1/users/me', route => route.fulfill({ json: own ? user : { ...user, id: 8, activeRole: 'admin', roles: ['admin'] } }))
  await page.route(url => url.pathname === `/api/v1/users/${driver.id}`, route => {
    if (route.request().method() === 'PUT') {
      const { letzteG25, naechsteG25, ort } = route.request().postDataJSON() as typeof user
      sent.push([letzteG25, naechsteG25])
      Object.assign(user, { letzteG25, naechsteG25, ort })
    }
    return route.fulfill({ json: user })
  })
  await page.goto(own ? '/profil' : `/users/${driver.id}/profile`)
  const edit = async () => { if (!own) await page.getByRole('button', { name: 'Profil bearbeiten' }).click() }
  await edit()
  const last = page.getByLabel('Letzte G25')
  const next = page.getByLabel('Nächste G25')
  await expect(last).toHaveValue('2026-11-05')
  await expect(next).toHaveValue(naechsteG25.slice(0, 10))
  const save = () => page.getByRole('button', { name: own ? 'Speichern' : 'Profil speichern', exact: true }).click()
  return { sent, last, next, save, edit }
}

for (const own of [true, false]) {
  const where = own ? 'the own profile' : 'the profile of a user'

  test.describe(where, () => {
    // With a keyboard a date has a stop for the day, the month and the year.
    test.describe('at a desk', () => {
      test.use({ viewport: { width: 1280, height: 900 }, isMobile: false, hasTouch: false, deviceScaleFactor: 1 })

      test('a date that is only half deleted is not saved as an empty one', { tag: '@F13' }, async ({ page }) => {
        const { sent, next, save } = await openForm(page, own)
        await next.focus()
        await page.keyboard.press('Tab')
        await page.keyboard.press('Tab')
        await page.keyboard.press('Backspace')
        await save()

        await expect(next).toBeFocused()
        await expect(next).toHaveAccessibleDescription(incomplete)
        await expect(next).toHaveAttribute('aria-invalid', 'true')
        await expect(page.getByText('Profil wurde gespeichert.')).toHaveCount(0)
        expect(sent).toEqual([])

        // Typed to its end, it counts again.
        await next.fill('2030-11-05')
        await expect(page.getByText(incomplete)).toHaveCount(0)
        await save()
        await expect(page.getByText('Profil wurde gespeichert.')).toBeVisible()
        expect(sent).toEqual([['2026-11-05', '2030-11-05']])
      })

      test('a year of two digits is not saved', { tag: '@F13' }, async ({ page }) => {
        const { sent, last, save } = await openForm(page, own)
        await last.focus()
        // The same number twice: the system decides whether the day or the month comes first.
        await page.keyboard.type('030327')
        await expect(last).toHaveValue('0027-03-03')
        await save()

        await expect(last).toBeFocused()
        await expect(last).toHaveAccessibleDescription(farAway)
        expect(sent).toEqual([])
      })
    })

    test('a date can still be left out', { tag: '@F13' }, async ({ page }) => {
      const { sent, next, save } = await openForm(page, own)
      await next.fill('')
      await save()
      await expect(page.getByText('Profil wurde gespeichert.')).toBeVisible()
      expect(sent).toEqual([['2026-11-05', null]])
    })

    // Saved before there was a limit: it does not keep anybody from saving something else, and it can be corrected.
    test('a former date far away can stay or be corrected', { tag: '@F13' }, async ({ page }) => {
      const { sent, next, save, edit } = await openForm(page, own, '0027-03-15T00:00:00')
      await page.getByLabel('Ort', { exact: true }).fill('Neustadt')
      await save()
      await expect(page.getByText('Profil wurde gespeichert.')).toBeVisible()
      expect(sent).toEqual([['2026-11-05', '0027-03-15']])

      await edit()
      await next.fill('0028-03-15')
      await save()
      await expect(next).toHaveAccessibleDescription(farAway)
      await expectMobileLayout(page)
      await next.fill('2028-03-15')
      await save()
      await expect.poll(() => sent).toEqual([['2026-11-05', '0027-03-15'], ['2026-11-05', '2028-03-15']])
    })

    test('what is wrong with a date is in sight on a phone with large letters', { tag: ['@F13', '@F20'] }, async ({ page }) => {
      await setBrowserFontSize(page, 200)
      const { sent, last, next, save } = await openForm(page, own)
      await last.fill('0027-03-15')
      await next.fill('2101-01-01')
      await save()

      // To the first one.
      await expect(last).toBeFocused()
      await expect(last).toBeInViewport({ ratio: 1 })
      await expect(page.getByText(farAway).first()).toBeInViewport({ ratio: 1 })
      await expect(next).toHaveAccessibleDescription(farAway)
      expect(sent).toEqual([])
    })
  })
}
