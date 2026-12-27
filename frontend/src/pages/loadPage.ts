/**
 * After an update the files that an open page still asks for are gone, and some browsers remember a file they could not
 * load until the page itself is loaded again. That happens here, but only once in a row. Every address remembers it on
 * its own, so that a page that loads does not send another one around in circles. The login stays, the cookie renews it.
 * Without the server the page itself would not come back either, so it stays and says what is missing.
 */
export async function loadPage<Page>(importPage: () => Promise<Page>): Promise<Page> {
  const { pathname } = window.location
  const reloadedKey = `bb:reloaded:${pathname}`
  try {
    const page = await importPage()
    sessionStorage.removeItem(reloadedKey)
    return page
  } catch (error) {
    const isServerThere = await fetch('/', { method: 'HEAD', cache: 'no-store' }).then(({ ok }) => ok, () => false)
    // Whoever has gone on to another page in the meantime may be typing there.
    if (!isServerThere || window.location.pathname !== pathname || sessionStorage.getItem(reloadedKey)) throw error
    sessionStorage.setItem(reloadedKey, 'true')
    window.location.reload()
    // Nothing more to show until the page is gone.
    return new Promise<never>(() => undefined)
  }
}
