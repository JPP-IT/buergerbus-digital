// The names the server uses.
export type FooterLinkType = 'InternalPage' | 'ExternalUrl'

export interface PublicFooterLink {
  label: string
  url: string
  isExternal: boolean
  openInNewTab: boolean
  sortOrder: number
}

export interface PublicFooterResponse {
  links: PublicFooterLink[]
}

export interface AdminFooterLink {
  id: string
  label: string
  linkType: FooterLinkType
  sitePageId: string | null
  sitePageSlug: string | null
  externalUrl: string | null
  sortOrder: number
  isActive: boolean
  openInNewTab: boolean
  createdAt: string
  updatedAt: string
  updatedByUserId: string | null
}

export interface CreateFooterLinkRequest {
  label: string
  linkType: FooterLinkType
  sitePageId: string | null
  externalUrl: string | null
  sortOrder: number
  isActive: boolean
  openInNewTab: boolean
}

export type UpdateFooterLinkRequest = CreateFooterLinkRequest
