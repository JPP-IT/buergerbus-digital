import type { Audience, Priority } from '../../services/adminNotificationApi'

export const audiences: Record<Audience, string> = { All: 'Alle', Admin: 'Administratoren', Dispatcher: 'Disponenten', Driver: 'Fahrer', Guest: 'Gäste' }
export const priorities: Record<Priority, string> = { Info: 'Information', Warning: 'Warnung', Critical: 'Kritisch' }
