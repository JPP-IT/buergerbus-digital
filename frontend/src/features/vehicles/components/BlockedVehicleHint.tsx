import { Ban } from 'lucide-react'
import { ui } from '../../../design/ui'
import type { BlockedPeriod } from '../../../types/BlockedPeriod'
import { findBlocks, formatBlockedPeriod, type Period } from '../blockedPeriods'

type BlockedVehicleHintProps = { blocks: BlockedPeriod[]; vehicleId: number | null; period: Period | null }

/** Below the selection of a vehicle: when and why the selected one is not available. It can be planned anyway. */
export function BlockedVehicleHint({ blocks, vehicleId, period }: BlockedVehicleHintProps) {
  const found = findBlocks(blocks, vehicleId, period)
  if (found.length === 0) return null

  return (
    <div role="status" className={`mt-2 flex items-start gap-2 rounded-xl border px-4 py-3 text-sm ${ui.attention}`}>
      <Ban className="mt-0.5 h-4 w-4 shrink-0" aria-hidden="true" />
      <div className="min-w-0 break-words">
        <p className="font-semibold">Das Fahrzeug ist gesperrt:</p>
        <ul>
          {found.map((block) => (
            <li key={block.id}>{formatBlockedPeriod(block)}{block.grund ? ` (${block.grund})` : ''}</li>
          ))}
        </ul>
      </div>
    </div>
  )
}
