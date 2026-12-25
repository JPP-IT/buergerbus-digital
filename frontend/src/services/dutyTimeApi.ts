import { API_BASE_URL } from '../config/apiConfig'
import type { DutyTime, DutyTimeInput } from '../types/DutyTime'
import { readError, sendJson } from './fahrtApi'
import { apiFetch } from './httpClient'

const urlOf = (driverId: number) => `${API_BASE_URL}/api/v1/drivers/${driverId}/duty-times`

/** In the order of the week. A driver gets only the own ones. */
export async function getDutyTimes(driverId: number): Promise<DutyTime[]> {
  const res = await apiFetch(urlOf(driverId))
  if (!res.ok) throw await readError(res, 'Die Dienstzeiten konnten nicht geladen werden.')
  return await res.json()
}

/** Answers with all duty times of the driver. */
export function createDutyTimes(driverId: number, input: DutyTimeInput): Promise<DutyTime[]> {
  return sendJson(urlOf(driverId), 'POST', input, 'Die Dienstzeit konnte nicht gespeichert werden.')
}

export async function deleteDutyTime(id: number): Promise<void> {
  const res = await apiFetch(`${API_BASE_URL}/api/v1/duty-times/${id}`, { method: 'DELETE' })
  if (!res.ok) throw await readError(res, 'Die Dienstzeit konnte nicht gelöscht werden.')
}
