import { API_BASE_URL } from '../config/apiConfig'
import type { RentalRequest, RentalRequestInput } from '../types/RentalRequest'
import { readError, sendJson, type WriteOptions } from './fahrtApi'
import { apiFetch } from './httpClient'

const url = `${API_BASE_URL}/api/v1/rental-requests`

async function load(address: string): Promise<RentalRequest[]> {
  const res = await apiFetch(address)
  if (!res.ok) throw await readError(res, 'Die Mietanfragen konnten nicht geladen werden.')
  return await res.json()
}

export const getRentalRequests = () => load(url)

export const getMyRentalRequests = () => load(`${url}/mine`)

export function sendRentalRequest(request: RentalRequestInput): Promise<RentalRequest> {
  return sendJson(url, 'POST', request, 'Die Mietanfrage konnte nicht gesendet werden.')
}

// Creates the rental in the calendar, with the vehicle and the period of the decision. Like a ride, it asks first when it overlaps (RideOverlapError).
export function acceptRentalRequest(
  id: number,
  decision: { fahrzeugId: number; von: string; bis: string; antwort: string },
  { confirmOverlaps = false }: WriteOptions = {},
): Promise<RentalRequest> {
  return sendJson(`${url}/${id}/accept${confirmOverlaps ? '?confirmOverlaps=true' : ''}`, 'POST', decision, 'Die Mietanfrage konnte nicht angenommen werden.')
}

export function rejectRentalRequest(id: number, decision: { antwort: string }): Promise<RentalRequest> {
  return sendJson(`${url}/${id}/reject`, 'POST', decision, 'Die Mietanfrage konnte nicht abgelehnt werden.')
}
