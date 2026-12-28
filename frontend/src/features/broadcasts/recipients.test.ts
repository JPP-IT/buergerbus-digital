import assert from 'node:assert/strict'
import test from 'node:test'
import type { BroadcastRecipient } from '../../types/Notifications'
import { findMissingChoice, findPeople, findReached, listNames, nobody, sortByName, toRecipients, type RecipientChoice } from './recipients.ts'

const person = (id: number, name: string, initiativeId: number, ...roles: string[]): BroadcastRecipient => ({ id, name, initiativeId, initiativeName: null, roles })
const people = [
  person(2, 'Anna', 1, 'Disponent', 'Fahrer'),
  person(10, 'Bernd', 1, 'Gast'),
  person(3, 'Clara', 2, 'Fahrer'),
  person(4, 'Dora', 2, 'Admin'),
]
const reached = (choice: Partial<RecipientChoice>) => findReached(people, { ...nobody, ...choice }).map(({ name }) => name)
// As the server gets it: what is undefined is left out.
const sent = (choice: Partial<RecipientChoice>) => JSON.parse(JSON.stringify(toRecipients({ ...nobody, ...choice })))

test('nothing is chosen at first, and that reaches nobody', () => {
  assert.deepEqual(reached({}), [])
  // What is left of another choice does not count.
  assert.deepEqual(reached({ initiativeId: 1, roles: ['Fahrer'], userIds: [2] }), [])
  assert.match(findMissingChoice(nobody)!, /wer die Rundmail bekommen soll/)
})

test('everybody means everybody, or everybody of one initiative', () => {
  assert.deepEqual(reached({ kind: 'everybody' }), ['Anna', 'Bernd', 'Clara', 'Dora'])
  assert.deepEqual(reached({ kind: 'everybody', initiativeId: 2 }), ['Clara', 'Dora'])
  assert.deepEqual(reached({ kind: 'everybody', initiativeId: 9 }), [])
  // Roles and people from before are not chosen any more.
  assert.deepEqual(reached({ kind: 'everybody', roles: ['Gast'], userIds: [3] }), ['Anna', 'Bernd', 'Clara', 'Dora'])
})

test('one of the roles is enough, and nobody is counted twice', () => {
  assert.deepEqual(reached({ kind: 'roles', roles: ['Fahrer'] }), ['Anna', 'Clara'])
  assert.deepEqual(reached({ kind: 'roles', roles: ['Fahrer', 'Disponent'] }), ['Anna', 'Clara'])
  assert.deepEqual(reached({ kind: 'roles', roles: ['Fahrer'], initiativeId: 1 }), ['Anna'])
  assert.deepEqual(reached({ kind: 'roles', roles: [], userIds: [3] }), [])
  // Older accounts have their role in small letters.
  assert.equal(findReached([person(1, 'Emil', 1, 'fahrer')], { ...nobody, kind: 'roles', roles: ['Fahrer'] }).length, 1)
})

test('single people are reached whatever the list shows', () => {
  assert.deepEqual(reached({ kind: 'people', userIds: [3, 2] }), ['Anna', 'Clara'])
  assert.deepEqual(reached({ kind: 'people', userIds: [3, 2], initiativeId: 1 }), ['Anna', 'Clara'])
  assert.deepEqual(reached({ kind: 'people', userIds: [99] }), [])
  assert.deepEqual(reached({ kind: 'people', userIds: [], roles: ['Fahrer'] }), [])
})

test('what is missing is said', () => {
  assert.match(findMissingChoice({ ...nobody, kind: 'roles', userIds: [2] })!, /mindestens eine Rolle/)
  assert.match(findMissingChoice({ ...nobody, kind: 'people', roles: ['Fahrer'] })!, /mindestens eine Person/)
  assert.equal(findMissingChoice({ ...nobody, kind: 'everybody' }), null)
  assert.equal(findMissingChoice({ ...nobody, kind: 'roles', roles: ['Gast'] }), null)
  assert.equal(findMissingChoice({ ...nobody, kind: 'people', userIds: [2] }), null)
})

test('people are found by first and last name, user name and role, in any order', () => {
  const erika = person(1, 'Erika Maria Beispiel (ebeispiel70)', 1, 'Fahrer')
  const others = [erika, person(2, 'Erik Muster (emuster)', 1, 'Fahrer'), person(3, 'Jörg Öztürk', 1, 'Gast')]
  const found = (search: string) => findPeople(others, search, ({ roles }) => roles.join(', ')).map(({ id }) => id)
  for (const search of ['erika', 'Beispiel', 'erika beispiel', 'Beispiel, Erika', ' EBEISPIEL70 ', 'beispiel fahrer']) assert.deepEqual(found(search), [1], search)
  assert.deepEqual(found('erik fahrer'), [1, 2])
  assert.deepEqual(found('ÖZTÜRK'), [3])
  assert.deepEqual(found('erika gast'), [])
  for (const nothing of ['', '  ', ',']) assert.deepEqual(found(nothing), [1, 2, 3])
})

test('people stand in the order of their names, as in a German list', () => {
  const mixed = [person(4, 'Zoe', 1), person(3, 'anna', 1), person(2, 'Ömer', 1), person(9, 'Otto', 1), person(5, 'Otto', 1)]
  assert.deepEqual(sortByName(mixed).map(({ id }) => id), [3, 2, 5, 9, 4])
  assert.equal(mixed[0].name, 'Zoe', 'the answer of the server stays as it is')
})

// The server refuses two of them together.
test('the server gets exactly one of everybody, roles and people', () => {
  const rest = { roles: ['Fahrer' as const], userIds: [2] }
  assert.deepEqual(sent({ ...rest, kind: 'everybody' }), { everybody: true })
  assert.deepEqual(sent({ ...rest, kind: 'everybody', initiativeId: 2 }), { everybody: true, initiativeIds: [2] })
  assert.deepEqual(sent({ ...rest, kind: 'roles' }), { roles: ['Fahrer'] })
  assert.deepEqual(sent({ ...rest, kind: 'roles', initiativeId: 2 }), { roles: ['Fahrer'], initiativeIds: [2] })
  // The initiative only shortened the list. The people may belong to others.
  assert.deepEqual(sent({ ...rest, kind: 'people', initiativeId: 2 }), { userIds: [2] })
})

// Otherwise ticking the same boxes in another order would make it another mail, and it would go out twice.
test('the order of the choice makes no difference', () => {
  const userIds = [10, 3, 2]
  assert.deepEqual(sent({ kind: 'people', userIds }), { userIds: [2, 3, 10] })
  assert.deepEqual(userIds, [10, 3, 2], 'the choice itself stays as it is')
  assert.deepEqual(sent({ kind: 'roles', roles: ['Gast', 'Admin'] }), sent({ kind: 'roles', roles: ['Admin', 'Gast'] }))
})

test('many names are cut short', () => {
  assert.equal(listNames(people, 4), 'Anna, Bernd, Clara, Dora')
  assert.equal(listNames(people, 3), 'Anna, Bernd, Clara und 1 weitere')
  assert.equal(listNames(people, 1), 'Anna und 3 weitere')
  assert.equal(listNames([], 3), '')
})
