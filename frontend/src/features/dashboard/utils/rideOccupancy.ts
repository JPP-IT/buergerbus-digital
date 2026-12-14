import type { RideOccupancy, RideType } from '../../../types/DashboardRide'
import type { RideFormState } from '../types/rideFormTypes'
import { calculateDefaultRideEnd } from './defaultRideEnd.ts'
import { getNextDayLimit, getPassengerTimes, getRideStart } from './rideEditing.ts'
import { hasPassengerDraftContent } from './rideFormUtils.ts'

type OccupancyPreview = {
  occupancy: RideOccupancy | null
  error?: string
}

export function getRideOccupancyPreview(
  ride: RideFormState,
  capacity: number,
  defaultRideDurationMinutes: number,
  type?: RideType,
): OccupancyPreview {
  if (!ride.date) return { occupancy: null }

  const passengers = ride.passengers.filter((passenger) => hasPassengerDraftContent(passenger, type))
  if (!ride.endTime && passengers.every((passenger) => !passenger.time)) return { occupancy: null }

  // The same times as they are saved.
  const endDate = ride.endDate || ride.date
  const enteredEnd = ride.endTime ? `${endDate}T${ride.endTime}:00` : null
  const nextDayLimit = getNextDayLimit(passengers, ride.date, enteredEnd, ride.loadedRide)
  const start = getRideStart(passengers, ride.date, ride.loadedRide, nextDayLimit)
  const defaultEnd = calculateDefaultRideEnd(ride.date, start.slice(11, 16), defaultRideDurationMinutes)
  const end = enteredEnd ?? (defaultEnd && `${defaultEnd.date}T${defaultEnd.time}:00`)
  if (!end) return { occupancy: null }

  if (end <= start) return { occupancy: null, error: 'Das Fahrtende muss nach der ersten Abholung liegen.' }

  // Collect seat changes at each boundary. Alighting and boarding at the
  // same instant contribute to the new section together.
  const changes = new Map<string, number>([[start, 0], [end, 0]])
  for (const passenger of passengers) {
    const times = getPassengerTimes(passenger, ride.date, endDate, ride.loadedRide, nextDayLimit)
    const pickup = times.startzeit ?? start
    const dropOff = times.endzeit ?? end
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
