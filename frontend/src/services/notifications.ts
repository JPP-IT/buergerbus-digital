import { API_BASE_URL } from '../config/apiConfig'
import { apiFetch } from './httpClient'
import { readErrorMessage } from './errorMessage'
import type {
  NotificationDetails,
  NotificationSendResult,
  PagedNotifications,
  SendNotificationRequest,
} from '../types/Notifications'

export async function sendNotification(
  payload: SendNotificationRequest,
): Promise<NotificationSendResult> {
  const response = await apiFetch(`${API_BASE_URL}/api/v1/admin/broadcast-emails`, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
    },
    body: JSON.stringify(payload),
  })

  if (!response.ok) {
    throw new Error(await readErrorMessage(response, 'Benachrichtigung konnte nicht versendet werden.'))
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
