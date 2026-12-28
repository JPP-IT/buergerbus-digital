import type { UserProfile } from '../../types/UserProfile'
import { field, type Field } from '../../utils/mergeFields.ts'
import type { ProfileFormData } from './types'

export function toProfileForm(user: UserProfile): ProfileFormData {
  return {
    username: user.username ?? '',
    email: user.email ?? '',
    firstName: user.vorname ?? '',
    lastName: user.nachname ?? '',
    phone: user.telefonnummer ?? '',
    driverLicense: user.fuehrerscheinklasse ?? '',
    lastG25: formatDateInput(user.letzteG25),
    nextG25: formatDateInput(user.naechsteG25),
    street: user.strasse ?? '',
    postCode: user.postleitzahl ?? '',
    city: user.ort ?? '',
    remarks: user.bemerkung ?? '',
  }
}

const formatDay = (date: string) => date.split('-').reverse().join('.')

// What is compared when somebody else has saved the profile meanwhile.
export const profileFields: Field<ProfileFormData>[] = [
  field('Benutzername', ['username']),
  field('Vorname', ['firstName']),
  field('Nachname', ['lastName']),
  field('Telefonnummer', ['phone']),
  field('Führerscheinklasse', ['driverLicense']),
  field('Letzte G25', ['lastG25'], undefined, ({ lastG25 }) => formatDay(lastG25)),
  field('Nächste G25', ['nextG25'], undefined, ({ nextG25 }) => formatDay(nextG25)),
  field('Straße', ['street']),
  field('Postleitzahl', ['postCode']),
  field('Ort', ['city']),
  field('Bemerkung', ['remarks']),
]

export function formatDateInput(value?: string | null) {
  if (!value) {
    return ''
  }

  // The server sends a date as midnight without a time zone, and as UTC that would be the day before.
  if (/^\d{4}-\d{2}-\d{2}/.test(value)) {
    return value.slice(0, 10)
  }

  const parsed = new Date(value)
  if (Number.isNaN(parsed.getTime())) {
    return ''
  }

  return parsed.toISOString().slice(0, 10)
}

export function formatRoleLabel(role: string) {
  const normalized = role.toLowerCase()
  if (normalized === 'admin') {
    return 'Admin'
  }
  if (normalized === 'disponent') {
    return 'Disponent'
  }
  if (normalized === 'fahrer') {
    return 'Fahrer'
  }

  return role
}
