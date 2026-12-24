import { expect, test } from '@playwright/test'

import { adminPages, openAsAdmin } from './adminPages'
import type { MockApi } from './mockApi'
import { expectReadable } from './readability'

// F20: contrast and text size of the master data and administration pages and of their dialogs, in the light and the
// dark theme. The core views are in readability.spec.ts.

let api: MockApi

test.afterEach(() => {
  expect(api.unhandled, 'every request of the page is answered by the mock').toEqual([])
})

for (const { title, visit } of adminPages) {
  test(title, { tag: '@F20' }, async ({ page }) => {
    await visit(page, {
      open: async (path, answers) => (api = await openAsAdmin(page, path, answers)),
      measure: async element => {
        await expect(element).toBeVisible()
        // The preview of a mail runs no script, so axe would wait for it for ever. Its colours are those of the mail.
        await page.locator('iframe[sandbox]').evaluateAll(frames => frames.forEach(frame => frame.remove()))
        // Both themes in one visit. The class is all that the choice in the profile sets.
        for (const dark of [true, false]) {
          await page.evaluate(value => document.documentElement.classList.toggle('dark', value), dark)
          await expectReadable(page)
        }
      },
    })
  })
}
