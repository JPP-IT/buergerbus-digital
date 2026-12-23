import { useEffect, useState } from 'react'
import { getBlockedPeriods } from '../../../services/blockedPeriodApi'
import type { BlockedPeriod } from '../../../types/BlockedPeriod'

const none: BlockedPeriod[] = []

/** Loads when which vehicle is blocked (F19). Guests see it as taken in the calendar of the vehicles instead. */
export function useBlockedPeriods(isEnabled: boolean) {
  const [blockedPeriods, setBlockedPeriods] = useState<BlockedPeriod[]>(none)
  const [blockedPeriodsError, setBlockedPeriodsError] = useState('')

  useEffect(() => {
    if (!isEnabled) return
    let isActive = true
    getBlockedPeriods()
      .then((loaded) => {
        if (!isActive) return
        setBlockedPeriods(loaded)
        setBlockedPeriodsError('')
      })
      // Without a word every vehicle would look available.
      .catch((reason: unknown) => {
        if (isActive) setBlockedPeriodsError(reason instanceof Error ? reason.message : 'Die Sperrzeiten konnten nicht geladen werden.')
      })
    return () => { isActive = false }
  }, [isEnabled])

  return { blockedPeriods: isEnabled ? blockedPeriods : none, blockedPeriodsError: isEnabled ? blockedPeriodsError : '' }
}
