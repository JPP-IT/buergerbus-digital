import { defineConfig } from '@playwright/test'

// Mobile views (F15) and readability (F20) against the Vite dev server; e2e/mockApi.ts answers every
// API request with synthetic data, so no backend or database is needed.
const port = 4173
const baseURL = `http://127.0.0.1:${port}`

export default defineConfig({
  testDir: './e2e',
  // These run against the real backend, see playwright.acceptance.config.ts.
  testIgnore: 'acceptance/**',
  fullyParallel: true,
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 1 : 0,
  reporter: process.env.CI ? [['list'], ['github'], ['html', { open: 'never' }]] : 'list',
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
      // Both the mobile layout (F15) and the readability (F20).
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
      testMatch: /mobile\.spec\.ts/,
      use: {
        browserName: 'chromium',
        viewport: { width: 768, height: 1024 },
        deviceScaleFactor: 2,
        isMobile: true,
        hasTouch: true,
      },
    },
    {
      // A tablet held sideways, where the calendar switches to its wide layout and the lists become tables.
      name: 'tablet-landscape',
      testMatch: /(mobile|touchTargets)\.spec\.ts/,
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
      testMatch: /mobile\.spec\.ts/,
      use: {
        browserName: 'chromium',
        viewport: { width: 844, height: 390 },
        deviceScaleFactor: 3,
        isMobile: true,
        hasTouch: true,
      },
    },
    {
      // The disposition plans at a desk: the readability of the core views (F20) and the calendar (F10) on a common
      // laptop screen.
      name: 'desktop',
      testMatch: /(readability|calendar)\.spec\.ts/,
      use: {
        browserName: 'chromium',
        viewport: { width: 1280, height: 800 },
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
