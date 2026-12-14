import type { Fahrzeug } from '../../../types/Fahrzeug'
import { toDateInputValue } from './dateUtils.ts'
import { getVehicleColor, mapOccupancyToCalendar } from './vehicleOccupancy.ts'

function assertEqual(actual: unknown, expected: unknown, label: string) {
  if (JSON.stringify(actual) !== JSON.stringify(expected)) {
    throw new Error(`${label}: expected ${JSON.stringify(expected)}, received ${JSON.stringify(actual)}`)
  }
}

const vehicles = [{ id: 4, bezeichnung: 'Bus Eins' }, { id: 7, bezeichnung: 'Bus Zwei' }] as Fahrzeug[]

function days(von: string, bis: string) {
  return mapOccupancyToCalendar([{ fahrzeugId: 7, von, bis }], vehicles)
    .map((entry) => [toDateInputValue(entry.date), entry.time, entry.endTime])
}

assertEqual(days('2026-12-16T09:00:00', '2026-12-16T10:30:00'), [['2026-12-16', '09:00', '10:30']], 'innerhalb eines Tages')
assertEqual(days('2026-12-16T22:00:00', '2026-12-17T00:00:00'), [['2026-12-16', '22:00', '24:00']], 'bis Mitternacht')
assertEqual(days('2026-12-16T23:30:00', '2026-12-17T00:15:00'), [
  ['2026-12-16', '23:30', '24:00'],
  ['2026-12-17', '00:00', '00:15'],
], 'über Mitternacht')
assertEqual(days('2026-12-31T10:00:00', '2027-01-02T16:00:00'), [
  ['2026-12-31', '10:00', '24:00'],
  ['2027-01-01', '00:00', '24:00'],
  ['2027-01-02', '00:00', '16:00'],
], 'mehrere Tage')
// Days with a change of the clock have 23 or 25 hours.
assertEqual(days('2027-03-27T10:00:00', '2027-03-29T08:00:00').map(([day]) => day), ['2027-03-27', '2027-03-28', '2027-03-29'], 'Beginn der Sommerzeit')
assertEqual(days('2027-10-30T10:00:00', '2027-11-01T08:00:00').map(([day]) => day), ['2027-10-30', '2027-10-31', '2027-11-01'], 'Ende der Sommerzeit')

const entries = mapOccupancyToCalendar([
  { fahrzeugId: 4, von: '2026-12-16T09:00:00', bis: '2026-12-17T10:00:00' },
  { fahrzeugId: 7, von: '2026-12-16T09:00:00', bis: '2026-12-16T10:00:00' },
  { fahrzeugId: 99, von: '2026-12-16T09:00:00', bis: '2026-12-16T10:00:00' },
], vehicles)
assertEqual(entries.map((entry) => entry.title), ['Bus Eins', 'Bus Eins', 'Bus Zwei', 'Fahrzeug'], 'Name des Fahrzeugs')
assertEqual(new Set(entries.map((entry) => entry.id)).size, 4, 'eigene Kennung je Eintrag')
assertEqual(entries.map((entry) => entry.vehicleColor), [4, 4, 7, 99].map((id) => getVehicleColor(vehicles, id)), 'Farbe wie in der Legende')
assertEqual(new Set([4, 7, 99].map((id) => getVehicleColor(vehicles, id))).size, 3, 'eigene Farbe je Fahrzeug und für unbekannte')
const manyVehicles = Array.from({ length: 8 }, (_, id) => ({ id })) as Fahrzeug[]
assertEqual(manyVehicles.every(({ id }) => getVehicleColor(manyVehicles, id)), true, 'Farbe auch bei vielen Fahrzeugen')

console.log('Vehicle occupancy calendar tests passed')
