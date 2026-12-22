import { useEffect, useId, useRef, useState } from "react";
import { ChevronDown, ChevronUp } from "lucide-react";

import { ui } from "../../../design/ui";
import { getFahrtVerlauf } from "../../../services/fahrtApi";
import type { CalendarRide, RideHistoryEntry } from "../../../types/DashboardRide";
import { normalizeErrorMessage } from "../hooks/useDashboardRideActions";
import { describeWhenAndWho } from "../utils/rideHistory";
import { RideHistoryList } from "./RideHistoryList";

type RideHistoryViewProps = {
  // Not there yet while they are loading.
  entries: RideHistoryEntry[] | null;
  error: string | null;
  onRetry: () => void;
};

export function RideHistoryView({ entries, error, onRetry }: RideHistoryViewProps) {
  if (error) {
    return (
      <div role="alert">
        <p className="font-medium text-rose-700">{error}</p>
        <button type="button" onClick={onRetry} className={`mt-2 ${ui.secondaryButton}`}>
          Noch einmal versuchen
        </button>
      </div>
    );
  }

  if (!entries) {
    return <p role="status">Verlauf wird geladen …</p>;
  }

  return (
    <>
      {entries.length > 0 ? <RideHistoryList entries={entries} /> : <p>Keine Einträge vorhanden.</p>}
      {/* Without its beginning, somebody would look for the older changes. */}
      {entries.some((entry) => entry.art === "Angelegt") ? null : (
        <p className="mt-3">Ältere Einträge werden nach Ablauf der Aufbewahrungsfrist gelöscht.</p>
      )}
    </>
  );
}

function RideHistory({ rideId }: { rideId: number }) {
  const [entries, setEntries] = useState<RideHistoryEntry[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [attempt, setAttempt] = useState(0);
  const historyRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    let isCurrent = true;
    getFahrtVerlauf(rideId).then(
      (loaded) => {
        if (isCurrent) setEntries(loaded);
      },
      (reason: unknown) => {
        if (isCurrent) setError(normalizeErrorMessage(reason));
      },
    );
    return () => {
      isCurrent = false;
    };
  }, [rideId, attempt]);

  function retry() {
    // The button goes away while loading, and the focus would leave the dialog with it.
    historyRef.current?.focus();
    setError(null);
    setAttempt((current) => current + 1);
  }

  return (
    <div
      ref={historyRef}
      tabIndex={-1}
      className="mt-3 rounded-xl border border-slate-200 bg-slate-50 p-3 text-sm text-slate-700 outline-none"
    >
      <RideHistoryView entries={entries} error={error} onRetry={retry} />
    </div>
  );
}

// Who changed the ride last, and on request everything that was changed (F13). Only for planning.
export function RideLastChange({ ride }: { ride: CalendarRide }) {
  const [isOpen, setIsOpen] = useState(false);
  const historyId = useId();
  const Chevron = isOpen ? ChevronUp : ChevronDown;

  return (
    <div className="mt-2">
      {ride.changedAt ? (
        <p className="break-words text-sm text-slate-600">
          Zuletzt geändert {describeWhenAndWho(ride.changedAt, ride.changedByName)}
        </p>
      ) : null}
      <button
        type="button"
        onClick={() => setIsOpen(!isOpen)}
        aria-expanded={isOpen}
        aria-controls={isOpen ? historyId : undefined}
        aria-label={`${isOpen ? "Verlauf ausblenden" : "Verlauf anzeigen"}: ${ride.title}`}
        className="mt-2 inline-flex min-h-11 items-center gap-2 rounded-xl border border-slate-300 bg-white px-3 py-2 text-sm font-semibold text-slate-700 transition hover:bg-slate-50"
      >
        <Chevron className="h-4 w-4" aria-hidden="true" />
        {isOpen ? "Verlauf ausblenden" : "Verlauf anzeigen"}
      </button>
      {/* After a change it is loaded again, and until then the old one is not shown. */}
      <div id={historyId}>{isOpen ? <RideHistory key={ride.version} rideId={ride.id} /> : null}</div>
    </div>
  );
}
