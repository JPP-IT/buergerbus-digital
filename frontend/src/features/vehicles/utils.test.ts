import assert from 'node:assert/strict'
import { test } from 'node:test'

import { formatKilometerstand, parseKilometerstand } from './utils.ts'

test('F20: a mileage is read with and without a separator for the thousands', () => {
  for (const text of ['123000', '123.000', '123 000', ' 123.000 ', '123.000 km', '123000km', '123\u00a0000']) {
    assert.equal(parseKilometerstand(text), 123000, text)
  }
  assert.equal(parseKilometerstand('0'), 0)
  assert.equal(parseKilometerstand('999'), 999)
  assert.equal(parseKilometerstand('1.234.567'), 1234567)
})

test('F20: a mileage that the list shows can be typed in again', () => {
  for (const value of [0, 999, 1000, 123456, 1234567]) assert.equal(parseKilometerstand(formatKilometerstand(value)), value)
})

test('F20: what could mean another number is no mileage', () => {
  for (const text of ['', ' ', 'km', '-5', '123.5', '123,5', '123,000', '123.0000', '1234.567', '12.34.567', '1.234 567', '.123', '123.', '1e5', '0x10', 'viele']) {
    assert.equal(parseKilometerstand(text), null, text)
  }
})
