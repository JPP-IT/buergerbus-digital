import { API_BASE_URL } from '../config/apiConfig'
import { ACCOUNT_KEY } from './auth'
import { readErrorMessage } from './errorMessage'
import { apiFetch } from './httpClient'

// As the enum "Mailarten" of the server.
export type MailKind =
  | 'NeueFahrten'
  | 'EigeneAnmeldungen'
  | 'Aenderungen'
  | 'KurzfristigeAenderungen'
  | 'Absagen'
  | 'FahrerGesucht'
  | 'UebernommeneFahrten'
  | 'Mietanfragen'

// The overview is chosen with its time. Off is false, like every other mail.
export type MailChoices = Partial<Record<MailKind, boolean>> & { Tagesuebersicht?: string | false }

type MailSettings = {
  arten: Array<{ art: MailKind; ausgewaehlt: boolean }>
  // Missing for whoever gets no overview at all.
  tagesuebersicht?: { um: string | null } | null
}

const url = `${API_BASE_URL}/api/v1/users/me/mail-settings`

// One request after the other: of two quick clicks on the same mail the last one has to win, and whoever leaves the
// profile and comes back while something is still being saved has to see the result.
let last: Promise<unknown> = Promise.resolve()

function inTurn<T>(request: () => Promise<T>): Promise<T> {
  const result = last.then(request)
  last = result.catch(() => undefined)
  return result
}

// In the order of the profile.
export function getMailSettings(): Promise<MailChoices> {
  return inTurn(async () => {
    const response = await apiFetch(url)
    if (!response.ok) {
      throw new Error(await readErrorMessage(response, 'Deine E-Mail-Auswahl konnte nicht geladen werden.'))
    }
    const { arten, tagesuebersicht }: MailSettings = await response.json()
    const choices: MailChoices = Object.fromEntries(arten.map(({ art, ausgewaehlt }) => [art, ausgewaehlt]))
    return tagesuebersicht ? { ...choices, Tagesuebersicht: tagesuebersicht.um ?? false } : choices
  })
}

// Only what changes. Everything else stays, also what another tab has chosen in the meantime.
// Answers whether it has been saved: what is outdated by then is left out.
export function chooseMails({ Tagesuebersicht: um, ...arten }: MailChoices, isOutdated: () => boolean): Promise<boolean> {
  const account = localStorage.getItem(ACCOUNT_KEY)
  return inTurn(async () => {
    // With the arrow keys a time runs through all the hours in between. Only the last one is meant.
    if (um && !isOutdated()) await new Promise((resolve) => setTimeout(resolve, 500))
    if (isOutdated()) return false
    // It is no longer their choice. Nothing may wait between this and the request.
    if (localStorage.getItem(ACCOUNT_KEY) !== account) throw new Error('Inzwischen ist jemand anderes angemeldet.')

    const response = await apiFetch(url, {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(um === undefined ? { arten } : { arten, tagesuebersicht: { um: um || null } }),
    })
    if (!response.ok) {
      throw new Error(await readErrorMessage(response, 'Die Auswahl konnte nicht gespeichert werden.'))
    }
    return true
  })
}
