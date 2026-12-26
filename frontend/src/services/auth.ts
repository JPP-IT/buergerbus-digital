import { API_BASE_URL } from '../config/apiConfig'
import { readErrorMessage } from './errorMessage'
import { apiFetch } from './httpClient'
import type { LoginCredentials, LoginResponse, RefreshTokenResponse } from '../types/Login'

export const LOGOUT_PENDING_KEY = 'bb:logout-pending'
// Whose login this browser has. The other tabs notice when it is somebody else's.
export const ACCOUNT_KEY = 'bb:account'

// Until the server has confirmed the logout, the cookie would sign this browser in again.
export function isLogoutPending(): boolean {
  return localStorage.getItem(LOGOUT_PENDING_KEY) !== null
}

export async function login(
  credentials: LoginCredentials,
): Promise<LoginResponse> {
  // Whoever was signed in before is signed out on the server first: afterwards the cookie belongs to somebody else.
  if (isLogoutPending()) await logout().catch(() => undefined)

  const response = await apiFetch(`${API_BASE_URL}/api/v1/auth/login`, {
    method: 'POST',
    auth: false,
    headers: {
      'Content-Type': 'application/json',
    },
    body: JSON.stringify(credentials),
  })

  if (!response.ok) {
    throw new Error(await readErrorMessage(response, 'Login fehlgeschlagen.'))
  }

  localStorage.removeItem(LOGOUT_PENDING_KEY)
  const result = await response.json() as LoginResponse
  if (result.success) localStorage.setItem(ACCOUNT_KEY, String(result.user.id))
  return result
}

// null if nobody is signed in. An outage is an error instead: the login still counts afterwards.
export async function refreshToken(): Promise<RefreshTokenResponse | null> {
  const response = await apiFetch(`${API_BASE_URL}/api/v1/auth/refresh`, {
    method: 'POST',
    auth: false,
    credentials: 'include',
    headers: {
      'Content-Type': 'application/json',
    },
  })

  if (!response.ok) {
    if (response.status === 401) return null
    if (response.status === 429) {
      throw new Error('Zu viele Versuche. Bitte warte kurz und versuche es erneut.')
    }
    throw new Error(await readErrorMessage(response, 'Die Anmeldung konnte nicht geprüft werden.'))
  }

  return response.json()
}

export async function logout(): Promise<void> {
  localStorage.setItem(LOGOUT_PENDING_KEY, 'true')
  const response = await apiFetch(`${API_BASE_URL}/api/v1/auth/logout`, { method: 'POST', auth: false, credentials: 'include' })
  if (!response.ok) throw new Error('Abmelden fehlgeschlagen.')
  localStorage.removeItem(LOGOUT_PENDING_KEY)
}
