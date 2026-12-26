import { loadPage } from './loadPage'

const importDashboardPage = () => import('./DashboardPage')

export const loadDashboardPage = () => loadPage(importDashboardPage)

/** The calendar has the most code of all pages. Loaded ahead, it is there as soon as somebody is logged in. */
export function preloadDashboardPage() {
  // Nobody is waiting for it yet. Whoever opens the calendar tries again.
  importDashboardPage().catch(() => undefined)
}
