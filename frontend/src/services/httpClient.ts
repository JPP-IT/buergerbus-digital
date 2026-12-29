import { API_BASE_URL } from '../config/apiConfig'
import { readErrorMessage, withNetworkErrorMessage } from './errorMessage'

let accessToken: string | null = null
let refreshInFlight: Promise<string | null> | null = null

export function getStoredToken(): string | null {
  return accessToken
}

export function setStoredToken(token: string) {
  accessToken = token
}

export function clearStoredAuth() {
  accessToken = null
}

// The account an access token belongs to, under the name that the server uses for it.
function accountOf(token: string): string | null {
  try {
    const payload = JSON.parse(atob(token.split('.')[1].replace(/-/g, '+').replace(/_/g, '/'))) as Record<string, string>
    return payload['http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier'] ?? null
  } catch {
    return null
  }
}

// A new access token for the account of this one, or null if its login has ended. Whoever asks at the same time gets the
// same answer.
async function renew(token: string): Promise<string | null> {
  refreshInFlight ??= withNetworkErrorMessage(fetch(`${API_BASE_URL}/api/v1/auth/refresh`, { method: 'POST', credentials: 'include' }))
    .then(async refreshResponse => {
      if (refreshResponse.ok) return (await refreshResponse.json() as { token?: string }).token ?? null
      // Only this answer ends the login. During a short outage the cookie still counts.
      if (refreshResponse.status === 401) return null
      throw new Error(await readErrorMessage(refreshResponse, 'Die Anmeldung konnte nicht verlängert werden.'))
    })
    .finally(() => { refreshInFlight = null })
  const refreshedToken = await refreshInFlight
  // All tabs share the cookie. If somebody else has signed in since, this request must not be sent in their name.
  return refreshedToken && accountOf(token) === accountOf(refreshedToken) ? refreshedToken : null
}

/** After a change of the own account that the token has to tell. If it cannot be renewed, the old one is kept. */
export async function renewStoredToken(): Promise<void> {
  const token = getStoredToken()
  const refreshedToken = token ? await renew(token).catch(() => null) : null
  // Somebody may have signed out in the meantime.
  if (refreshedToken && getStoredToken()) setStoredToken(refreshedToken)
}

export async function apiFetch(
  input: RequestInfo | URL,
  init: RequestInit & { auth?: boolean } = {},
): Promise<Response> {
  const request = typeof input === 'string' && input.startsWith('/api/')
    ? `${API_BASE_URL}${input}`
    : input
  const authEnabled = init.auth !== false
  const token = authEnabled ? getStoredToken() : null

  const headers = new Headers(init.headers)

  if (authEnabled && token) {
    headers.set('Authorization', `Bearer ${token}`)
  }

  // Without a connection every page shows the same sentence instead of the text of the browser (F20).
  let response = await withNetworkErrorMessage(fetch(request, {
    ...init,
    headers,
    credentials: 'include',
  }))

  // Without a token there is no login to renew. The cookie may already belong to somebody else.
  if (response.status === 401 && token) {
    const refreshedToken = await renew(token)
    if (refreshedToken) {
      setStoredToken(refreshedToken)
      headers.set('Authorization', `Bearer ${refreshedToken}`)
      response = await withNetworkErrorMessage(fetch(request, { ...init, headers, credentials: 'include' }))
      if (response.status !== 401) return response
    }
    clearStoredAuth()
    window.dispatchEvent(new Event('bb:auth:unauthorized'))
  }

  return response
}
