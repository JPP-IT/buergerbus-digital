import { useEffect, useMemo, useState } from 'react'
import { getFahrzeugBelegung } from '../../../services/fahrzeugApi'
import type { Fahrzeug } from '../../../types/Fahrzeug'
import type { FahrzeugBelegung } from '../../../types/FahrzeugBelegung'
import { mapOccupancyToCalendar } from '../utils/vehicleOccupancy'

/** Loads the calendar of the guests. Everybody else sees the rides instead. */
export function useVehicleOccupancy(isEnabled: boolean, vehicles: Fahrzeug[]) {
  const [occupancy, setOccupancy] = useState<FahrzeugBelegung[]>([])
  const [hasOccupancyError, setHasOccupancyError] = useState(false)

  useEffect(() => {
    if (!isEnabled) {
      return
    }

    let isCancelled = false

    async function loadOccupancy() {
      try {
        const data = await getFahrzeugBelegung()

        if (!isCancelled) {
          setOccupancy(data)
          setHasOccupancyError(false)
        }
      } catch {
        // An empty calendar would look as if every vehicle were free.
        if (!isCancelled) {
          setHasOccupancyError(true)
        }
      }
    }

    void loadOccupancy()

    return () => {
      isCancelled = true
    }
  }, [isEnabled])

  const occupiedTimes = useMemo(() => mapOccupancyToCalendar(occupancy, vehicles), [occupancy, vehicles])

  return { occupiedTimes, hasOccupancyError }
}
