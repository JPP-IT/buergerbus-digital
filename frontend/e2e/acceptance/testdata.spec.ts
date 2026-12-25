import { execFile } from 'node:child_process'
import { fileURLToPath } from 'node:url'

import { acceptInvitation, uniqueSuffix, type Account } from './api'
import { admin, backendUrl } from './environment'
import { expect, test } from './fixtures'
import { signIn } from './planner'

// tests/testdaten.mjs fills a test environment. Here it runs against the backend of the acceptance tests.

const script = fileURLToPath(new URL('../../../tests/testdaten.mjs', import.meta.url))

function createTestData(args: string[], env: Record<string, string> = {}) {
  return new Promise<{ code: number; output: string }>(resolve => {
    const child = execFile(process.execPath, [script, ...args], {
      env: { ...process.env, TESTDATEN_ADMIN_EMAIL: admin.email, TESTDATEN_ADMIN_PASSWORT: admin.password, ...env },
    }, (error, stdout, stderr) => resolve({ code: error ? Number(error.code ?? 1) : 0, output: stdout + stderr }))
    child.stdin?.end()
  })
}

// The script has no screen of its own, and an account may only sign in five times a minute.
test.skip(({ isMobile }) => isMobile, 'Einmal genügt.')

test('the test data are there for the invited people', { tag: '@P3' }, async ({ page }) => {
  const suffix = uniqueSuffix()
  const created = await createTestData([backendUrl, `--zusatz=${suffix}`, '--ja'])
  expect(created.output).toContain(`Testinitiative C ${suffix}`)
  expect(created.code).toBe(0)
  expect(created.output).not.toContain(admin.password)

  const disposition: Account = { name: `Test Disposition B ${suffix}`, email: `disposition.b.${suffix}@example.invalid`, password: 'Synthetic-password-1!' }
  await acceptInvitation(disposition)
  await signIn(page, disposition)
  await expect(page.getByRole('button', { name: 'Navigation öffnen' })).toBeVisible()

  // The script plans for the next ten days. Yesterday is included, so the time zone of the computer does not matter.
  const day = (days: number) => new Date(Date.now() + days * 86_400_000).toISOString().slice(0, 10)
  const rides = await page.evaluate(async ({ url, from, to }) => {
    const { token } = await (await fetch(`${url}/api/v1/auth/refresh`, { method: 'POST', credentials: 'include' })).json() as { token: string }
    return await (await fetch(`${url}/api/v1/rides?from=${from}&to=${to}`, { headers: { Authorization: `Bearer ${token}` } })).json() as Array<{ titel: string; status: string; fahrerId: number | null }>
  }, { url: backendUrl, from: day(-1), to: day(14) })
  expect(rides).toHaveLength(6)
  expect(rides.filter(ride => ride.fahrerId !== null)).toHaveLength(2)
  expect(rides.filter(ride => ride.status === 'Gespeichert')).toHaveLength(1)

  await test.step('a second run with the same names changes nothing', async () => {
    const again = await createTestData([backendUrl, `--zusatz=${suffix}`, '--ja'])
    expect(again.code).toBe(1)
    expect(again.output).toContain('gibt es schon')
  })
})

test('nothing is created without a clear yes', { tag: '@P3' }, async () => {
  const suffix = uniqueSuffix()
  const asked = await createTestData([backendUrl, `--zusatz=${suffix}`])
  expect(asked.code).toBe(1)
  expect(asked.output).toContain('Nichts angelegt.')

  // Passwords and data only over HTTPS, except to the own computer.
  const unencrypted = await createTestData(['http://test.example.invalid', '--ja'])
  expect(unencrypted.code).toBe(1)
  expect(unencrypted.output).toContain('https://')
})
