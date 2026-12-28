import { API_BASE_URL } from '../config/apiConfig'
import type { Absence, AbsenceInput } from '../types/Absence'
import { readError, sendJson } from './fahrtApi'
import { apiFetch } from './httpClient'

const url = `${API_BASE_URL}/api/v1/absences`

/** The current and the coming ones, in order. A driver gets only the own ones. */
export async function getAbsences(filter: { driverId?: number; initiativeId?: number | null }): Promise<Absence[]> {
  const params = new URLSearchParams()
  if (filter.driverId) params.set('driverId', String(filter.driverId))
  if (filter.initiativeId) params.set('initiativeId', String(filter.initiativeId))
  const res = await apiFetch(`${url}?${params}`)
  if (!res.ok) throw await readError(res, 'Die Abwesenheiten konnten nicht geladen werden.')
  return await res.json()
}

export function createAbsence(driverId: number, absence: AbsenceInput): Promise<Absence> {
  return sendJson(`${API_BASE_URL}/api/v1/drivers/${driverId}/absences`, 'POST', absence, 'Die Abwesenheit konnte nicht gespeichert werden.')
}

export function updateAbsence(id: number, absence: AbsenceInput & { version?: string }): Promise<Absence> {
  return sendJson(`${url}/${id}`, 'PUT', absence, 'Die Abwesenheit konnte nicht gespeichert werden.')
}

export async function deleteAbsence(id: number): Promise<void> {
  const res = await apiFetch(`${url}/${id}`, { method: 'DELETE' })
  if (!res.ok) throw await readError(res, 'Die Abwesenheit konnte nicht gelöscht werden.')
}
