import { useEffect, useState } from 'react'
import { getAbsences } from '../../../services/absenceApi'
import type { Absence } from '../../../types/Absence'

type LoadedAbsences = { initiativeId: number | null; absences: Absence[]; hasError: boolean }

const noAbsences: Absence[] = []

/**
 * The absences of the drivers (F04), to mark an absent driver in the calendar, in the day and in the form of a ride.
 * They are loaded again each time a dialog opens or closes. The server checks the driver again when a ride is saved.
 * A driver gets only the own ones.
 */
export function useDriverAbsences(isNeeded: boolean, initiativeId: number | null, isDialogOpen: boolean) {
  const [loaded, setLoaded] = useState<LoadedAbsences | null>(null)

  useEffect(() => {
    if (!isNeeded) return
    let isCancelled = false

    getAbsences({ initiativeId })
      .then((absences) => ({ initiativeId, absences, hasError: false }))
      // Without the marks every driver would look available, so the hint about it is shown instead.
      .catch(() => ({ initiativeId, absences: noAbsences, hasError: true }))
      .then((result) => { if (!isCancelled) setLoaded(result) })

    return () => { isCancelled = true }
  }, [isNeeded, initiativeId, isDialogOpen])

  const current = loaded?.initiativeId === initiativeId ? loaded : null
  return { absences: current?.absences ?? noAbsences, hasAbsenceError: current?.hasError ?? false }
}
