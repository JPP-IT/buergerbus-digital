import { API_BASE_URL } from '../config/apiConfig'
import { withNetworkErrorMessage } from './errorMessage'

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

  if (response.status === 401 && authEnabled) {
    refreshInFlight ??= withNetworkErrorMessage(fetch(`${API_BASE_URL}/api/v1/auth/refresh`, { method: 'POST', credentials: 'include' }))
      .then(async refreshResponse => refreshResponse.ok ? (await refreshResponse.json() as { token?: string }).token ?? null : null)
      .finally(() => { refreshInFlight = null })
    const refreshedToken = await refreshInFlight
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
