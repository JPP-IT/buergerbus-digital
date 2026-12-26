export type NotificationType = 'GeneralInfo' | 'SystemMaintenance' | 'VehicleMaintenance'

export type NotificationRecipientRole = 'Admin' | 'Disponent' | 'Fahrer' | 'Gast'

// Exactly one of everybody, roles and userIds. The server refuses everything else (F17).
export interface SendNotificationRequest {
  subject: string
  message: string
  type: NotificationType
  initiativeIds?: number[]
  everybody?: true
  roles?: NotificationRecipientRole[]
  userIds?: number[]
}

export interface NotificationSendResult {
  notificationId: string
  recipientCount: number
  status: string
}

export interface BroadcastRecipient {
  id: number
  name: string
  initiativeId: number
  initiativeName: string | null
  roles: string[]
}

export interface NotificationSummary {
  id: string
  type: string
  subject: string
  recipientGroup: string
  status: string
  createdAt: string
  sentAt?: string | null
  recipientCount: number
  sentCount: number
  failedCount: number
}

export interface NotificationRecipient {
  id: string
  userId: number
  email: string
  displayName: string
  status: string
  errorMessage?: string | null
  sentAt?: string | null
  createdAt: string
}

export interface NotificationDetails {
  id: string
  type: string
  subject: string
  message: string
  recipientGroup: string
  status: string
  createdByUserId: number
  createdByName?: string | null
  createdAt: string
  sentAt?: string | null
  recipients: NotificationRecipient[]
}

export interface PagedNotifications { items: NotificationSummary[]; page: number; pageSize: number; totalCount: number }
