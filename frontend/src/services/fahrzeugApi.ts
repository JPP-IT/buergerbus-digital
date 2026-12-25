import { API_BASE_URL } from '../config/apiConfig'
import { apiFetch } from './httpClient'
import type { Fahrzeug } from '../types/Fahrzeug'
import type { FahrzeugBelegung } from '../types/FahrzeugBelegung'
import { readErrorMessage } from './errorMessage'
import { NotFoundError, readError } from './fahrtApi'

export type CreateFahrzeugRequest = {
  kennzeichen: string
  bezeichnung: string
  kapazitaet: number
  kilometerstand: number
  betriebsaufnahme: string
  initiativeId: number
  bemerkung?: string | null
  status?: string | null
}

export type UpdateFahrzeugRequest = CreateFahrzeugRequest & { version?: string }

async function parseResponse<T>(response: Response, fallbackMessage: string): Promise<T> {
  if (!response.ok) {
    if (response.status === 403) {
      throw new Error('Keine Berechtigung.')
    }
    throw await readError(response, fallbackMessage)
  }

  return response.json()
}

function buildUserQuery(userId?: number) {
  return userId ? `?userId=${userId}` : ''
}

export async function getFahrzeuge(userId?: number): Promise<Fahrzeug[]> {
  const response = await apiFetch(`${API_BASE_URL}/api/v1/vehicles${buildUserQuery(userId)}`, {
    method: 'GET',
    headers: {
      'Content-Type': 'application/json',
    },
  })

  return parseResponse<Fahrzeug[]>(response, 'Fahrzeugdaten konnten nicht geladen werden.')
}

/** The days as "YYYY-MM-DD", both included. Without the last one, everything from the first day on. */
export async function getFahrzeugBelegung({ from, to }: { from: string; to?: string }): Promise<FahrzeugBelegung[]> {
  const query = new URLSearchParams(to ? { from, to } : { from })
  const response = await apiFetch(`${API_BASE_URL}/api/v1/vehicles/occupancy?${query}`)

  return parseResponse<FahrzeugBelegung[]>(response, 'Die Belegung konnte nicht geladen werden.')
}

export async function createFahrzeug(
  userId: number | undefined,
  request: CreateFahrzeugRequest,
): Promise<Fahrzeug> {
  const response = await apiFetch(`${API_BASE_URL}/api/v1/vehicles${buildUserQuery(userId)}`, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
    },
    body: JSON.stringify(request),
  })

  return parseResponse<Fahrzeug>(response, 'Das Fahrzeug konnte nicht gespeichert werden.')
}

export async function updateFahrzeug(
  vehicleId: number,
  userId: number | undefined,
  request: UpdateFahrzeugRequest,
): Promise<Fahrzeug> {
  const response = await apiFetch(
    `${API_BASE_URL}/api/v1/vehicles/${vehicleId}${buildUserQuery(userId)}`,
    {
      method: 'PUT',
      headers: {
        'Content-Type': 'application/json',
      },
      body: JSON.stringify(request),
    },
  )

  return parseResponse<Fahrzeug>(response, 'Das Fahrzeug konnte nicht gespeichert werden.')
}

export async function deleteFahrzeug(vehicleId: number, userId?: number): Promise<void> {
  const response = await apiFetch(
    `${API_BASE_URL}/api/v1/vehicles/${vehicleId}${buildUserQuery(userId)}`,
    {
      method: 'DELETE',
    },
  )

  if (!response.ok) {
    if (response.status === 403) {
      throw new Error('Keine Berechtigung.')
    }
    const message = await readErrorMessage(response, 'Das Fahrzeug konnte nicht gelöscht werden.')
    throw response.status === 404 ? new NotFoundError(message) : new Error(message)
  }
}
