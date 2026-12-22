import { API_BASE_URL } from '../config/apiConfig'
import type { Zieladresse, ZieladresseInput } from '../types/Zieladresse'
import { readError, sendJson } from './fahrtApi'
import { apiFetch } from './httpClient'

const url = `${API_BASE_URL}/api/v1/target-addresses`

export async function getZieladressen(): Promise<Zieladresse[]> {
  const res = await apiFetch(url)
  if (!res.ok) throw await readError(res, 'Die Zieladressen konnten nicht geladen werden.')
  return await res.json()
}

export function createZieladresse(input: ZieladresseInput): Promise<Zieladresse> {
  return sendJson(url, 'POST', input, 'Die Zieladresse konnte nicht angelegt werden.')
}

export function updateZieladresse(id: number, input: ZieladresseInput): Promise<Zieladresse> {
  return sendJson(`${url}/${id}`, 'PUT', input, 'Die Zieladresse konnte nicht gespeichert werden.')
}

export async function deleteZieladresse(id: number): Promise<void> {
  const res = await apiFetch(`${url}/${id}`, { method: 'DELETE' })
  if (!res.ok) throw await readError(res, 'Die Zieladresse konnte nicht gelöscht werden.')
}
