import assert from 'node:assert/strict'
import test from 'node:test'
import type { Fahrgast } from '../../types/Fahrgast'
import { filterGuests } from './utils.ts'

const guest = (id: number, vorname: string, nachname: string) => ({ id, vorname, nachname, adresse: null, telefonnummer: null }) as unknown as Fahrgast
const guests = [guest(1, 'Erika', 'Fahrgast'), guest(2, 'Gelöschter', 'Fahrgast'), guest(3, 'Erika', 'Muster')]

test('leaves out who has been deleted, but nobody who only shares a part of that name', () => {
  assert.deepEqual(filterGuests(guests, '').map(({ id }) => id), [1, 3])
  assert.deepEqual(filterGuests(guests, 'fahrgast').map(({ id }) => id), [1])
})
