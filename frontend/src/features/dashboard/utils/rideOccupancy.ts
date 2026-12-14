import type { RideOccupancy } from '../../../types/DashboardRide'
import type { RideFormState } from '../types/rideFormTypes'
import { calculateDefaultRideEnd } from './defaultRideEnd.ts'
import { getPassengerEndTimestamp, hasPassengerDraftContent } from './rideFormUtils.ts'

type OccupancyPreview = {
  occupancy: RideOccupancy | null
  error?: string
}

export function getRideOccupancyPreview(
  ride: RideFormState,
  capacity: number,
  defaultRideDurationMinutes: number,
): OccupancyPreview {
  if (!ride.date) return { occupancy: null }

  const passengers = ride.passengers.filter(hasPassengerDraftContent)
  const firstPickup = passengers.map(passenger => passenger.time).filter(Boolean).sort()[0]
  if (!firstPickup && !ride.endTime) return { occupancy: null }

  const startTime = firstPickup ?? '00:00'
  const start = `${ride.date}T${startTime}:00`
  const defaultEnd = calculateDefaultRideEnd(ride.date, startTime, defaultRideDurationMinutes)
  const endDate = ride.endTime ? ride.endDate || ride.date : defaultEnd?.date ?? ride.date
  const endTime = ride.endTime || defaultEnd?.time
  if (!endTime) return { occupancy: null }

  const end = `${endDate}T${endTime}:00`
  if (end <= start) return { occupancy: null, error: 'Das Fahrtende muss nach der ersten Abholung liegen.' }

  // Collect seat changes at each boundary. Alighting and boarding at the
  // same instant contribute to the new section together.
  const changes = new Map<string, number>([[start, 0], [end, 0]])
  for (const passenger of passengers) {
    const pickup = passenger.time ? `${ride.date}T${passenger.time}:00` : start
    const dropOff = getPassengerEndTimestamp(passenger, ride.date, endDate) ?? end
    if (pickup < start || dropOff <= pickup || dropOff > end) {
      const name = passenger.name.trim() || 'Fahrgast ohne Namen'
      return { occupancy: null, error: `${name}\u2009–\u2009Einstieg und Ausstieg müssen in dieser Reihenfolge innerhalb der Fahrt liegen.` }
    }

    const seats = passenger.hatBegleitperson ? 2 : 1
    changes.set(pickup, (changes.get(pickup) ?? 0) + seats)
    changes.set(dropOff, (changes.get(dropOff) ?? 0) - seats)
  }

  const boundaries = [...changes.keys()].sort()
  let occupied = 0
  let peak = 0
  const segments = boundaries.slice(0, -1).map((from, index) => {
    occupied += changes.get(from) ?? 0
    peak = Math.max(peak, occupied)
    return {
      startzeit: from,
      endzeit: boundaries[index + 1],
      belegt: occupied,
      frei: Math.max(0, capacity - occupied),
    }
  })

  return { occupancy: { kapazitaet: capacity, maximaleBelegung: peak, abschnitte: segments } }
}
