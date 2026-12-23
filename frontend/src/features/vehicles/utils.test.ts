import assert from 'node:assert/strict'
import { test } from 'node:test'

import { formatCurrency, formatKilometerstand, parseKilometerstand, parseKosten, toKostenInput } from './utils.ts'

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

test('F20: an amount is read with a dot for the thousands and a comma for the cents', () => {
  const amounts: Array<[string, number]> = [
    ['1250', 1250], ['1.250', 1250], ['1 250', 1250], ['1.250,50', 1250.5], ['1250,5', 1250.5], ['12,50', 12.5], ['12,5', 12.5], ['0,99', 0.99],
    ['1.234.567,89', 1234567.89], ['12.50', 12.5], ['12.5', 12.5], [' 80 € ', 80], ['1.250,50 €', 1250.5], ['80 Euro', 80], ['0', 0], ['-12,50', -12.5],
  ]
  for (const [text, amount] of amounts) assert.equal(parseKosten(text), amount, text)
})

test('F20: what could mean another amount is none', () => {
  for (const text of ['', '€', '1,250', '1.2500', '1,250.50', '1250.505', '12,505', '1.25,00', '12,', ',50', '1e3', 'viel']) assert.equal(parseKosten(text), null, text)
})

test('F20: an amount that the list or the form shows can be typed in again', () => {
  for (const value of [0, 12.5, 120, 1250, 1250.55, 1234567.89, -12.5]) {
    assert.equal(parseKosten(formatCurrency(value)), value)
    assert.equal(parseKosten(toKostenInput(value)), value)
  }
  assert.equal(toKostenInput(1250.5), '1250,50')
  assert.equal(toKostenInput(1250), '1250')
  assert.equal(toKostenInput(null), '')
})
