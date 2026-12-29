import { API_BASE_URL } from '../config/apiConfig'
import { apiFetch } from './httpClient'
import { mapDtoToFahrgast, type Fahrgast, type FahrgastBackendDto } from '../types/Fahrgast'
import { readErrorMessage } from './errorMessage'
import { readError, withQuery, type DeleteOptions } from './fahrtApi'

export type FahrgastUpsertRequest = {
  vorname: string
  nachname: string
  adresse: string
  email?: string | null
  telefonnummer?: string | null
  bemerkung?: string | null
  festnetznummer?: string | null
  handynummer?: string | null
  hinweise?: string | null
  letzteNutzung?: string | null
  aktiv: boolean
  initiativeId?: number
  version?: string
}


function buildInitiativeQuery(initiativeId?: number | null) {
  return initiativeId ? `?initiativeId=${initiativeId}` : ''
}

export async function getFahrgaeste(initiativeId?: number | null): Promise<Fahrgast[]> {
  const response = await apiFetch(`${API_BASE_URL}/api/v1/passengers${buildInitiativeQuery(initiativeId)}`)

  if (!response.ok) {
    if (response.status === 403) {
      throw new Error('Keine Berechtigung.')
    }
    throw new Error('Die Fahrgäste konnten nicht geladen werden.')
  }

  const data = (await response.json()) as FahrgastBackendDto[]
  return data.map(mapDtoToFahrgast)
}

export async function getFahrgast(fahrgastId: number): Promise<Fahrgast> {
  const response = await apiFetch(`${API_BASE_URL}/api/v1/passengers/${fahrgastId}`)
  if (!response.ok) throw await readError(response, 'Der Fahrgast konnte nicht geladen werden.')

  return mapDtoToFahrgast((await response.json()) as FahrgastBackendDto)
}

export async function createFahrgast(payload: FahrgastUpsertRequest): Promise<Fahrgast> {

  const response = await apiFetch(`${API_BASE_URL}/api/v1/passengers`, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
    },
    body: JSON.stringify(payload),
  })

  if (!response.ok) {
    if (response.status === 403) {
      throw new Error('Keine Berechtigung.')
    }
    throw new Error(await readErrorMessage(response, 'Der Fahrgast konnte nicht angelegt werden.'))
  }

  const data = (await response.json()) as FahrgastBackendDto
  return mapDtoToFahrgast(data)
}

export async function updateFahrgast(fahrgastId: number, payload: FahrgastUpsertRequest): Promise<Fahrgast> {

  const response = await apiFetch(`${API_BASE_URL}/api/v1/passengers/${fahrgastId}`, {
    method: 'PUT',
    headers: {
      'Content-Type': 'application/json',
    },
    body: JSON.stringify(payload),
  })

  if (!response.ok) {
    if (response.status === 403) {
      throw new Error('Keine Berechtigung.')
    }
    throw await readError(response, 'Der Fahrgast konnte nicht gespeichert werden.')
  }

  const data = (await response.json()) as FahrgastBackendDto
  return mapDtoToFahrgast(data)
}

/** Asks first when rides are planned with the passenger (PlannedRidesError). */
export async function deletePassenger(fahrgastId: number, options?: DeleteOptions): Promise<void> {
  const response = await apiFetch(withQuery(`${API_BASE_URL}/api/v1/passengers/${fahrgastId}`, { ...options }), {
    method: 'DELETE',
  })

  if (!response.ok) {
    if (response.status === 403) {
      throw new Error('Keine Berechtigung.')
    }
    throw await readError(response, 'Der Fahrgast konnte nicht gelöscht werden.')
  }
}

export const deleteFahrgast = deletePassenger
