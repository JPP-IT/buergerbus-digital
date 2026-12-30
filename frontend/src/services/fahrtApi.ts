import { API_BASE_URL } from '../config/apiConfig'
import { SERVER_ERROR_HINT } from './errorMessage'
import { apiFetch } from './httpClient'
import type { BackendFahrtDto, BackendFahrtWriteDto } from './dashboardState'
import type { SeriesRuleDto } from '../features/dashboard/utils/rideSeries'
import type { RideHistoryEntry } from '../types/DashboardRide'

// Another ride that needs the same vehicle or driver at the same time, a time in which the vehicle is blocked (F19) or
// an absence of the driver (F04). Termin is the date of a series it concerns.
export type RideOverlap = {
  // Plätze: the rides of one tour take more seats together than the vehicle has.
  art: 'Fahrzeug' | 'Fahrer' | 'Plätze' | 'Sperrzeit' | 'Abwesenheit'
  hinweis: string
  // Null for a blocked period and an absence.
  fahrtId: number | null
  startzeit: string
  ende: string
  termin?: string | null
}

// The server saves an overlap only once the planner, or the driver who takes a ride (F18), has seen it and confirms it.
export class RideOverlapError extends Error {
  overlaps: RideOverlap[]

  constructor(message: string, overlaps: RideOverlap[]) {
    super(message)
    this.name = 'RideOverlapError'
    this.overlaps = overlaps
  }
}

// The ride, or another entry that is edited in a form, has been changed since it was loaded (F13), so nothing was saved.
export class RideChangedError extends Error {
  // The last change came from the own account, for example because its answer got lost on the way.
  byYourself: boolean

  constructor(message: string, byYourself: boolean) {
    super(message)
    this.name = 'RideChangedError'
    this.byYourself = byYourself
  }
}

// The ride is gone. When saving, it can also be the vehicle or a passenger.
export class NotFoundError extends Error {
  constructor(message: string) {
    super(message)
    this.name = 'NotFoundError'
  }
}

// Rides are still planned with the vehicle or the passenger that is to be deleted. The message says how many and what
// becomes of them, and only a confirmed request deletes (F13).
export class PlannedRidesError extends Error {
  constructor(message: string) {
    super(message)
    this.name = 'PlannedRidesError'
  }
}

export type WriteOptions = { confirmOverlaps?: boolean }
export type DeleteOptions = { confirmPlannedRides?: boolean }

export type BackendFahrtSerieDto = {
  id: number
  initiativeId: number
  regel: SeriesRuleDto
  fahrten: BackendFahrtDto[]
  // Dates left as they were: changed on their own, completed or with a passenger checked off.
  unveraendert: number
  // Dates that were changed but kept a driver of their own, for example one who entered themselves.
  fahrerBehalten?: number
}

export type BackendFahrtSerieGeloeschtDto = { geloescht: number; behalten: number }

// The server explains a refusal with a JSON string, or with the details of a problem. Anything else, such as the
// error page of a proxy, is nothing for the user. An error of the server may go away by itself: the message
// then says to try again later (F20).
export async function readError(res: Response, fallback: string): Promise<Error> {
  const body: unknown = await res.json().catch(() => null)
  if (res.status >= 500) {
    const detail = body && typeof body === 'object' && 'detail' in body && typeof body.detail === 'string' ? body.detail : ''
    return new Error(`${detail || fallback} ${SERVER_ERROR_HINT}`)
  }
  if (res.status === 404) return new NotFoundError(typeof body === 'string' && body ? body : fallback)
  if (typeof body === 'string' && body) return new Error(body)

  if (body && typeof body === 'object') {
    const { detail, ueberschneidungen, inzwischenGeaendert, vonDir, geplanteFahrten } = body as Record<string, unknown>
    const message = typeof detail === 'string' && detail ? detail : null
    if (res.status === 409 && inzwischenGeaendert === true) {
      return new RideChangedError(message ?? 'Diese Fahrt wurde inzwischen geändert.', vonDir === true)
    }
    if (res.status === 409 && Array.isArray(ueberschneidungen)) {
      return new RideOverlapError(message ?? 'Mögliche Überschneidung', ueberschneidungen as RideOverlap[])
    }
    if (res.status === 409 && message && typeof geplanteFahrten === 'number') return new PlannedRidesError(message)
    if (message) return new Error(message)
  }

  return new Error(fallback)
}

// What an address needs besides the ride: the version it is based on, and what the user has confirmed or chosen.
// An empty version is sent too, so that the server refuses it.
export function withQuery(url: string, query: { version?: string; since?: string; all?: boolean; userId?: number } & WriteOptions & DeleteOptions) {
  const params = new URLSearchParams()
  for (const [name, value] of Object.entries(query)) {
    if (value !== undefined && value !== false) params.set(name, String(value))
  }
  // Not params.size, which Safari before 17 does not know.
  const text = params.toString()
  return text ? `${url}?${text}` : url
}

export async function sendJson<T>(url: string, method: string, data: unknown, fallback: string): Promise<T> {
  const res = await apiFetch(url, {
    method,
    headers: {
      'Content-Type': 'application/json',
    },
    body: JSON.stringify(data),
  })

  if (!res.ok) {
    throw await readError(res, fallback)
  }

  return await res.json()
}

/* =========================
   CREATE
========================= */

export function createFahrt(data: BackendFahrtWriteDto, options?: WriteOptions): Promise<BackendFahrtDto> {
  return sendJson(withQuery(`${API_BASE_URL}/api/v1/rides`, { ...options }), 'POST', data, 'Die Fahrt konnte nicht gespeichert werden.')
}

