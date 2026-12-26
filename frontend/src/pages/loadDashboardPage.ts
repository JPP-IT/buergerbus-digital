const RELOADED_KEY = 'bb:calendar-reloaded'

const importDashboardPage = () => import('./DashboardPage')

/**
 * Some browsers remember a file they could not load until the page itself is loaded again. That happens here, but only
 * once in a row. The login stays, the cookie renews it.
 */
export async function loadDashboardPage() {
  try {
    const page = await importDashboardPage()
    sessionStorage.removeItem(RELOADED_KEY)
    return page
  } catch (error) {
    if (sessionStorage.getItem(RELOADED_KEY)) throw error
    sessionStorage.setItem(RELOADED_KEY, 'true')
    window.location.reload()
    // Nothing more to show until the page is gone.
    return new Promise<never>(() => undefined)
  }
}

/** The calendar has the most code of all pages. Loaded ahead, it is there as soon as somebody is logged in. */
export function preloadDashboardPage() {
  // Nobody is waiting for it yet. Whoever opens the calendar tries again.
  importDashboardPage().catch(() => undefined)
}
