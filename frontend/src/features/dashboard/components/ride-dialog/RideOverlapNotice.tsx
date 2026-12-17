import { AlertTriangle } from "lucide-react";

import { formatGermanDate } from "../../utils/rideSeries";

import type { RideOverlapWarning } from "../../hooks/useRideDialogState";

type RideOverlapNoticeProps = {
  warning: RideOverlapWarning;
  isSaving: boolean;
  onConfirm: () => void;
};

// Overlaps are a hint, not a refusal (F09): the planner checks them and saves anyway, or changes the ride.
// Only the list scrolls, so that the button stays in sight also with many overlaps and on a phone held
// sideways, where a fifth of the screen height is all the list may take. Upright on a phone the buttons of the
// form are stacked below the notice, so there the list takes a little less.
export function RideOverlapNotice({ warning, isSaving, onConfirm }: RideOverlapNoticeProps) {
  return (
    <div
      role="alert"
      className="mb-3 rounded-2xl border border-amber-300 bg-amber-50 px-4 py-3 text-sm text-amber-900 [@media(max-height:480px)]:mb-2 [@media(max-height:480px)]:py-2"
    >
      <p className="inline-flex items-center gap-2 font-semibold">
        <AlertTriangle className="h-4 w-4" aria-hidden="true" />
        Mögliche Überschneidung: {warning.message}
      </p>
      <ul className="mt-2 max-h-[min(12rem,15dvh)] list-disc space-y-1 overflow-y-auto pl-5 sm:max-h-[min(12rem,20dvh)]">
        {warning.overlaps.map((overlap, index) => (
          <li key={`${overlap.termin ?? ""}-${overlap.fahrtId}-${overlap.art}-${index}`}>
            {overlap.termin ? `Termin am ${formatGermanDate(overlap.termin)}: ` : ""}
            {overlap.hinweis}
          </li>
        ))}
      </ul>
      <div className="mt-3 flex flex-col gap-2 sm:flex-row sm:items-center sm:justify-between [@media(max-height:480px)]:mt-2">
        <p className="text-xs text-amber-800">
          Bitte prüfen. Gespeichert wird erst, wenn die Überschneidung bestätigt oder die Fahrt geändert wird.
        </p>
        <button
          type="button"
          onClick={onConfirm}
          aria-disabled={isSaving || undefined}
          className="min-h-11 shrink-0 rounded-2xl bg-amber-600 px-4 py-2 text-sm font-semibold text-white transition hover:bg-amber-700 aria-disabled:opacity-60"
        >
          Trotzdem speichern
        </button>
      </div>
    </div>
  );
}
