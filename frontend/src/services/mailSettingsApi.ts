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
  | 'Mietanfragen'

export type MailSettings = {
  arten: Array<{ art: MailKind; ausgewaehlt: boolean }>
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

export function getMailSettings(): Promise<MailSettings> {
  return inTurn(async () => {
    const response = await apiFetch(url)
    if (!response.ok) {
      throw new Error(await readErrorMessage(response, 'Deine E-Mail-Auswahl konnte nicht geladen werden.'))
    }
    return response.json()
  })
}

// Only what changes. Everything else stays, also what another tab has chosen in the meantime.
export function chooseMails(arten: Partial<Record<MailKind, boolean>>): Promise<void> {
  const account = localStorage.getItem(ACCOUNT_KEY)
  return inTurn(async () => {
    // It is no longer their choice.
    if (localStorage.getItem(ACCOUNT_KEY) !== account) throw new Error('Inzwischen ist jemand anderes angemeldet.')

    const response = await apiFetch(url, {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ arten }),
    })
    if (!response.ok) {
      throw new Error(await readErrorMessage(response, 'Die Auswahl konnte nicht gespeichert werden.'))
    }
  })
}
