import { API_BASE_URL } from '../config/apiConfig'
import { apiFetch } from './httpClient'
import { isNetworkError, NETWORK_ERROR_MESSAGE, readErrorMessage } from './errorMessage'
import type {
  BroadcastRecipient,
  NotificationDetails,
  NotificationSendResult,
  PagedNotifications,
  SendNotificationRequest,
} from '../types/Notifications'

// The server goes on even if nobody waits for its answer any more. Whoever reads "not sent" would write the mail again.
const UNCLEAR = 'Es ist unklar, ob die Rundmail eingereiht wurde. Bitte sieh unter „Gesendete Rundmails“ nach. Ein neuer Versuch ohne Änderung schickt sie nicht doppelt.'

export async function sendNotification(
  payload: SendNotificationRequest & { id: string },
): Promise<NotificationSendResult> {
  let response: Response
  try {
    response = await apiFetch(`${API_BASE_URL}/api/v1/admin/broadcast-emails`, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
      },
      body: JSON.stringify(payload),
    })
  } catch (failure) {
    throw failure instanceof Error && isNetworkError(failure.cause) ? new Error(`${NETWORK_ERROR_MESSAGE} ${UNCLEAR}`, { cause: failure }) : failure
  }

  // From 500 on it is only certain if the server says so itself. Otherwise the answer comes from a proxy that did not wait.
  if (!response.ok) {
    throw new Error(await readErrorMessage(response, response.status >= 500 ? UNCLEAR : 'Die Rundmail konnte nicht eingereiht werden.'))
  }

  try {
    return await response.json()
  } catch (failure) {
    throw new Error(UNCLEAR, { cause: failure })
  }
}

/** Whoever a broadcast can be sent to: for the disposition only its own initiative. */
export async function getBroadcastRecipients(): Promise<BroadcastRecipient[]> {
  const response = await apiFetch(`${API_BASE_URL}/api/v1/admin/broadcast-emails/recipients`)

  if (!response.ok) {
    throw new Error(await readErrorMessage(response, 'Die Empfänger konnten nicht geladen werden.'))
  }

  return response.json()
}

export async function getNotifications(page = 1, pageSize = 25, status = '', type = '', fromUtc = ''): Promise<PagedNotifications> {
  const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize) })
  if (status) params.set('status', status); if (type) params.set('type', type); if (fromUtc) params.set('fromUtc', fromUtc)
  const response = await apiFetch(`${API_BASE_URL}/api/v1/admin/broadcast-emails?${params}`, {
    method: 'GET',
    headers: {
      'Content-Type': 'application/json',
    },
  })

  if (!response.ok) {
    if (response.status === 403) {
      throw new Error('Keine Berechtigung.')
    }

    throw new Error(await readErrorMessage(response, 'Benachrichtigungen konnten nicht geladen werden.'))
  }

  return response.json()
}

export async function getNotificationDetails(id: string): Promise<NotificationDetails> {
  const response = await apiFetch(`${API_BASE_URL}/api/v1/admin/broadcast-emails/${id}`, {
    method: 'GET',
    headers: {
      'Content-Type': 'application/json',
    },
  })

  if (!response.ok) {
    if (response.status === 403) {
      throw new Error('Keine Berechtigung.')
    }
    if (response.status === 404) {
      throw new Error('Benachrichtigung wurde nicht gefunden.')
    }

    throw new Error(await readErrorMessage(response, 'Benachrichtigungsdetails konnten nicht geladen werden.'))
  }

  return response.json()
}
