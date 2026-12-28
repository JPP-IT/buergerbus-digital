import { API_BASE_URL } from '../config/apiConfig'
import { readErrorMessage } from './errorMessage'
import { readError } from './fahrtApi'
import { apiFetch } from './httpClient'
import type { UserProfile } from '../types/UserProfile'

export type ChangePasswordRequest = {
  currentPassword: string
  newPassword: string
}

export type ChangePasswordResponse = {
  // Every token from before has ended. Without a new one this login has ended as well.
  newToken: string | null
  message: string
}

type UpdateFahrerProfileRequest = {
  bemerkung?: string | null
  aktiv?: boolean | null
}

type UpdateUserProfileRequest = {
  username: string
  vorname?: string | null
  nachname?: string | null
  strasse?: string | null
  postleitzahl?: string | null
  ort?: string | null
  telefonnummer?: string | null
  fuehrerscheinklasse?: string | null
  letzteG25?: string | null
  naechsteG25?: string | null
  bemerkung?: string | null
  aktiv?: boolean | null
  fahrer?: UpdateFahrerProfileRequest | null
  version?: string
}

export async function getCurrentUserProfile(): Promise<UserProfile> {
  const response = await apiFetch(`${API_BASE_URL}/api/v1/users/me`, {
    method: 'GET',
    headers: {
      'Content-Type': 'application/json',
    },
  })

  if (!response.ok) {
      if (response.status === 403) {
        throw new Error('Keine Berechtigung.')
      }
    throw new Error(await readErrorMessage(response, 'Profil konnte nicht geladen werden.'))
  }

  return response.json()
}

export async function getUserProfileById(userId: number): Promise<UserProfile> {
  const response = await apiFetch(`${API_BASE_URL}/api/v1/users/${userId}`, {
    method: 'GET',
    headers: {
      'Content-Type': 'application/json',
    },
  })

  if (!response.ok) {
    if (response.status === 403) {
      throw new Error('Keine Berechtigung.')
    }
    throw new Error(await readErrorMessage(response, 'Profil konnte nicht geladen werden.'))
  }

  return response.json()
}

export async function updateUserProfile(userId: number, request: UpdateUserProfileRequest): Promise<UserProfile> {
  const response = await apiFetch(`${API_BASE_URL}/api/v1/users/${userId}`, {
    method: 'PUT',
    headers: {
      'Content-Type': 'application/json',
    },
    body: JSON.stringify(request),
  })

  if (!response.ok) {
      if (response.status === 403) {
        throw new Error('Keine Berechtigung.')
      }
    throw await readError(response, 'Profil konnte nicht gespeichert werden.')
  }

  return response.json()
}

export async function deleteUserProfile(userId: number): Promise<void> {
  const response = await apiFetch(`${API_BASE_URL}/api/v1/users/${userId}`, {
    method: 'DELETE',
    headers: {
      'Content-Type': 'application/json',
    },
  })

  if (!response.ok) {
    if (response.status === 403) {
      throw new Error('Keine Berechtigung.')
    }
    throw new Error(await readErrorMessage(response, 'Profil konnte nicht gelöscht werden.'))
  }
}

export async function changePassword(request: ChangePasswordRequest): Promise<ChangePasswordResponse> {
  const response = await apiFetch(`${API_BASE_URL}/api/v1/auth/change-password`, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
    },
    body: JSON.stringify(request),
  })

  if (!response.ok) {
    if (response.status === 403) {
      throw new Error('Keine Berechtigung.')
    }

    throw new Error(await readErrorMessage(response, 'Passwort konnte nicht geändert werden.'))
  }

  return response.json()
}
