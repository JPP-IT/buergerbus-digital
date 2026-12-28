import { randomInt, randomUUID } from 'node:crypto'

import { expect } from '@playwright/test'

import { backendUrl, frontendUrl, mailpitUrl } from './environment'

// Prepares what a scenario starts with. The scenario itself only uses the browser.

export type Account = { name: string; email: string; password: string }
export type Vehicle = { id: number; kennzeichen: string; bezeichnung: string; kapazitaet: number }
export type Initiative = { id: number; name: string; disposition: Account; fahrer: Account; bus: Vehicle }

// Any of the admins from globalSetup.ts, so that none of them reaches the limit for invitations.
async function asAdmin<T>(method: 'GET' | 'POST', path: string, body?: unknown): Promise<T> {
  const tokens = JSON.parse(process.env.ACCEPTANCE_ADMIN_TOKENS ?? '[]') as string[]
  const response = await fetch(`${backendUrl}${path}`, {
    method,
    headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${tokens[randomInt(tokens.length)]}` },
    body: body === undefined ? undefined : JSON.stringify(body),
  })
  if (!response.ok) throw new Error(`${method} ${path}: ${response.status} ${await response.text()}`)
  return await response.json() as T
}

// Short and unique, so that every test and every retry starts with names of its own.
export function uniqueSuffix() {
  return randomUUID().slice(0, 8)
}

const latestMailTo = (email: string) => `query=${encodeURIComponent(`to:"${email}"`)}`

// The newest mail to an address, as the mail program shows it.
export function mailPageUrl(email: string) {
  return `${mailpitUrl}/view/latest.html?${latestMailTo(email)}`
}

// The server sends its mails every ten seconds. Whoever has had a mail before names a part of the next one.
export async function waitForMail(email: string, part = '') {
  let text = ''
  await expect.poll(async () => {
    const response = await fetch(`${mailpitUrl}/view/latest.txt?${latestMailTo(email)}`)
    text = response.ok ? await response.text() : ''
    return response.ok && text.includes(part)
  }, { message: `Mail an ${email} ${part}`.trim(), timeout: 30_000 }).toBe(true)
  return text
}

export async function createAccount(role: 'Admin' | 'Disponent' | 'Fahrer' | 'Gast', initiativeId: number, name: string): Promise<Account> {
  const account = { name, email: `${name.toLowerCase().replaceAll(' ', '.')}@example.invalid`, password: 'Synthetic-password-1!' }
  const roles = await asAdmin<Array<{ id: number; name: string }>>('GET', '/api/v1/roles')
  const roleId = roles.find(entry => entry.name === role)?.id
  await asAdmin('POST', '/api/v1/users', { name, email: account.email, roleId, initiativeId })
  await acceptInvitation(account)
  return account
}

// Nobody can set a password for somebody else, so the invitation is accepted like a person would do it.
export async function acceptInvitation(account: Account) {
  const link = (await waitForMail(account.email)).match(/\/konto-aktivieren#token=([\w%-]+)/)
  if (!link) throw new Error(`Die Einladung an ${account.email} enthält keinen Link.`)
  const response = await fetch(`${backendUrl}/api/v1/auth/reset-password`, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      Origin: frontendUrl,
      // Everybody accepts the invitation at home. From one address the server takes only 60 passwords in 15 minutes.
      'X-Forwarded-For': `198.51.100.${randomInt(1, 255)}`,
      'X-Forwarded-Proto': 'http',
    },
    body: JSON.stringify({ token: decodeURIComponent(link[1]), newPassword: account.password }),
  })
  if (!response.ok) throw new Error(`Konto ${account.email}: ${response.status} ${await response.text()}`)
}

// An initiative with one planner, one driver and one bus.
export async function createInitiative(seats: number): Promise<Initiative> {
  const suffix = uniqueSuffix()
  const { id, name } = await asAdmin<{ id: number; name: string }>('POST', '/api/v1/admin/initiatives', {
    name: `Testinitiative ${suffix}`,
  })
  const [bus, disposition, fahrer] = await Promise.all([
    asAdmin<Vehicle>('POST', '/api/v1/vehicles', {
      kennzeichen: `XX-${suffix}`,
      bezeichnung: 'Testbus',
      kapazitaet: seats,
      kilometerstand: 1000,
      betriebsaufnahme: '2026-01-01',
      initiativeId: id,
      status: 'Einsatzbereit',
    }),
    createAccount('Disponent', id, `Test Disposition ${suffix}`),
    createAccount('Fahrer', id, `Test Fahrer ${suffix}`),
  ])
  return { id, name, disposition, fahrer, bus }
}

// A regular passenger whose data the form of a ride takes over.
export async function createRegularPassenger(initiativeId: number, passenger: Record<string, string>) {
  await asAdmin('POST', '/api/v1/passengers', { ...passenger, aktiv: true, initiativeId })
}

export async function createTargetAddress(initiativeId: number, address: Record<string, string>) {
  await asAdmin('POST', '/api/v1/target-addresses', { ...address, initiativeId })
}
