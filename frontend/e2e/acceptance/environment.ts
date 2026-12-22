// Where the parts of the acceptance tests run, see playwright.acceptance.config.ts. Not the ports of the
// development or of the other browser tests, so that both can run at the same time.
export const frontendPort = 4174
export const backendPort = 5080
export const smtpPort = 1027
export const mailpitPort = 8027

export const frontendUrl = `http://127.0.0.1:${frontendPort}`
export const backendUrl = `http://127.0.0.1:${backendPort}`
export const mailpitUrl = `http://127.0.0.1:${mailpitPort}`

// The first admin of the throwaway database. The account exists nowhere else.
export const admin = { email: 'admin@example.invalid', password: 'Synthetic-admin-password-1!' }

// Each run gets a database of its own on the same MariaDB as the backend tests.
export function databaseConnection() {
  const server = process.env.BUERGERBUS_TEST_MARIADB
  if (!server) {
    throw new Error('BUERGERBUS_TEST_MARIADB ist nicht gesetzt, siehe README, Abschnitt „Abnahmeszenarien“.')
  }
  if (!/(^|;)\s*(server|host)\s*=\s*(localhost|127\.0\.0\.1|::1)\s*(;|$)/i.test(server)) {
    throw new Error('BUERGERBUS_TEST_MARIADB muss auf eine lokale MariaDB zeigen.')
  }
  return `${server.replace(/;\s*$/, '')};Database=buergerbus_e2e_${Date.now()}`
}
