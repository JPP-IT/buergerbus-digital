import type { Initiative } from '../../types/Initiative'
import type { InitiativeFormState } from './types'
import { formatMoment } from '../../utils/berlinTime'

export function formatDateDisplay(value: string | null | undefined) {
  if (!value) {
    return '—'
  }

  const parsed = new Date(value)
  if (Number.isNaN(parsed.getTime())) {
    return value
  }

  return formatMoment(value, { dateStyle: 'medium', timeStyle: 'short' })
}

export function createEmptyForm(): InitiativeFormState {
  return {
    name: '',
    beschreibung: '',
  }
}

export function isDefaultInitiative(initiative: Initiative | null | undefined) {
  return (initiative?.name ?? '').trim().toLowerCase() === 'default'
}
