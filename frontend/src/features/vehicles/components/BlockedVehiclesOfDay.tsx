import { Ban } from 'lucide-react'
import { ui } from '../../../design/ui'
import type { BlockOfDay } from '../blockedPeriods'

/** Which vehicles are not available on a day, above its rides. */
export function BlockedVehiclesOfDay({ blocks, className = '' }: { blocks: BlockOfDay[]; className?: string }) {
  if (blocks.length === 0) return null

  return (
    <section aria-label="Gesperrte Fahrzeuge" className={`flex items-start gap-2 rounded-2xl border px-4 py-3 text-sm ${ui.attention} ${className}`}>
      <Ban className="mt-0.5 h-4 w-4 shrink-0" aria-hidden="true" />
      <ul className="min-w-0 space-y-1">
        {blocks.map((block) => (
          <li key={block.id} className="break-words">
            <span className="font-semibold">{block.vehicle.bezeichnung} ({block.vehicle.kennzeichen}) gesperrt:</span>{' '}
            {block.time}{block.reason ? `, ${block.reason}` : ''}
          </li>
        ))}
      </ul>
    </section>
  )
}
