import assert from 'node:assert/strict'
import test from 'node:test'
import type { Zieladresse } from '../../types/Zieladresse'
import {
  createTargetAddressForm, filterTargetAddresses, findTargetAddressFormError, sortTargetAddresses, suggestTargetAddresses,
  targetAddressesOfInitiative, toTargetAddressInput,
} from './utils.ts'

function address(id: number, bezeichnung: string, overrides: Partial<Zieladresse> = {}): Zieladresse {
  return { id, bezeichnung, adresse: 'Testweg 1, 00000 Testort', hinweise: null, initiativeId: 1, initiativeName: 'Testinitiative', version: '', ...overrides }
}

const addresses = [
  address(1, 'Zahnarzt'),
  address(2, 'ärztehaus', { initiativeId: 2 }),
  address(3, 'Bahnhof', { hinweise: 'Aufzug an Gleis 1' }),
  address(4, 'Bahnhof', { adresse: 'Am Markt 2, 00000 Testort' }),
]
const idsOf = (items: Zieladresse[]) => items.map(({ id }) => id)

test('sorts by name in both directions, umlauts and capitals like in a German dictionary', () => {
  assert.deepEqual(idsOf(sortTargetAddresses(addresses, 'az')), [2, 4, 3, 1])
  assert.deepEqual(idsOf(sortTargetAddresses(addresses, 'za')), [1, 3, 4, 2])
  assert.deepEqual(idsOf(addresses), [1, 2, 3, 4], 'the loaded list stays as it is')
})

test('filters by initiative and by name, address and hints', () => {
  assert.deepEqual(idsOf(filterTargetAddresses(addresses, { search: '', initiativeId: null })), [1, 2, 3, 4])
  assert.deepEqual(idsOf(filterTargetAddresses(addresses, { search: '', initiativeId: 2 })), [2])
  assert.deepEqual(idsOf(filterTargetAddresses(addresses, { search: ' ÄRZTE ', initiativeId: null })), [2])
  assert.deepEqual(idsOf(filterTargetAddresses(addresses, { search: 'am markt', initiativeId: null })), [4])
  assert.deepEqual(idsOf(filterTargetAddresses(addresses, { search: 'gleis', initiativeId: 1 })), [3])
  assert.deepEqual(idsOf(filterTargetAddresses(addresses, { search: 'gleis', initiativeId: 2 })), [])
})

test('searches for exactly what was typed', () => {
  const special = [
    address(1, 'Klinik (Haus B)', { hinweise: 'Eingang A.1' }),
    address(2, 'Klinik Haus B', { adresse: 'Straße des 17. Juni 5/7, 00000 Testort', hinweise: 'Eingang A11' }),
    address(3, 'Café Zoë'),
  ]
  // Characters with a meaning in search patterns count as they are.
  for (const [typed, expected] of [['(haus', [1]], ['a.1', [1]], ['5/7', [2]], ['.*', []], ['%', []], ['ZOË', [3]], ['STRAßE des', [2]], ['klinik', [1, 2]], ['klinik zoë', []]] as const) {
    assert.deepEqual(idsOf(filterTargetAddresses(special, { search: typed, initiativeId: null })), expected, typed)
  }
  for (const [typed, expected] of [['(', [1]], ['.*', []], ['5/7', [2]], ['klinik', [1, 2]]] as const) {
    assert.deepEqual(idsOf(suggestTargetAddresses(special, typed)), expected, `Vorschläge: ${typed}`)
  }
})

test('every word may be somewhere else', () => {
  const places = [address(1, 'Bahnhof', { adresse: 'Am Markt 2, 00000 Musterstadt' }), address(2, 'Bahnhof', { adresse: 'Testweg 1, 00000 Oberdorf', hinweise: 'Bus nach Musterstadt' })]
  assert.deepEqual(idsOf(suggestTargetAddresses(places, 'Bahnhof Musterstadt')), [1])
  assert.deepEqual(idsOf(suggestTargetAddresses(places, ' oberdorf  bahn ')), [2])
  assert.deepEqual(idsOf(suggestTargetAddresses(places, 'Bahnhof Unterdorf')), [])
  assert.deepEqual(idsOf(filterTargetAddresses(places, { search: 'bahnhof musterstadt', initiativeId: null })), [1, 2])
  assert.deepEqual(idsOf(filterTargetAddresses(places, { search: 'markt musterstadt', initiativeId: null })), [1])
})

test('a ride only gets the target addresses of its initiative', () => {
  assert.deepEqual(idsOf(targetAddressesOfInitiative(addresses, 1)), [1, 3, 4])
  assert.deepEqual(idsOf(targetAddressesOfInitiative(addresses, 2)), [2])
  assert.deepEqual(idsOf(targetAddressesOfInitiative(addresses, 3)), [])
  assert.deepEqual(idsOf(targetAddressesOfInitiative(addresses, null)), [], 'without an initiative there is nothing to choose, not everything')
})

test('suggests by name and address, but not what is already there', () => {
  assert.deepEqual(idsOf(suggestTargetAddresses(addresses, ' ')), [2, 4, 3, 1])
  assert.deepEqual(idsOf(suggestTargetAddresses(addresses, 'BAHN')), [4, 3])
  assert.deepEqual(idsOf(suggestTargetAddresses(addresses, 'am markt')), [4])
  assert.deepEqual(idsOf(suggestTargetAddresses(addresses, 'am markt 2, 00000 testort ')), [])
  assert.deepEqual(idsOf(suggestTargetAddresses(addresses, 'Aufzug')), [], 'the hints are not shown, so they do not count')
  assert.deepEqual(idsOf(suggestTargetAddresses(addresses, 'Eigene Straße 5')), [])
})

test('the form starts with the stored values or with the chosen initiative', () => {
  assert.deepEqual(createTargetAddressForm(addresses[2], 2), { name: 'Bahnhof', address: 'Testweg 1, 00000 Testort', hints: 'Aufzug an Gleis 1', initiativeId: '1' })
  assert.deepEqual(createTargetAddressForm(null, 2), { name: '', address: '', hints: '', initiativeId: '2' })
  assert.equal(createTargetAddressForm(null).initiativeId, '')
})

test('names what is missing', () => {
  const form = { name: 'Bahnhof', address: 'Testweg 1', hints: '', initiativeId: '' }
  assert.equal(findTargetAddressFormError({ ...form, name: ' ' }, false), 'Bitte gib eine Bezeichnung an.')
  assert.equal(findTargetAddressFormError({ ...form, address: ' ' }, false), 'Bitte gib eine Adresse an.')
  assert.equal(findTargetAddressFormError(form, true), 'Bitte wähle eine Initiative aus.')
  assert.equal(findTargetAddressFormError(form, false), null)
})

test('only admins send an initiative', () => {
  const form = { name: ' Bahnhof ', address: ' Testweg 1 ', hints: ' ', initiativeId: '2' }
  assert.deepEqual(toTargetAddressInput(form, false), { bezeichnung: 'Bahnhof', adresse: 'Testweg 1', hinweise: null })
  assert.deepEqual(toTargetAddressInput(form, true), { bezeichnung: 'Bahnhof', adresse: 'Testweg 1', hinweise: null, initiativeId: 2 })
})
