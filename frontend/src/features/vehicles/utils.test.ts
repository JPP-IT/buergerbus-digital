import assert from 'node:assert/strict'
import { test } from 'node:test'

import { mergeEntry } from '../../utils/mergeFields.ts'
import { createEmptyVehicleForm, dueLabel, formatCurrency, formatKilometerstand, parseKilometerstand, parseKosten, toDateInputValue, toKostenInput, vehicleFields } from './utils.ts'

test('F20: a mileage is read with and without a separator for the thousands', () => {
  for (const text of ['123000', '123.000', '123 000', ' 123.000 ', '123.000 km', '123000km', '123\u00a0000']) {
    assert.equal(parseKilometerstand(text), 123000, text)
  }
  assert.equal(parseKilometerstand('0'), 0)
  assert.equal(parseKilometerstand('999'), 999)
  assert.equal(parseKilometerstand('1.234.567'), 1234567)
})

test('F20: a year typed with two digits is shown in the form as it is saved, so it can be corrected', () => {
  assert.equal(toDateInputValue('0026-05-01T00:00:00'), '0026-05-01')
  assert.equal(toDateInputValue('2026-05-01T00:00:00'), '2026-05-01')
})

test('F20: a maintenance is due from its day on, and soon thirty days ahead', () => {
  const today = new Date(2026, 11, 25, 14, 30)
  assert.equal(dueLabel('2026-12-24T00:00:00', today), 'fällig')
  assert.equal(dueLabel('2026-12-25T00:00:00', today), 'fällig')
  assert.equal(dueLabel('2026-12-26T00:00:00', today), 'bald fällig')
  assert.equal(dueLabel('2027-01-24T00:00:00', today), 'bald fällig')
  assert.equal(dueLabel('2027-01-25T00:00:00', today), null)
  // The clocks change in between.
  assert.equal(dueLabel('2027-04-14T00:00:00', new Date(2027, 2, 15)), 'bald fällig')
  assert.equal(dueLabel('2027-04-15T00:00:00', new Date(2027, 2, 15)), null)
  assert.equal(dueLabel(null, today), null)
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

test('F13: what two people have changed about a vehicle is compared as it is meant', () => {
  const opened = { ...createEmptyVehicleForm(), kilometerstand: '122000', initiativeId: '1', status: 'Aktiv' }
  const merge = (own: Partial<typeof opened>, current: Partial<typeof opened>) => {
    const { form, ...rest } = mergeEntry(vehicleFields([{ id: 2, name: 'Testinitiative B' }]), opened, { ...opened, ...own }, { ...opened, ...current })
    return { ...rest, saved: [form.kilometerstand, form.initiativeId, form.status] }
  }

  assert.deepEqual(merge({ kilometerstand: '123.000' }, { kilometerstand: '123000', status: 'Defekt' }),
    { hasOwnChanges: false, takenOver: ['Status'], changedByBoth: [], saved: ['123000', '1', 'Defekt'] })
  assert.deepEqual(merge({ kilometerstand: '123.000', initiativeId: '3' }, { kilometerstand: '122500', initiativeId: '2' }),
    { hasOwnChanges: true, takenOver: [], changedByBoth: ['Initiative: Testinitiative B', 'Kilometerstand: 122.500 km'], saved: ['123.000', '3', 'Aktiv'] })
  assert.deepEqual(merge({ status: ' ' }, { status: 'Defekt', initiativeId: '4' }),
    { hasOwnChanges: true, takenOver: ['Initiative'], changedByBoth: ['Status: Defekt'], saved: ['122000', '4', ' '] })
})
