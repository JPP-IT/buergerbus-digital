import { API_BASE_URL } from '../config/apiConfig'
import { apiFetch } from './httpClient'
import type { FahrerListItem } from '../types/FahrerListItem'
import { readErrorMessage } from './errorMessage'
import { sendJson } from './fahrtApi'

// What the disposition changes about a driver (F04).
export type DriverInput = {
  telefonnummer: string
  strasse: string
  postleitzahl: string
  ort: string
  bemerkung: string
}

export function updateDriver(driverId: number, input: DriverInput): Promise<FahrerListItem> {
  return sendJson(`${API_BASE_URL}/api/v1/drivers/${driverId}`, 'PUT', input, 'Die Angaben konnten nicht gespeichert werden.')
}

export async function getAllFahrer(initiativeId?: number | null): Promise<FahrerListItem[]> {
  const query = initiativeId ? `?initiativeId=${initiativeId}` : ''
  const response = await apiFetch(`${API_BASE_URL}/api/v1/drivers${query}`, {
    method: 'GET',
    headers: {
      'Content-Type': 'application/json',
    },
  })

  if (!response.ok) {
    if (response.status === 403) {
      throw new Error('Keine Berechtigung.')
    }
    throw new Error(await readErrorMessage(response, 'Fahrer konnten nicht geladen werden.'))
  }

  return response.json()
}
