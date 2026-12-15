import type { RideOccupancy, RideType } from '../../../types/DashboardRide'
import type { RideFormState } from '../types/rideFormTypes'
import { getDepartureTime, getPassengerLegs, hasPassengerDraftContent } from './rideFormUtils.ts'
import { getPlannedRideEnd, getSeatIntervals, isDateValue, toRideTimestamp } from './rideTimes.ts'

export const RIDE_END_BEFORE_DEPARTURE =
  'Das Fahrtende muss nach der Abfahrt liegen. Endet die Fahrt erst am Folgetag, bitte „Ende am Folgetag“ ankreuzen.'

type OccupancyPreview = {
  occupancy: RideOccupancy | null
  error?: string
}

/**
 * The seats taken while the ride is entered, by the same rules as the server: a passenger takes a seat from
 * the pickup until the drop-off or the appointment, without them until the way back or the end of the ride.
 */
export function getRideOccupancyPreview(
  ride: RideFormState,
  capacity: number,
  defaultRideDurationMinutes: number,
  type?: RideType,
): OccupancyPreview {
  if (!isDateValue(ride.date)) return { occupancy: null }

  const departureTime = getDepartureTime(ride)
  if (!departureTime) return { occupancy: null }

  // In a theme ride the destination is also in an empty row, which is not saved.
  const passengers = ride.passengers.filter((passenger) => hasPassengerDraftContent(passenger, type))
  const legsByPassenger = passengers.map(passenger => getPassengerLegs(passenger, ride.date, departureTime))
  const start = `${ride.date}T${departureTime}:00`
  const statedEnd = toRideTimestamp(ride.date, departureTime, ride.endTime, ride.endOnFollowingDay)
  if (statedEnd && statedEnd <= start) return { occupancy: null, error: RIDE_END_BEFORE_DEPARTURE }

  const end = getPlannedRideEnd(start, statedEnd, legsByPassenger.flat(), defaultRideDurationMinutes)

  // Collect seat changes at each boundary. Alighting and boarding at the
  // same instant contribute to the new section together.
  const changes = new Map<string, number>([[start, 0], [end, 0]])
  for (const [index, passenger] of passengers.entries()) {
    const seats = passenger.hatBegleitperson ? 2 : 1
    let previousEnd = start

    for (const interval of getSeatIntervals(legsByPassenger[index], start, end)) {
      if (interval.start < previousEnd || interval.end <= interval.start || interval.end > end) {
        const name = passenger.name.trim() || 'Fahrgast ohne Namen'
        return { occupancy: null, error: `${name}\u2009–\u2009Abholung, Termin, Ausstieg und Rückfahrt müssen in dieser Reihenfolge innerhalb der Fahrt liegen.` }
      }

      changes.set(interval.start, (changes.get(interval.start) ?? 0) + seats)
      changes.set(interval.end, (changes.get(interval.end) ?? 0) - seats)
      previousEnd = interval.end
    }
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
