// Somebody else saved an entry while it was open in a form (F13). The own changes are then applied to what is saved
// now. That takes three states of the form: as it was opened (base), as it is now (own), and as it would open for the
// entry of now (current).

export type Field<T> = {
  label: string
  // Everything that belongs to the field, so that it is never taken over in part.
  keys: Array<keyof T>
  // What counts when two states are compared, as the server would store it.
  value: (form: T) => unknown
  // The value for people. Empty means that there is none.
  text: (form: T) => string
}

export const plain = (value: unknown) => typeof value === 'string' ? value.trim() : value || ''

export function field<T>(
  label: string,
  keys: Array<keyof T>,
  value: Field<T>['value'] = form => keys.map(key => plain(form[key])),
  text: Field<T>['text'] = form => String(plain(form[keys[0]])),
): Field<T> {
  return { label, keys, value, text }
}

/** The initiative of an entry, which forms keep as text. */
export const initiativeField = <T extends { initiativeId: string }>(initiatives: Array<{ id: number; name: string }>): Field<T> => field<T>(
  'Initiative',
  ['initiativeId'],
  undefined,
  ({ initiativeId }) => initiatives.find(({ id }) => String(id) === initiativeId)?.name ?? 'andere Initiative',
)

export const isSame = <T>({ value }: Field<T>, left: T, right: T) => JSON.stringify(value(left)) === JSON.stringify(value(right))

/**
 * The current state with every field that was changed here and is not already the same there. Where a field counts
 * as a whole with others (isOwn), it is taken over although it was not changed itself.
 */
export function mergeFields<T>(fields: Field<T>[], base: T, own: T, current: T, isOwn: (item: Field<T>) => boolean = () => false) {
  const isChanged = (item: Field<T>) => !isSame(item, own, base)
  const taken = fields.filter(item => (isOwn(item) || isChanged(item)) && !isSame(item, own, current))
  const keys = taken.flatMap(item => item.keys)
  const form = { ...current }
  for (const key of keys) form[key] = own[key]

  return {
    form,
    keys,
    changedByBoth: taken.filter(item => !isOwn(item) && !isSame(item, current, base)).map((item): Both => [item.label, item.text(current)]),
    alreadyThere: fields.filter(item => isChanged(item) && isSame(item, own, current)).map(item => item.label),
  }
}

// The name of a field, and what is saved there.
export type Both = [label: string, saved: string]
export const describe = ([label, saved]: Both) => `${label}: ${saved || 'leer'}`

export type EntryMerge<T> = {
  form: T
  // Saving would still change something.
  hasOwnChanges: boolean
  // Changed only by somebody else, so the form has it now.
  takenOver: string[]
  // Changed here and by somebody else, with what is saved: "Telefon: 0123". The form has the own value.
  changedByBoth: string[]
}

/** The form of an entry that has only fields, such as a passenger or a vehicle. */
export function mergeEntry<T>(fields: Field<T>[], base: T, own: T, current: T): EntryMerge<T> {
  const { form, keys, changedByBoth } = mergeFields(fields, base, own, current)
  return {
    form,
    hasOwnChanges: keys.length > 0,
    takenOver: fields.filter(item => isSame(item, own, base) && !isSame(item, current, base)).map(({ label }) => label),
    changedByBoth: changedByBoth.map(describe),
  }
}
