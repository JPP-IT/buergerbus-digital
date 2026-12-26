import assert from 'node:assert/strict'
import test from 'node:test'
import { createId } from './createId.ts'

// The server refuses the whole mail if it cannot read the id.
test('an id looks as the server expects it, and each one is new', () => {
  const ids = Array.from({ length: 200 }, createId)
  for (const id of ids) assert.match(id, /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/)
  assert.equal(new Set(ids).size, ids.length)
})
