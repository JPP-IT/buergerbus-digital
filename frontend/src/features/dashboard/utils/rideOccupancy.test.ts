import { getRideOccupancyPreview } from './rideOccupancy.ts'
import { createEmptyPassenger, createInitialRideForms } from './rideFormUtils.ts'

function assertEqual(actual: unknown, expected: unknown) {
  if (JSON.stringify(actual) !== JSON.stringify(expected)) {
    throw new Error(`Erwartet: ${JSON.stringify(expected)}, erhalten: ${JSON.stringify(actual)}`)
  }
}

const ride = {
  ...createInitialRideForms().standard,
  date: '2026-07-16',
  endTime: '10:00',
  passengers: [
    { ...createEmptyPassenger(1), time: '09:00', endTime: '09:30', hatBegleitperson: true },
    { ...createEmptyPassenger(2), time: '09:30', hilfsmittel: 'Rollator' },
    createEmptyPassenger(3),
  ],
}

assertEqual(getRideOccupancyPreview(ride, 2, 60).occupancy, {
  kapazitaet: 2,
  maximaleBelegung: 2,
  abschnitte: [
    { startzeit: '2026-07-16T09:00:00', endzeit: '2026-07-16T09:30:00', belegt: 2, frei: 0 },
    { startzeit: '2026-07-16T09:30:00', endzeit: '2026-07-16T10:00:00', belegt: 1, frei: 1 },
  ],
})

const overlap = { ...ride, passengers: [ride.passengers[0], { ...ride.passengers[1], time: '09:25' }] }
assertEqual(getRideOccupancyPreview(overlap, 2, 60).occupancy?.maximaleBelegung, 3)

const overnight = {
  ...ride,
  endTime: '00:30',
  endDate: '2026-07-17',
  passengers: [{ ...createEmptyPassenger(1), time: '23:45', endTime: '00:00', endsOnRideEndDate: true }],
}
assertEqual(getRideOccupancyPreview(overnight, 1, 60).occupancy?.abschnitte, [
  { startzeit: '2026-07-16T23:45:00', endzeit: '2026-07-17T00:00:00', belegt: 1, frei: 0 },
  { startzeit: '2026-07-17T00:00:00', endzeit: '2026-07-17T00:30:00', belegt: 0, frei: 1 },
])

// Nobody has to tick a box for a pickup after midnight, and the preview shows the times that are saved.
const night = { ...overnight, passengers: [...overnight.passengers, { ...createEmptyPassenger(2), time: '00:10', endTime: '00:20' }] }
assertEqual(getRideOccupancyPreview(night, 1, 60).occupancy?.abschnitte, [
  { startzeit: '2026-07-16T23:45:00', endzeit: '2026-07-17T00:00:00', belegt: 1, frei: 0 },
  { startzeit: '2026-07-17T00:00:00', endzeit: '2026-07-17T00:10:00', belegt: 0, frei: 1 },
  { startzeit: '2026-07-17T00:10:00', endzeit: '2026-07-17T00:20:00', belegt: 1, frei: 0 },
  { startzeit: '2026-07-17T00:20:00', endzeit: '2026-07-17T00:30:00', belegt: 0, frei: 1 },
])

const reversed = { ...ride, passengers: [{ ...ride.passengers[0], endTime: '09:00' }] }
assertEqual(getRideOccupancyPreview(reversed, 2, 60).occupancy, null)
assertEqual(getRideOccupancyPreview({ ...ride, endTime: '' }, 2, 45).occupancy?.abschnitte.at(-1)?.endzeit, '2026-07-16T09:45:00')
assertEqual(getRideOccupancyPreview({ ...ride, endTime: '', passengers: [createEmptyPassenger(1)] }, 2, 45).occupancy, null)

// Without an end, nobody has said that the ride ends on the next day. The server refuses that.
const lateDraft = { ...ride, endTime: '', endDate: ride.date, passengers: [{ ...createEmptyPassenger(1), time: '23:30', endTime: '00:15' }] }
assertEqual(getRideOccupancyPreview(lateDraft, 2, 60).occupancy, null)
assertEqual(getRideOccupancyPreview({ ...lateDraft, endDate: '2026-07-17' }, 2, 60).occupancy?.maximaleBelegung, 1)

// In a theme ride the destination is also in an empty row, which is not saved.
const emptyThemeRow = { ...ride, passengers: [{ ...createEmptyPassenger(1), time: '09:00' }, { ...createEmptyPassenger(2), destinationAddress: 'Markt' }] }
assertEqual(getRideOccupancyPreview(emptyThemeRow, 2, 60, 'theme').occupancy?.maximaleBelegung, 1)
assertEqual(getRideOccupancyPreview(emptyThemeRow, 2, 60, 'standard').occupancy?.maximaleBelegung, 2)
