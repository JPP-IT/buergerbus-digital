import { defineConfig } from '@playwright/test'

import {
  admin, backendPort, backendUrl, databaseConnection, frontendPort, frontendUrl, smtpPort,
} from './e2e/acceptance/environment'

// The five acceptance scenarios (P7) clicked through like a person would do it: the built frontend, the real
// backend and an empty MariaDB. MariaDB and Mailpit have to run already, see README, "Abnahmeszenarien".
// The other browser tests (playwright.config.ts) answer the API inside the browser instead.
const outDir = 'node_modules/.tmp/acceptance'

export default defineConfig({
  testDir: './e2e/acceptance',
  outputDir: './test-results/acceptance',
  globalSetup: './e2e/acceptance/globalSetup.ts',
  fullyParallel: true,
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 1 : 0,
  // Invitations are sent every ten seconds, and most scenarios wait for one of them.
  timeout: 90_000,
  expect: { timeout: 10_000 },
  reporter: process.env.CI ? [['list'], ['github'], ['html', { open: 'never' }]] : 'list',
  use: {
    baseURL: frontendUrl,
    // A click that waits for longer names its line; otherwise only the whole test would run out of time.
    actionTimeout: 15_000,
    browserName: 'chromium',
    locale: 'de-DE',
    timezoneId: 'Europe/Berlin',
    trace: 'retain-on-failure',
  },
  projects: [
    { name: 'desktop', use: { viewport: { width: 1280, height: 800 } } },
    {
      name: 'smartphone',
      use: { viewport: { width: 360, height: 740 }, deviceScaleFactor: 3, isMobile: true, hasTouch: true },
    },
  ],
  webServer: [
    {
      name: 'backend',
      command: 'dotnet run --project ../backend --configuration Release --no-launch-profile',
      url: `${backendUrl}/health/ready`,
      // A server that is already there may run other code or another database.
      reuseExistingServer: false,
      timeout: 240_000,
      // Synthetic values only; they are valid for this run and its throwaway database.
      env: {
        ASPNETCORE_ENVIRONMENT: 'Production',
        ASPNETCORE_URLS: `http://127.0.0.1:${backendPort}`,
        ConnectionStrings__Default: databaseConnection(),
        CORS_ALLOWED_ORIGINS: frontendUrl,
        FRONTEND_URL: frontendUrl,
        // The tests may name the address somebody comes from, as the reverse proxy does, see acceptInvitation.
        ReverseProxy__KnownProxy: '127.0.0.1',
        SEED_ADMIN_EMAIL: admin.email,
        SEED_ADMIN_PASSWORD: admin.password,
        SEED_INITIATIVE_NAME: 'Default',
        JWT_SECRET: 'Synthetic key of the acceptance tests, valid for one run only',
        JWT_ISSUER: 'buergerbus-e2e',
        JWT_AUDIENCE: 'buergerbus-e2e',
        JWT_EXPIRES_MINUTES: '60',
        EMAIL_SMTP_HOST: '127.0.0.1',
        EMAIL_SMTP_PORT: String(smtpPort),
        EMAIL_FROM_ADDRESS: 'buergerbus@example.invalid',
        EMAIL_FROM_NAME: 'Bürgerbus Test',
        EMAIL_USE_SSL: 'false',
        Logging__LogLevel__Default: 'Warning',
      },
    },
    {
      name: 'frontend',
      // The build as it is delivered, not the dev server.
      command: `npx vite build --outDir ${outDir} --emptyOutDir --logLevel warn && npx vite preview --outDir ${outDir} --host 127.0.0.1 --port ${frontendPort} --strictPort`,
      url: frontendUrl,
      reuseExistingServer: false,
      timeout: 120_000,
      env: { VITE_API_BASE_URL: backendUrl },
    },
  ],
})
