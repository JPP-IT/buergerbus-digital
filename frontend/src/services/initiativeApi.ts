import { API_BASE_URL } from '../config/apiConfig'
import { apiFetch } from './httpClient'
import { readErrorMessage } from './errorMessage'
import type {
  CreateInitiativeRequest,
  Initiative,
  InitiativeDeletePreview,
  InitiativeSettings,
  UpdateInitiativeRequest,
} from '../types/Initiative'

export async function getInitiativen(): Promise<Initiative[]> {
  const response = await apiFetch(`${API_BASE_URL}/api/v1/admin/initiatives`)

  if (!response.ok) {
    if (response.status === 403) {
      throw new Error('Keine Berechtigung.')
    }
    throw new Error(await readErrorMessage(response, 'Initiativen konnten nicht geladen werden.'))
  }

  return response.json()
}

export async function createInitiative(request: CreateInitiativeRequest): Promise<Initiative> {
  const response = await apiFetch(`${API_BASE_URL}/api/v1/admin/initiatives`, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
    },
    body: JSON.stringify({
      name: request.name,
      beschreibung: request.beschreibung,
    }),
  })

  if (!response.ok) {
    if (response.status === 403) {
      throw new Error('Keine Berechtigung.')
    }
    throw new Error(await readErrorMessage(response, 'Initiative konnte nicht erstellt werden.'))
  }

  return response.json()
}

export async function updateInitiative(
  id: number,
  request: UpdateInitiativeRequest,
): Promise<Initiative> {
  const response = await apiFetch(`${API_BASE_URL}/api/v1/admin/initiatives/${id}`, {
    method: 'PUT',
    headers: {
      'Content-Type': 'application/json',
    },
    body: JSON.stringify({
      name: request.name,
      beschreibung: request.beschreibung,
    }),
  })

  if (!response.ok) {
    if (response.status === 403) {
      throw new Error('Keine Berechtigung.')
    }
    throw new Error(await readErrorMessage(response, 'Initiative konnte nicht aktualisiert werden.'))
  }

  return response.json()
}

export async function deleteInitiative(id: number): Promise<void> {
  const response = await apiFetch(`${API_BASE_URL}/api/v1/admin/initiatives/${id}`, {
    method: 'DELETE',
  })

  if (!response.ok) {
    if (response.status === 403) {
      throw new Error('Keine Berechtigung.')
    }
    throw new Error(await readErrorMessage(response, 'Initiative konnte nicht gelöscht werden.'))
  }
}

export async function getInitiativeDeletePreview(id: number): Promise<InitiativeDeletePreview> {
  const response = await apiFetch(`${API_BASE_URL}/api/v1/admin/initiatives/${id}/delete-preview`)

  if (!response.ok) {
    if (response.status === 403) {
      throw new Error('Keine Berechtigung.')
    }
    throw new Error(await readErrorMessage(response, 'Vorschau zum Löschen konnte nicht geladen werden.'))
  }

  return response.json()
}

export async function getInitiativeSettings(id: number): Promise<InitiativeSettings> {
  const response = await apiFetch(`${API_BASE_URL}/api/v1/initiatives/${id}/settings`)
  if (!response.ok) {
    throw new Error(await readErrorMessage(response, 'Die Einstellung konnte nicht geladen werden.'))
  }

  return response.json()
}

export async function saveInitiativeSettings(id: number, settings: InitiativeSettings): Promise<InitiativeSettings> {
  const response = await apiFetch(`${API_BASE_URL}/api/v1/initiatives/${id}/settings`, {
    method: 'PUT',
    headers: {
      'Content-Type': 'application/json',
    },
    body: JSON.stringify(settings),
  })
  if (!response.ok) {
    throw new Error(await readErrorMessage(response, 'Die Einstellung konnte nicht gespeichert werden.'))
  }

  return response.json()
}
