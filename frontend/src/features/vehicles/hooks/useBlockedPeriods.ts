import { useCallback, useEffect, useRef, useState } from 'react'
import { getBlockedPeriods } from '../../../services/blockedPeriodApi'
import type { BlockedPeriod } from '../../../types/BlockedPeriod'

const none: BlockedPeriod[] = []

/** Loads when which vehicle is blocked (F19). Guests see it as taken in the calendar of the vehicles instead. */
export function useBlockedPeriods(isEnabled: boolean) {
  const [blockedPeriods, setBlockedPeriods] = useState<BlockedPeriod[]>(none)
  const [blockedPeriodsError, setBlockedPeriodsError] = useState('')

  const latestLoad = useRef(0)

  // Rejects when they could not be loaded. What was there before stays.
  const reloadBlockedPeriods = useCallback(async () => {
    const load = ++latestLoad.current
    try {
      const loaded = await getBlockedPeriods()
      if (load !== latestLoad.current) return
      setBlockedPeriods(loaded)
      setBlockedPeriodsError('')
    } catch (reason) {
      // Without a word every vehicle would look available.
      if (load === latestLoad.current) setBlockedPeriodsError(reason instanceof Error ? reason.message : 'Die Sperrzeiten konnten nicht geladen werden.')
      throw reason
    }
  }, [])

  useEffect(() => {
    if (!isEnabled) return
    void reloadBlockedPeriods().catch(() => undefined)
    return () => { latestLoad.current += 1 }
  }, [isEnabled, reloadBlockedPeriods])

  return { blockedPeriods: isEnabled ? blockedPeriods : none, blockedPeriodsError: isEnabled ? blockedPeriodsError : '', reloadBlockedPeriods }
}
