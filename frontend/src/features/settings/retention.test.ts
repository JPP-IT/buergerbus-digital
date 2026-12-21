import { describeShorterPeriods } from './retention.ts'
import type { Settings } from '../../services/settingsApi.ts'

function assertEqual(actual: unknown, expected: unknown) {
  if (JSON.stringify(actual) !== JSON.stringify(expected)) {
    throw new Error(`Erwartet: ${JSON.stringify(expected)}, erhalten: ${JSON.stringify(actual)}`)
  }
}

const current: Settings = {
  temporaryParticipantRetentionDays: 7,
  inactivePassengerRetentionDays: 60,
  enableDriverAssignmentEmails: true,
  enableSelfRegistrationEmails: true,
  defaultRideDurationMinutes: 60,
  showDashboardNotifications: true,
  maxEmailAttempts: 5,
  emailHistoryRetentionDays: 180,
  maxEmailsPerMinute: 100,
  enableEmailHistoryCleanup: true,
  auditLogRetentionDays: 365,
  notificationRetentionDays: 180,
  updatedAtUtc: '2027-01-15T08:00:00Z',
}

// Longer, equal and other settings delete nothing more.
assertEqual(describeShorterPeriods(current, current), [])
assertEqual(describeShorterPeriods(current, { ...current, auditLogRetentionDays: 400, defaultRideDurationMinutes: 45 }), [])

assertEqual(describeShorterPeriods(current, { ...current, auditLogRetentionDays: 200 }), ['Änderungsprotokoll: 365 → 200 Tage'])
assertEqual(
  describeShorterPeriods(current, { ...current, temporaryParticipantRetentionDays: 3, notificationRetentionDays: 90 }),
  ['Einmalige Fahrgäste: 7 → 3 Tage', 'Benachrichtigungen und Hinweise: 180 → 90 Tage'],
)

// The mail history is only deleted while its cleanup is switched on.
assertEqual(describeShorterPeriods(current, { ...current, emailHistoryRetentionDays: 90 }), ['Mailverlauf: 180 → 90 Tage'])
const switchedOff = { ...current, enableEmailHistoryCleanup: false }
assertEqual(describeShorterPeriods(switchedOff, { ...switchedOff, emailHistoryRetentionDays: 90 }), [])

// Regular passengers are only set to inactive, nothing is deleted: a shorter period needs no question.
assertEqual(describeShorterPeriods(current, { ...current, inactivePassengerRetentionDays: 30 }), [])
