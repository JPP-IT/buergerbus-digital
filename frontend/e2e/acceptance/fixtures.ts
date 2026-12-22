import { test as base } from '@playwright/test'

import { createInitiative, type Initiative } from './api'

type Fixtures = {
  // Seats of the only bus of the initiative.
  seats: number
  // New for every test, so that no scenario sees the rides of another one.
  initiative: Initiative
}

export const test = base.extend<Fixtures>({
  seats: [8, { option: true }],
  initiative: async ({ seats }, provide) => {
    await provide(await createInitiative(seats))
  },
})

export { expect } from '@playwright/test'
