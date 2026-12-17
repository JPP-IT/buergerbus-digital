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
