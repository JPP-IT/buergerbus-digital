import { AlertTriangle } from "lucide-react";

import { formatGermanDate } from "../../utils/rideSeries";

import type { RideOverlapWarning } from "../../hooks/useRideDialogState";

type RideOverlapNoticeProps = {
  warning: Pick<RideOverlapWarning, "message" | "overlaps">;
  isSaving: boolean;
  onConfirm: () => void;
  confirmLabel?: string;
  // What has not happened yet and how to go on.
  hint?: string;
  // The form of a ride needs none: there the ride is changed, or the form is closed.
  onCancel?: () => void;
};

// Overlaps are a hint, not a refusal (F09): the planner checks them and saves anyway, or changes the ride. A driver
// who takes a ride gets the same notice in the day (F18).
// Only the list scrolls, so that the button stays in sight also with many overlaps and on a phone held
// sideways, where a fifth of the screen height is all the list may take. Upright on a phone the buttons of the
// form are stacked below the notice, so there the list takes a little less.
export function RideOverlapNotice({
  warning,
  isSaving,
  onConfirm,
  confirmLabel = "Trotzdem speichern",
  hint = "Bitte prüfen. Gespeichert wird erst, wenn die Überschneidung bestätigt oder die Fahrt geändert wird.",
  onCancel,
}: RideOverlapNoticeProps) {
  return (
    <div
      role="alert"
      className="mb-3 rounded-2xl border border-amber-300 bg-amber-50 px-4 py-3 text-sm text-amber-900 [@media(max-height:480px)]:mb-2 [@media(max-height:480px)]:py-2"
    >
      <p className="flex items-center gap-2 font-semibold">
        <AlertTriangle className="h-4 w-4 shrink-0" aria-hidden="true" />
        <span className="min-w-0 hyphens-auto break-words">Mögliche Überschneidung: {warning.message}</span>
      </p>
      <ul className="mt-2 max-h-[min(12rem,15dvh)] list-disc space-y-1 overflow-y-auto pl-5 sm:max-h-[min(12rem,20dvh)]">
        {warning.overlaps.map((overlap, index) => (
          <li key={`${overlap.termin ?? ""}-${overlap.fahrtId}-${overlap.art}-${index}`}>
            {overlap.termin ? `Termin am ${formatGermanDate(overlap.termin)}: ` : ""}
            {overlap.hinweis}
          </li>
        ))}
      </ul>
      {/* With large letters the buttons move below the text instead of squeezing it. */}
      <div className="mt-3 flex flex-col gap-2 sm:flex-row sm:flex-wrap sm:items-center [@media(max-height:480px)]:mt-2">
        <p className="min-w-0 break-words text-xs text-amber-800 sm:flex-1 sm:basis-48">{hint}</p>
        <div className="flex flex-col gap-2 sm:ml-auto sm:flex-row">
          {onCancel ? (
            <button
              type="button"
              onClick={onCancel}
              aria-disabled={isSaving || undefined}
              className="min-h-11 rounded-2xl border border-amber-300 bg-white px-4 py-2 text-sm font-semibold text-amber-900 transition hover:bg-amber-100 aria-disabled:opacity-60"
            >
              Abbrechen
            </button>
          ) : null}
          <button
            type="button"
            onClick={onConfirm}
            aria-disabled={isSaving || undefined}
            className="min-h-11 rounded-2xl bg-amber-700 px-4 py-2 text-sm font-semibold text-white transition hover:bg-amber-800 aria-disabled:opacity-60"
          >
            {confirmLabel}
          </button>
        </div>
      </div>
    </div>
  );
}
