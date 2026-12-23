import { useEffect, useMemo, useState } from 'react'
import { getFahrzeugBelegung } from '../../../services/fahrzeugApi'
import type { Fahrzeug } from '../../../types/Fahrzeug'
import type { FahrzeugBelegung } from '../../../types/FahrzeugBelegung'
import type { CalendarPeriod } from '../utils/calendarViewUtils'
import { mapOccupancyToCalendar } from '../utils/vehicleOccupancy'

/** Loads the calendar of the guests. Everybody else sees the rides instead. */
export function useVehicleOccupancy(isEnabled: boolean, vehicles: Fahrzeug[], { from, to }: CalendarPeriod) {
  const [occupancy, setOccupancy] = useState<FahrzeugBelegung[]>([])
  const [loadedPeriod, setLoadedPeriod] = useState('')
  const [hasOccupancyError, setHasOccupancyError] = useState(false)
  const period = `${from}/${to}`

  useEffect(() => {
    if (!isEnabled) {
      return
    }

    let isCancelled = false

    async function loadOccupancy() {
      try {
        const data = await getFahrzeugBelegung({ from, to })

        if (!isCancelled) {
          setOccupancy(data)
          setLoadedPeriod(`${from}/${to}`)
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
  }, [isEnabled, from, to])

  const occupiedTimes = useMemo(() => mapOccupancyToCalendar(occupancy, vehicles), [occupancy, vehicles])

  return { occupiedTimes, hasOccupancyError, isLoadingOccupancy: isEnabled && !hasOccupancyError && loadedPeriod !== period }
}
