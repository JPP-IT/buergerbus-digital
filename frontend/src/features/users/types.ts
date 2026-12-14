export type CreateUserForm = {
  roleId: string
  initiativeId: string
  name: string
  email: string
}

export type CreateUserPayload = {
  name: string
  email: string
  roleId: number
  initiativeId: number
}

// A sent invitation keeps its button locked, so nobody sends it twice by accident.
export type InvitationProgress = 'sending' | 'sent'

export type PendingAdminConfirmation =
  | {
      kind: 'existing-user'
      userId: number
      userName: string
      nextRoles: string[]
      nextActiveRole: string
      previousRoles: string[]
      previousActiveRole: string | null
    }
  | {
      kind: 'new-user'
      userName: string
      email: string
      roleId: number
      initiativeId: number
    }

export type ReloadUsersOverrides = {
  page?: number
  pageSize?: number
  searchQuery?: string
}
