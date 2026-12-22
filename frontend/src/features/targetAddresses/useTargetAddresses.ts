import { useEffect, useState } from 'react'
import { getZieladressen } from '../../services/zieladresseApi'
import type { Zieladresse } from '../../types/Zieladresse'

/** The target addresses to choose from in a ride of the initiative. Only the staff may load them. */
export function useTargetAddresses(canManageTargetAddresses: boolean, initiativeId: number | null): Zieladresse[] {
  const [addresses, setAddresses] = useState<Zieladresse[]>([])

  useEffect(() => {
    if (!canManageTargetAddresses) return
    let isActive = true
    void getZieladressen()
      .then((loaded) => { if (isActive) setAddresses(loaded) })
      // Without them every address can still be typed.
      .catch(() => undefined)
    return () => { isActive = false }
  }, [canManageTargetAddresses])

  // Admins receive those of all initiatives.
  return addresses.filter((item) => item.initiativeId === initiativeId)
}
