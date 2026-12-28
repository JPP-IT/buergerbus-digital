import { createAccount, uniqueSuffix } from './api'
import { admin, backendUrl, mailpitUrl } from './environment'

// Playwright starts backend and frontend before this and hands the environment on to every test.
export default async function globalSetup() {
  await fetch(`${mailpitUrl}/readyz`).catch(() => {
    throw new Error(`Das Test-Postfach (Mailpit) antwortet nicht unter ${mailpitUrl}, siehe README, Abschnitt „Abnahmeszenarien“.`)
  })

  // Once for all tests: an account may only sign in five times a minute.
  const { token, user } = await signInAsAdmin(admin)
  process.env.ACCEPTANCE_ADMIN_TOKENS = JSON.stringify([token])

  // It may only invite 60 people in 15 minutes as well, and every test needs at least two. So several admins share that.
  const others = await Promise.all([1, 2, 3].map(async number =>
    signInAsAdmin(await createAccount('Admin', user.initiative.id, `Test Vorbereitung ${number} ${uniqueSuffix()}`))))
  process.env.ACCEPTANCE_ADMIN_TOKENS = JSON.stringify([token, ...others.map(other => other.token)])
}

async function signInAsAdmin({ email, password }: { email: string; password: string }) {
  const response = await fetch(`${backendUrl}/api/v1/auth/login`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ email, password }),
  })
  if (!response.ok) throw new Error(`Anmeldung des Test-Admins: ${response.status} ${await response.text()}`)
  return await response.json() as { token: string; user: { initiative: { id: number } } }
}
