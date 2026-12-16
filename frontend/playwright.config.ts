import { defineConfig } from '@playwright/test'

// Mobile views (F15) against the Vite dev server; e2e/mockApi.ts answers every API request with
// synthetic data, so no backend or database is needed.
const port = 4173
const baseURL = `http://127.0.0.1:${port}`

export default defineConfig({
  testDir: './e2e',
  fullyParallel: true,
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 1 : 0,
  reporter: process.env.CI ? [['list'], ['github']] : 'list',
  use: {
    baseURL,
    locale: 'de-DE',
    timezoneId: 'Europe/Berlin',
    trace: 'retain-on-failure',
  },
  projects: [
    {
      // The smallest width F15 asks for; many Android phones are this narrow.
      name: 'smartphone',
      use: {
        browserName: 'chromium',
        viewport: { width: 360, height: 740 },
        deviceScaleFactor: 3,
        isMobile: true,
        hasTouch: true,
      },
    },
    {
      name: 'tablet',
      use: {
        browserName: 'chromium',
        viewport: { width: 768, height: 1024 },
        deviceScaleFactor: 2,
        isMobile: true,
        hasTouch: true,
      },
    },
    {
      // A tablet held sideways, where the calendar switches to its wide layout.
      name: 'tablet-landscape',
      use: {
        browserName: 'chromium',
        viewport: { width: 1024, height: 768 },
        deviceScaleFactor: 2,
        isMobile: true,
        hasTouch: true,
      },
    },
    {
      // A phone held sideways: wide enough for the tablet layout, but very low.
      name: 'smartphone-landscape',
      use: {
        browserName: 'chromium',
        viewport: { width: 844, height: 390 },
        deviceScaleFactor: 3,
        isMobile: true,
        hasTouch: true,
      },
    },
  ],
  webServer: {
    // Without the lock check, so that the tests also run beside a dev server of the same project.
    command: `npx vite --host 127.0.0.1 --port ${port} --strictPort --bypass-lock`,
    url: baseURL,
    reuseExistingServer: !process.env.CI,
    timeout: 120_000,
    // The API itself is answered inside the browser; the address only has to be the same origin.
    env: { VITE_API_BASE_URL: baseURL },
  },
})
