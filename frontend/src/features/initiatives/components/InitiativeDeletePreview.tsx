import type { Initiative } from '../../../types/Initiative'
import type { InitiativeDeletePreview as InitiativeDeletePreviewType } from '../../../types/Initiative'
import { isDefaultInitiative } from '../utils'
import { countOf } from '../../../utils/count'

type InitiativeDeletePreviewProps = {
  initiative: Initiative
  deletePreview: InitiativeDeletePreviewType | null
  isDeletePreviewLoading: boolean
}

const affectedData = [
  ['users', 'Benutzer-Zuordnung', 'Benutzer-Zuordnungen'],
  ['vehicles', 'Fahrzeug', 'Fahrzeuge'],
  ['maintenanceRecords', 'Wartungseintrag', 'Wartungseinträge'],
  ['damageReports', 'Schadensmeldung', 'Schadensmeldungen'],
  ['blockedPeriods', 'Sperrzeit', 'Sperrzeiten'],
  ['rides', 'Fahrt', 'Fahrten'],
  ['rideSegments', 'Teilstrecke', 'Teilstrecken'],
  ['rentalRequests', 'Mietanfrage', 'Mietanfragen'],
  ['passengers', 'Fahrgast', 'Fahrgäste'],
  ['targetAddresses', 'Zieladresse', 'Zieladressen'],
  ['notices', 'Mitteilung', 'Mitteilungen'],
] as const

export function InitiativeDeletePreview({
  initiative,
  deletePreview,
  isDeletePreviewLoading,
}: InitiativeDeletePreviewProps) {
  if (isDefaultInitiative(initiative) || deletePreview?.canDelete === false) {
    return (
      <div className="break-words rounded-2xl border border-amber-200 bg-amber-50 p-4 text-sm leading-6 text-amber-700">
        {deletePreview?.reason ?? 'Die Standard-Initiative kann nicht gelöscht werden.'}
      </div>
    )
  }

  return (
    <div className="break-words rounded-2xl border border-slate-200 bg-slate-50 p-4 text-sm leading-6 text-slate-700">
      {isDeletePreviewLoading ? (
        <p>Ermittle abhängige Daten ...</p>
      ) : deletePreview ? (
        <div className="space-y-3">
          <p className="font-semibold text-rose-700">
            Diese Initiative wird gelöscht. Alle zugehörigen Fahrten, Fahrzeuge, Fahrgäste und
            weiteren Daten werden entfernt.
          </p>

          <p>
            Admin-Konten bleiben erhalten, werden der Standard-Initiative zugeordnet und müssen sich neu
            anmelden.
          </p>

          <p className="font-semibold text-slate-800">Betroffene Daten laut Vorschau:</p>

          <ul className="list-disc space-y-1 pl-5">
            {affectedData.map(([key, one, many]) => (
              <li key={key} className="break-words">{countOf(deletePreview.affected[key], one, many)}</li>
            ))}
          </ul>

          <p className="pt-1 text-xs leading-5 text-slate-600">
            Diese Aktion kann nicht rückgängig gemacht werden.
          </p>
        </div>
      ) : (
        <div className="space-y-3">
          <p className="font-semibold text-rose-700">
            Diese Initiative wird gelöscht. Alle zugehörigen Daten werden entfernt.
          </p>

          <p>
            Admin-Konten bleiben erhalten, werden der Standard-Initiative zugeordnet und müssen sich neu
            anmelden.
          </p>

          <p className="text-slate-600">Vorschau konnte nicht geladen werden.</p>
        </div>
      )}
    </div>
  )
}
