import { API_BASE_URL } from '../config/apiConfig'
import { readError } from './fahrtApi'
import { apiFetch } from './httpClient'

// Rides as a file for the own calendar (F11). A plain link could not send the login along, so the file is loaded
// like all other data and then handed to the browser as a download. Returns whether there was anything to save.
async function downloadCalendarFile(path: string, fileName: string): Promise<boolean> {
  const res = await apiFetch(`${API_BASE_URL}${path}`)

  if (!res.ok) {
    throw await readError(res, 'Die Kalenderdatei konnte nicht erstellt werden.')
  }
  if (res.status === 204) return false

  const url = URL.createObjectURL(await res.blob())
  const link = document.createElement('a')
  link.href = url
  link.download = fileName
  link.click()
  // An iPhone asks first and only reads the file after the answer.
  setTimeout(() => URL.revokeObjectURL(url), 5 * 60_000)
  return true
}

/** One ride. Its id tells the files of several rides apart. */
export function downloadRideCalendar(id: number) {
  return downloadCalendarFile(`/api/v1/rides/${id}/calendar`, `buergerbus-fahrt-${id}.ics`)
}

/** All rides the account is the driver of, from today on. False if there are none. */
export function downloadOwnRidesCalendar() {
  return downloadCalendarFile('/api/v1/rides/mine/calendar', 'buergerbus-meine-fahrten.ics')
}