// A ride and the further dates of its series, each a ride of its own.
export function createFahrtSerie(
  data: BackendFahrtWriteDto & { regel: SeriesRuleDto },
  options?: WriteOptions,
): Promise<BackendFahrtSerieDto> {
  return sendJson(withQuery(`${API_BASE_URL}/api/v1/ride-series`, { ...options }), 'POST', data, 'Die Serie konnte nicht gespeichert werden.')
}

/* =========================
   GET ALL
========================= */

/** The rides of the days a calendar shows, as "YYYY-MM-DD" and both included. */
export async function getFahrten({ from, to }: { from: string; to: string }, initiativeId?: number | null): Promise<BackendFahrtDto[]> {
  const query = new URLSearchParams({ from, to, ...(initiativeId ? { initiativeId: String(initiativeId) } : {}) })
  const res = await apiFetch(`${API_BASE_URL}/api/v1/rides?${query}`)

  if (!res.ok) {
    throw await readError(res, 'Die Fahrten konnten nicht geladen werden.')
  }

  return await res.json()
}

/* =========================
   GET BY IDs
========================= */

export async function getFahrt(id: number): Promise<BackendFahrtDto> {
  const res = await apiFetch(`${API_BASE_URL}/api/v1/rides/${id}`)

  if (!res.ok) {
    throw await readError(res, 'Die Fahrt konnte nicht geladen werden.')
  }

  return await res.json()
}

// Who changed what and when, newest first. With a version only what came after it.
export async function getFahrtVerlauf(id: number, since?: string): Promise<RideHistoryEntry[]> {
  const res = await apiFetch(withQuery(`${API_BASE_URL}/api/v1/rides/${id}/history`, { since }))

  if (!res.ok) {
    throw await readError(res, 'Der Verlauf konnte nicht geladen werden.')
  }

  return await res.json()
}

/* =========================
   UPDATE

   Every change of a ride names the version it is based on (F13), as the ride brought it along.
========================= */

export function updateFahrt(id: number, version: string, data: BackendFahrtWriteDto, options?: WriteOptions): Promise<BackendFahrtDto> {
  return sendJson(withQuery(`${API_BASE_URL}/api/v1/rides/${id}`, { version, ...options }), 'PUT', data, 'Die Fahrt konnte nicht gespeichert werden.')
}

// This date of a series and the following ones, as far as the form changes them.
export function updateFahrtSerie(
  id: number,
  version: string,
  data: BackendFahrtWriteDto & { einzelnGeaenderteEinbeziehen: boolean },
  options?: WriteOptions,
): Promise<BackendFahrtSerieDto> {
  return sendJson(withQuery(`${API_BASE_URL}/api/v1/rides/${id}/series`, { version, ...options }), 'PUT', data, 'Die Serie konnte nicht gespeichert werden.')
}

/* =========================
   DELETE
========================= */

export async function deleteFahrt(id: number, version: string) {
  const res = await apiFetch(withQuery(`${API_BASE_URL}/api/v1/rides/${id}`, { version }), {
    method: 'DELETE',
  })

  if (!res.ok) {
    throw await readError(res, 'Die Fahrt konnte nicht gelöscht werden.')
  }

  return true
}

// This date and the following ones, or the whole series. Completed and checked off dates stay.
export async function deleteFahrtSerie(id: number, version: string, all: boolean): Promise<BackendFahrtSerieGeloeschtDto> {
  const res = await apiFetch(withQuery(`${API_BASE_URL}/api/v1/rides/${id}/series`, { version, all }), {
    method: 'DELETE',
  })

  if (!res.ok) {
    throw await readError(res, 'Die Serie konnte nicht gelöscht werden.')
  }

  return await res.json()
}

// The version is the one of the ride.
export async function updateFahrtteilnehmerAbgehakt(id: number, version: string, istAbgehakt: boolean) {
  const res = await apiFetch(withQuery(`${API_BASE_URL}/api/v1/participants/${id}/completion`, { version }), {
    method: 'PATCH',
    headers: {
      'Content-Type': 'application/json',
    },
    body: JSON.stringify({ istAbgehakt }),
  })

  if (!res.ok) {
    throw await readError(res, 'Der Haken konnte nicht gespeichert werden.')
  }

  return await res.json()
}

// Like saving a ride, it asks first when the driver is planned elsewhere or absent at that time (RideOverlapError).
export async function meldeFahrerAn(fahrtId: number, version: string, options?: WriteOptions) {
  const res = await apiFetch(withQuery(`${API_BASE_URL}/api/v1/rides/${fahrtId}/self-registration`, { version, ...options }), {
    method: 'POST',
  })

  if (!res.ok) {
    throw await readError(res, res.status >= 500
      ? 'Die Anmeldung zu dieser Fahrt hat nicht geklappt.'
      : 'Die Anmeldung zu dieser Fahrt ist nicht mehr möglich.')
  }

  return await res.json()
}

export async function meldeFahrerAb(fahrtId: number, version: string) {
  const res = await apiFetch(withQuery(`${API_BASE_URL}/api/v1/rides/${fahrtId}/self-registration`, { version }), {
    method: 'DELETE',
  })

  if (!res.ok) {
    throw await readError(res, res.status >= 500
      ? 'Die Abmeldung von dieser Fahrt hat nicht geklappt.'
      : 'Die Abmeldung von dieser Fahrt ist nicht mehr möglich.')
  }

  return await res.json()
}
