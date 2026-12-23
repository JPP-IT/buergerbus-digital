import { API_BASE_URL } from '../config/apiConfig'
import type { BlockedPeriod, BlockedPeriodInput } from '../types/BlockedPeriod'
import { readError, sendJson, type WriteOptions } from './fahrtApi'
import { apiFetch } from './httpClient'

const url = `${API_BASE_URL}/api/v1/blocked-periods`
const saveFailed = 'Die Sperrzeit konnte nicht gespeichert werden.'

// Rides planned with the vehicle in this time are named first (RideOverlapError), and saved over once confirmed.
const withOptions = (address: string, { confirmOverlaps = false }: WriteOptions) => `${address}${confirmOverlaps ? '?confirmOverlaps=true' : ''}`

/** Of all vehicles of the own initiative, for the administration of all initiatives. */
export async function getBlockedPeriods(): Promise<BlockedPeriod[]> {
  const res = await apiFetch(url)
  if (!res.ok) throw await readError(res, 'Die Sperrzeiten konnten nicht geladen werden.')
  return await res.json()
}

export function createBlockedPeriod(vehicleId: number, input: BlockedPeriodInput, options: WriteOptions = {}): Promise<BlockedPeriod> {
  return sendJson(withOptions(`${API_BASE_URL}/api/v1/vehicles/${vehicleId}/blocked-periods`, options), 'POST', input, saveFailed)
}

export function updateBlockedPeriod(id: number, input: BlockedPeriodInput, options: WriteOptions = {}): Promise<BlockedPeriod> {
  return sendJson(withOptions(`${url}/${id}`, options), 'PUT', input, saveFailed)
}

export async function deleteBlockedPeriod(id: number): Promise<void> {
  const res = await apiFetch(`${url}/${id}`, { method: 'DELETE' })
  if (!res.ok) throw await readError(res, 'Die Sperrzeit konnte nicht gelöscht werden.')
}
