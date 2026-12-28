import type { BroadcastRecipient, NotificationRecipientRole, SendNotificationRequest } from '../../types/Notifications'

export type RecipientChoice = {
  // Nothing is chosen at first, so that nobody writes to everybody by mistake.
  kind: 'everybody' | 'roles' | 'people' | null
  // Only the administration has a choice. With single people it shortens the list and changes nothing about who is chosen.
  initiativeId: number | null
  roles: NotificationRecipientRole[]
  userIds: number[]
}

export const nobody: RecipientChoice = { kind: null, initiativeId: null, roles: [], userIds: [] }

export const roleNames: Record<NotificationRecipientRole, string> = {
  Admin: 'Administratoren',
  Disponent: 'Disponenten',
  Fahrer: 'Fahrer',
  Gast: 'Gäste',
}

export const allRoles = Object.keys(roleNames) as NotificationRecipientRole[]

export const sortByName = (people: BroadcastRecipient[]) => [...people].sort((left, right) => left.name.localeCompare(right.name, 'de') || left.id - right.id)

/** Whoever has every word of the search in the name, the roles or the initiative, so that "Beispiel, Erika" finds Erika Beispiel. */
export function findPeople(people: BroadcastRecipient[], search: string, describe: (person: BroadcastRecipient) => string) {
  const words = search.toLocaleLowerCase('de').split(/[\s,]+/)
  return people.filter((person) => {
    const text = `${person.name} ${describe(person)}`.toLocaleLowerCase('de')
    return words.every((word) => text.includes(word))
  })
}

/** Who gets the mail, as the server decides it as well. */
export function findReached(people: BroadcastRecipient[], { kind, initiativeId, roles, userIds }: RecipientChoice) {
  if (kind === null) return []
  if (kind === 'people') return people.filter((person) => userIds.includes(person.id))

  const wanted = roles.map((role) => role.toLowerCase())
  return people.filter((person) => (initiativeId === null || person.initiativeId === initiativeId)
    && (kind === 'everybody' || person.roles.some((role) => wanted.includes(role.toLowerCase()))))
}

/** What is still missing before the mail can be sent, or nothing. */
export function findMissingChoice({ kind, roles, userIds }: RecipientChoice) {
  if (kind === null) return 'Bitte wähle aus, wer die Rundmail bekommen soll.'
  if (kind === 'roles' && roles.length === 0) return 'Bitte wähle mindestens eine Rolle aus.'
  if (kind === 'people' && userIds.length === 0) return 'Bitte wähle mindestens eine Person aus.'
  return null
}

/** The part of the request that names the recipients. The order in which they were chosen makes no difference. */
export function toRecipients({ kind, initiativeId, roles, userIds }: RecipientChoice): Pick<SendNotificationRequest, 'everybody' | 'roles' | 'userIds' | 'initiativeIds'> {
  if (kind === 'people') return { userIds: [...userIds].sort((left, right) => left - right) }

  const initiativeIds = initiativeId === null ? undefined : [initiativeId]
  return kind === 'roles' ? { roles: allRoles.filter((role) => roles.includes(role)), initiativeIds } : { everybody: true, initiativeIds }
}

/** "Anna, Bernd und 3 weitere" */
export function listNames(people: BroadcastRecipient[], limit: number) {
  const names = people.slice(0, limit).map((person) => person.name).join(', ')
  return people.length > limit ? `${names} und ${people.length - limit} weitere` : names
}
