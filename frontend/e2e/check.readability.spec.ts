import { expect, test } from '@playwright/test'

import { findAccessibilityProblems } from './readability'

// The check itself (F20), on a page of its own: an empty date field, partly under the bar at the end of a form.
const formWith = (field: string, isCovered = false) => `<!doctype html><html lang="de"><title>Formular</title><body style="margin:0;font-size:16px">
  <main><h1>Formular</h1><label>Datum <input type="date" style="position:absolute;top:200px;left:20px;width:200px;height:44px;${field}"></label></main>
  ${isCovered ? '<div style="position:absolute;top:210px;left:0;width:360px;height:90px;background:#fff"><button style="color:#111;background:#eee">Speichern</button></div>' : ''}
</body></html>`

test('an empty field that is partly covered is no contrast problem', { tag: '@F20' }, async ({ page }) => {
  await page.setContent(formWith('color:#111;background:#fff', true))
  expect(await findAccessibilityProblems(page)).toEqual([])
})

for (const { name, field } of [
  { name: 'too little contrast', field: 'color:#aaa;background:#fff' },
  { name: 'a background that cannot be decided', field: 'color:#111;background:linear-gradient(#fff,#eee)' },
]) {
  test(`an empty field with ${name} is a problem`, { tag: '@F20' }, async ({ page }) => {
    await page.setContent(formWith(field))
    expect(await findAccessibilityProblems(page)).toEqual([expect.stringMatching(/^color-contrast.*: input: /)])
  })
}
