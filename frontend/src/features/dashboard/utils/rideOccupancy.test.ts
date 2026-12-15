import { getRideOccupancyPreview, RIDE_END_BEFORE_DEPARTURE } from './rideOccupancy.ts'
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

// A time before the departure is on the following day.
const overnight = {
  ...ride,
  endTime: '00:30',
  passengers: [{ ...createEmptyPassenger(1), time: '23:45', endTime: '00:00' }],
}
assertEqual(getRideOccupancyPreview(overnight, 1, 60).occupancy?.abschnitte, [
  { startzeit: '2026-07-16T23:45:00', endzeit: '2026-07-17T00:00:00', belegt: 1, frei: 0 },
  { startzeit: '2026-07-17T00:00:00', endzeit: '2026-07-17T00:30:00', belegt: 0, frei: 1 },
])

const reversed = { ...ride, passengers: [{ ...ride.passengers[0], endTime: '09:00' }] }
assertEqual(getRideOccupancyPreview(reversed, 2, 60).occupancy, null)

// Without an end the ride lasts the standard duration, at least until the passenger without drop-off is out.
assertEqual(getRideOccupancyPreview({ ...ride, endTime: '' }, 2, 45).occupancy?.abschnitte.at(-1)?.endzeit, '2026-07-16T10:15:00')
assertEqual(
  getRideOccupancyPreview({ ...ride, endTime: '', passengers: [ride.passengers[0]] }, 2, 45).occupancy?.abschnitte.at(-1)?.endzeit,
  '2026-07-16T09:45:00',
)

// The seat is free between the appointment and the way back.
const doctor = {
  ...ride,
  endTime: '',
  departureTime: '09:00',
  passengers: [{
    ...createEmptyPassenger(1),
    name: 'Ada',
    time: '09:10',
    appointmentTime: '09:40',
    hasReturnTrip: true,
    returnPickupAddress: 'Praxis',
    returnDestinationAddress: 'Zuhause',
    returnTime: '11:00',
    returnEndTime: '11:30',
  }],
}
assertEqual(getRideOccupancyPreview(doctor, 1, 60).occupancy?.abschnitte, [
  { startzeit: '2026-07-16T09:00:00', endzeit: '2026-07-16T09:10:00', belegt: 0, frei: 1 },
  { startzeit: '2026-07-16T09:10:00', endzeit: '2026-07-16T09:40:00', belegt: 1, frei: 0 },
  { startzeit: '2026-07-16T09:40:00', endzeit: '2026-07-16T11:00:00', belegt: 0, frei: 1 },
  { startzeit: '2026-07-16T11:00:00', endzeit: '2026-07-16T11:30:00', belegt: 1, frei: 0 },
])

// A way back that starts before the way there ends is a contradiction.
const tooEarly = { ...doctor, passengers: [{ ...doctor.passengers[0], returnTime: '09:30' }] }
assertEqual(getRideOccupancyPreview(tooEarly, 1, 60).occupancy, null)

// An end at the departure is no end.
assertEqual(getRideOccupancyPreview({ ...ride, endTime: '09:00' }, 2, 60).error, RIDE_END_BEFORE_DEPARTURE)

// A ride from 09:00 to 10:00 moved to 13:00 with the end forgotten does not take the vehicle for 21 hours.
const moved = { ...ride, departureTime: '13:00', passengers: [{ ...createEmptyPassenger(1), time: '13:10', endTime: '13:40' }] }
assertEqual(getRideOccupancyPreview(moved, 2, 60), { occupancy: null, error: RIDE_END_BEFORE_DEPARTURE })
// Ending on the following day has to be chosen then.
assertEqual(
  getRideOccupancyPreview({ ...moved, endOnFollowingDay: true }, 2, 60).occupancy?.abschnitte.at(-1)?.endzeit,
  '2026-07-17T10:00:00',
)

// In a theme ride the destination is also in an empty row, which is not saved.
const emptyThemeRow = { ...ride, passengers: [{ ...createEmptyPassenger(1), time: '09:00' }, { ...createEmptyPassenger(2), destinationAddress: 'Markt' }] }
assertEqual(getRideOccupancyPreview(emptyThemeRow, 2, 60, 'theme').occupancy?.maximaleBelegung, 1)
assertEqual(getRideOccupancyPreview(emptyThemeRow, 2, 60, 'standard').occupancy?.maximaleBelegung, 2)
