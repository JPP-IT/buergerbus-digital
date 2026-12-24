export const loadDashboardPage = () => import('./DashboardPage')

/** The calendar has the most code of all pages. Loaded ahead, it is there as soon as somebody is logged in. */
export function preloadDashboardPage() {
  // Without a connection the page itself asks for it again.
  loadDashboardPage().catch(() => undefined)
}
