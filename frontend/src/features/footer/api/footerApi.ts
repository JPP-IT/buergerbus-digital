import { API_BASE_URL } from '../../../config/apiConfig'
import { apiFetch } from '../../../services/httpClient'
import type { AdminFooterLink, CreateFooterLinkRequest, PublicFooterResponse, UpdateFooterLinkRequest } from '../types'
import { readErrorMessage } from '../../../services/errorMessage'

let knownFooter: Promise<PublicFooterResponse> | null = null

async function loadPublicFooter(): Promise<PublicFooterResponse> {
  const response = await apiFetch(`${API_BASE_URL}/api/v1/public/footer`, {
    auth: false,
  })

  if (!response.ok) {
    throw new Error(await readErrorMessage(response, 'Footer konnte nicht geladen werden.'))
  }

  return response.json()
}

export function getPublicFooter(): Promise<PublicFooterResponse> {
  const footer = loadPublicFooter()
  knownFooter = footer
  footer.catch(() => {
    if (knownFooter === footer) knownFooter = null
  })
  return footer
}

// For the menu, which is on every page and opens again and again. The login page asks for the links anew.
export function getKnownPublicFooter(): Promise<PublicFooterResponse> {
  return knownFooter ?? getPublicFooter()
}

export function forgetPublicFooter() {
  knownFooter = null
}

export async function getAdminFooterLinks(): Promise<AdminFooterLink[]> {
  const response = await apiFetch(`${API_BASE_URL}/api/v1/admin/footer-links`)

  if (!response.ok) {
    throw new Error(await readErrorMessage(response, 'Footer-Links konnten nicht geladen werden.'))
  }

  const data = await response.json() as { links: AdminFooterLink[] }
  return data.links ?? []
}

export async function getAdminFooterLink(id: string): Promise<AdminFooterLink> {
  const response = await apiFetch(`${API_BASE_URL}/api/v1/admin/footer-links/${id}`)

  if (!response.ok) {
    throw new Error(await readErrorMessage(response, 'Footer-Link konnte nicht geladen werden.'))
  }

  return response.json()
}

export async function createFooterLink(request: CreateFooterLinkRequest): Promise<AdminFooterLink> {
  const response = await apiFetch(`${API_BASE_URL}/api/v1/admin/footer-links`, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
    },
    body: JSON.stringify(request),
  })

  if (!response.ok) {
    throw new Error(await readErrorMessage(response, 'Footer-Link konnte nicht erstellt werden.'))
  }

  forgetPublicFooter()
  return response.json()
}

export async function updateFooterLink(id: string, request: UpdateFooterLinkRequest): Promise<AdminFooterLink> {
  const response = await apiFetch(`${API_BASE_URL}/api/v1/admin/footer-links/${id}`, {
    method: 'PUT',
    headers: {
      'Content-Type': 'application/json',
    },
    body: JSON.stringify(request),
  })

  if (!response.ok) {
    throw new Error(await readErrorMessage(response, 'Footer-Link konnte nicht aktualisiert werden.'))
  }

  forgetPublicFooter()
  return response.json()
}

export async function deleteFooterLink(id: string): Promise<void> {
  const response = await apiFetch(`${API_BASE_URL}/api/v1/admin/footer-links/${id}`, {
    method: 'DELETE',
  })

  if (!response.ok) {
    throw new Error(await readErrorMessage(response, 'Footer-Link konnte nicht gelöscht werden.'))
  }

  forgetPublicFooter()
}