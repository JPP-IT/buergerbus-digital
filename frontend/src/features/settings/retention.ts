import type { Settings } from '../../services/settingsApi'

// Same limits as the server. The change log keeps at least a month, so failed sign-ins stay traceable.
export const retentionFields = [
  { key: 'temporaryParticipantRetentionDays', label: 'Einmalige Fahrgäste (Tage)', min: 1, max: 365 },
  { key: 'inactivePassengerRetentionDays', label: 'Stammfahrgäste inaktiv setzen (Tage)', min: 1, max: 3650 },
  { key: 'emailHistoryRetentionDays', label: 'Mailverlauf (Tage)', min: 1, max: 3650 },
  { key: 'auditLogRetentionDays', label: 'Änderungsprotokoll (Tage)', min: 30, max: 3650 },
  { key: 'notificationRetentionDays', label: 'Benachrichtigungen und Hinweise (Tage)', min: 1, max: 3650 },
] as const

/** The periods that get shorter, so the next daily run deletes more for good. Empty if nothing more goes. */
export function describeShorterPeriods(current: Settings, next: Settings): string[] {
  return retentionFields
    .filter((field) => next[field.key] < current[field.key])
    // The mail history is only deleted while its cleanup is switched on.
    .filter((field) => field.key !== 'emailHistoryRetentionDays' || next.enableEmailHistoryCleanup)
    .map((field) => `${field.label.replace(' (Tage)', '')}: ${current[field.key]} → ${next[field.key]} Tage`)
}
