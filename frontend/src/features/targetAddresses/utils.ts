import type { Initiative } from '../../types/Initiative'
import type { Zieladresse, ZieladresseInput } from '../../types/Zieladresse'
import { field, initiativeField, type Field } from '../../utils/mergeFields.ts'

export type TargetAddressSortOrder = 'az' | 'za'

export type TargetAddressFilter = {
  search: string
  // null shows every initiative.
  initiativeId: number | null
}

export type TargetAddressForm = {
  name: string
  address: string
  hints: string
  initiativeId: string
}

// Every typed word has to be somewhere, so "Bahnhof Musterstadt" finds the station in this town.
function hasAllWords(texts: (string | null)[], typed: string): boolean {
  const text = texts.join(' ').toLowerCase()
  return typed.toLowerCase().split(/\s+/).every((word) => text.includes(word))
}

export function filterTargetAddresses(addresses: Zieladresse[], { search, initiativeId }: TargetAddressFilter): Zieladresse[] {
  return addresses.filter((item) =>
    (initiativeId === null || item.initiativeId === initiativeId)
    && hasAllWords([item.bezeichnung, item.adresse, item.hinweise], search))
}

export function sortTargetAddresses(addresses: Zieladresse[], order: TargetAddressSortOrder): Zieladresse[] {
  const compare = (first: string, second: string) => first.localeCompare(second, 'de', { sensitivity: 'base' })
  const sorted = [...addresses].sort((first, second) =>
    compare(first.bezeichnung, second.bezeichnung) || compare(first.adresse, second.adresse) || first.id - second.id)
  return order === 'za' ? sorted.reverse() : sorted
}

// A ride offers only those of its own initiative. Admins receive those of all initiatives.
export function targetAddressesOfInitiative(addresses: Zieladresse[], initiativeId: number | null): Zieladresse[] {
  return addresses.filter((item) => item.initiativeId === initiativeId)
}

// What fits to the typed text while filling in a ride. An empty field offers all of them.
export function suggestTargetAddresses(addresses: Zieladresse[], typed: string): Zieladresse[] {
  const wanted = typed.trim().toLowerCase()
  const fits = ({ bezeichnung, adresse }: Zieladresse) =>
    // The one that is already there is no suggestion.
    adresse.toLowerCase() !== wanted && hasAllWords([bezeichnung, adresse], typed)
  return sortTargetAddresses(addresses.filter(fits), 'az')
}

export function createTargetAddressForm(address: Zieladresse | null, initiativeId: number | null = null): TargetAddressForm {
  return {
    name: address?.bezeichnung ?? '',
    address: address?.adresse ?? '',
    hints: address?.hinweise ?? '',
    initiativeId: String(address?.initiativeId ?? initiativeId ?? ''),
  }
}

// What is compared when somebody else has saved the target address meanwhile.
export function targetAddressFields(initiatives: Initiative[]): Field<TargetAddressForm>[] {
  return [
    field('Bezeichnung', ['name']),
    field('Adresse', ['address']),
    field('Hinweise', ['hints']),
    initiativeField(initiatives),
  ]
}

export function findTargetAddressFormError(form: TargetAddressForm, isAdmin: boolean): string | null {
  if (!form.name.trim()) return 'Bitte gib eine Bezeichnung an.'
  if (!form.address.trim()) return 'Bitte gib eine Adresse an.'
  if (isAdmin && !form.initiativeId) return 'Bitte wähle eine Initiative aus.'
  return null
}

export function toTargetAddressInput(form: TargetAddressForm, isAdmin: boolean): ZieladresseInput {
  return {
    bezeichnung: form.name.trim(),
    adresse: form.address.trim(),
    hinweise: form.hints.trim() || null,
    ...(isAdmin ? { initiativeId: Number(form.initiativeId) } : {}),
  }
}
