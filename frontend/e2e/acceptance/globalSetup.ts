import { admin, backendUrl, mailpitUrl } from './environment'

// Playwright starts backend and frontend before this and hands the environment on to every test.
export default async function globalSetup() {
  await fetch(`${mailpitUrl}/readyz`).catch(() => {
    throw new Error(`Das Test-Postfach (Mailpit) antwortet nicht unter ${mailpitUrl}, siehe README, Abschnitt „Abnahmeszenarien“.`)
  })

  // Once for all tests: an account may only sign in five times a minute.
  const response = await fetch(`${backendUrl}/api/v1/auth/login`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(admin),
  })
  if (!response.ok) throw new Error(`Anmeldung des Test-Admins: ${response.status} ${await response.text()}`)
  process.env.ACCEPTANCE_ADMIN_TOKEN = ((await response.json()) as { token: string }).token
}
