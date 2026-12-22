// A phone somewhere else shows the same times. The module is loaded after that, because it takes over the time zone.
Object.assign((globalThis as unknown as { process: { env: Record<string, string> } }).process.env, { TZ: 'America/New_York' })
const { describeCheckedPassengers, describeRideChange, describeWhenAndWho } = await import('./rideHistory.ts')

function assertEqual(actual: unknown, expected: unknown, label: string) {
  if (actual !== expected) {
    throw new Error(`${label}: expected ${String(expected)}, received ${String(actual)}`)
  }
}

// F13: the server sends UTC, people read the time in Berlin.
assertEqual(describeWhenAndWho('2026-12-22T09:05:30Z', 'Dora Dispo'), 'am 22.12.2026 um 10:05 Uhr von Dora Dispo', 'Winterzeit')
assertEqual(describeWhenAndWho('2026-07-01T22:30:00.123Z', 'Dora Dispo'), 'am 02.07.2026 um 00:30 Uhr von Dora Dispo', 'Sommerzeit, schon der nächste Tag')
assertEqual(describeWhenAndWho('2026-12-22T23:00:00Z', null), 'am 23.12.2026 um 00:00 Uhr von einem gelöschten Konto', 'gelöschtes Konto')

const change = { feld: 'Abfahrt', alt: null, neu: null, fahrgast: null }
assertEqual(describeRideChange({ ...change, alt: '09:00', neu: '09:30' }), 'Abfahrt: 09:30 (vorher 09:00)', 'alter und neuer Wert')
assertEqual(describeRideChange({ ...change, feld: 'Fahrer', neu: 'Frieda Fahrer' }), 'Fahrer: Frieda Fahrer (vorher leer)', 'vorher leer')
assertEqual(describeRideChange({ ...change, feld: 'Endzeit', alt: '11:00' }), 'Endzeit: leer (vorher 11:00)', 'jetzt leer')
assertEqual(describeRideChange({ ...change, feld: 'Bemerkung' }), 'Bemerkung geändert', 'ohne Werte')
assertEqual(describeRideChange({ ...change, feld: 'Telefon', fahrgast: 'Anna Test' }), 'Anna Test: Telefon geändert', 'ohne Werte, mit Fahrgast')
assertEqual(describeRideChange({ ...change, feld: 'Abholung Rückfahrt', alt: '12:00', neu: '12:30', fahrgast: 'Anna Test' }), 'Anna Test: Abholung Rückfahrt: 12:30 (vorher 12:00)', 'Werte eines Fahrgasts')
assertEqual(describeRideChange({ ...change, feld: 'Abholung Rückfahrt' }), 'Abholung Rückfahrt geändert', 'Bezeichnung aus zwei Wörtern')
// Some names of fields already say what happened.
assertEqual(describeRideChange({ ...change, feld: 'Fahrgast hinzugefügt', fahrgast: 'Anna Test' }), 'Fahrgast hinzugefügt: Anna Test', 'sagt selbst, was geschah')
assertEqual(describeRideChange({ ...change, feld: 'Fahrgast entfernt', alt: 'Anna Test', fahrgast: 'Anna Test' }), 'Fahrgast entfernt: Anna Test', 'Name nur einmal')
assertEqual(describeRideChange({ ...change, feld: 'Fahrgast hinzugefügt' }), 'Fahrgast hinzugefügt', 'ohne Name')
assertEqual(describeRideChange({ ...change, feld: 'Haken entfernt', fahrgast: 'Anna Test' }), 'Haken entfernt: Anna Test', 'Haken')
assertEqual(describeRideChange({ ...change, feld: 'Hinweise für die Fahrt', fahrgast: 'Anna Test' }), 'Anna Test: Hinweise für die Fahrt geändert', 'Bezeichnung aus mehreren Wörtern')
assertEqual(describeRideChange({ ...change, feld: 'Rückfahrt', alt: 'nein', neu: 'ja', fahrgast: 'Anna Test' }), 'Anna Test: Rückfahrt: ja (vorher nein)', 'ja und nein')

assertEqual(describeCheckedPassengers([{ istAbgehakt: false }, {}]), null, 'niemand abgehakt')
assertEqual(describeCheckedPassengers([{ istAbgehakt: true }, {}]), 'Bei dieser Fahrt ist schon 1 Fahrgast abgehakt.', 'einer abgehakt')
assertEqual(describeCheckedPassengers([{ istAbgehakt: true }, { istAbgehakt: true }]), 'Bei dieser Fahrt sind schon 2 Fahrgäste abgehakt.', 'zwei abgehakt')
