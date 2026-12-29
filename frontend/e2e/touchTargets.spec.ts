import { expect, test, type Locator } from '@playwright/test'

import { adminPages, heading, inList, openAsAdmin, passenger } from './adminPages'
import { findClippedText, findFieldsWithoutName, findSmallTargets, widenLetters } from './layout'
import { mockApi, type MockApi } from './mockApi'

// F15: every control of the master data and administration pages and of their dialogs is at least 44 x 44 px, on a
// phone and in the tables of a tablet held sideways. None of them has a link inside running text, which could stay
// smaller. The calendar, the rides and the own profile are in mobile.spec.ts.
// F20: every field on these pages has a name.

let api: MockApi
// Of the page and all its dialogs, so that one run lists every one of them.
let tooSmall: Set<string>
let nameless: Set<string>

test.beforeEach(async ({ page }) => {
  tooSmall = new Set()
  nameless = new Set()
  await widenLetters(page)
})

test.afterEach(() => {
  expect.soft([...tooSmall], 'controls at least 44 x 44 px').toEqual([])
  expect.soft([...nameless], 'every field has a name').toEqual([])
  expect(api.unhandled, 'every request of the page is answered by the mock').toEqual([])
})

// Measures the page as soon as the element is there.
async function measure(element: Locator) {
  await expect(element).toBeVisible()
  for (const target of await findSmallTargets(element.page(), { withDisabled: true })) tooSmall.add(target)
  for (const field of await findFieldsWithoutName(element.page())) nameless.add(field)
}

test('login and password pages', { tag: '@F15' }, async ({ page }) => {
  api = await mockApi(page)
  for (const [path, title] of [['/', 'Login'], ['/passwort-vergessen', 'Passwort vergessen'], ['/reset-password#token=test-token', 'Neues Passwort setzen'], ['/konto-aktivieren#token=test-token', 'Konto aktivieren']]) {
    await page.goto(path)
    await measure(heading(page, title))
  }
})

for (const { title, visit } of adminPages) {
  test(title, { tag: '@F15' }, async ({ page }) => {
    await visit(page, { open: async (path, answers) => (api = await openAsAdmin(page, path, answers)), measure })
  })
}

// Two numbers are no link.
for (const { what, telefonnummer, role } of [
  { what: 'a long phone number', telefonnummer: '01234/567890(Tochter)bittenurabendsanrufen', role: 'link' },
  { what: 'a field with two phone numbers', telefonnummer: '01234/567890,0170/1234567(Tochter)abends', role: null },
] as const) {
  test(`${what} of a passenger wraps`, { tag: '@F15' }, async ({ page }) => {
    api = await openAsAdmin(page, '/fahrgastinfos', { '/api/v1/passengers': [{ ...passenger, telefonnummer }] })
    await measure(inList(role ? page.getByRole(role, { name: telefonnummer }) : page.getByText(telefonnummer, { exact: true })))
    expect(await findClippedText(page), 'no text cut off by its box').toEqual([])
  })
}
