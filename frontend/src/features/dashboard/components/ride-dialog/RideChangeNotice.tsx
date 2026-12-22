import { useEffect, useRef } from "react";
import { AlertTriangle, CheckCircle2 } from "lucide-react";

import type { RideChangeNotice as Notice } from "../../hooks/useRideDialogState";
import { RIDE_DELETED_MESSAGE } from "../../utils/rideHistory";
import { ui } from "../../../../design/ui";
import { RideHistoryList } from "../RideHistoryList";

type ReloadedNotice = Extract<Notice, { kind: "reloaded" }>;

type RideChangeNoticeProps = {
  notice: Exclude<Notice, ReloadedNotice>;
  isBusy: boolean;
  isLoading: boolean;
  onLoadCurrent: () => void;
};

type RideReloadedNoticeProps = {
  notice: ReloadedNotice;
  isLoading: boolean;
  // Saving changes the following dates of the series too.
  followingDates: boolean;
};

const noticeClass = "rounded-2xl border border-amber-300 bg-amber-50 px-4 py-3 text-sm text-amber-900 outline-none";

function describeReloaded({ hasOwnChanges, removedPassengers }: ReloadedNotice, followingDates: boolean) {
  if (hasOwnChanges) {
    return "Der aktuelle Stand ist geladen. Deine Eingaben sind noch da. Bitte prüfe alles und speichere noch einmal.";
  }
  if (followingDates) {
    return "Der aktuelle Stand ist geladen. Für dich gibt es an diesem Termin nichts mehr zu speichern. Bitte sieh auch bei den folgenden Terminen nach.";
  }
  return removedPassengers.length > 0
    ? "Der aktuelle Stand ist geladen. Für dich gibt es hier nichts mehr zu speichern."
    : "Der aktuelle Stand ist geladen. Deine Änderungen sind schon gespeichert. Du kannst das Fenster schließen.";
}

// Somebody else changed the ride while it was open in the form (F13). Nothing is overwritten: the planner loads the
// current state, keeps the own entries and saves again. So there is only this one button.
export function RideChangeNotice({ notice, isBusy, isLoading, onLoadCurrent }: RideChangeNoticeProps) {
  const noticeRef = useRef<HTMLDivElement>(null);
  // The pressed button is gone with the notice before. Without focus the keyboard would leave the dialog.
  useEffect(() => {
    if (document.activeElement === document.body) {
      noticeRef.current?.focus();
    }
  }, [notice.kind]);

  return (
    <div
      ref={noticeRef}
      role="alert"
      tabIndex={-1}
      className={`${noticeClass} mb-3 [@media(max-height:480px)]:mb-2 [@media(max-height:480px)]:py-2`}
    >
      <p className="flex items-start gap-2 font-semibold">
        <AlertTriangle className="mt-1 h-4 w-4 shrink-0" aria-hidden="true" />
        <span className="min-w-0">{notice.kind === "conflict" ? notice.message : RIDE_DELETED_MESSAGE}</span>
      </p>

      {notice.kind === "conflict" ? (
        <>
          {/* As in RideOverlapNotice only the list scrolls, so that the button stays in sight. The keyboard can
              scroll it too. */}
          {notice.changes.length > 0 ? (
            <div
              role="group"
              aria-label="Änderungen"
              tabIndex={0}
              className="mt-2 max-h-[min(12rem,15dvh)] overflow-y-auto sm:max-h-[min(12rem,20dvh)]"
            >
              <RideHistoryList entries={notice.changes} />
            </div>
          ) : null}
          {notice.error ? <p className="mt-2 font-semibold">{notice.error}</p> : null}
          <div className="mt-3 flex flex-col gap-2 sm:flex-row sm:items-center sm:justify-between [@media(max-height:480px)]:mt-2">
            <p>Deine Eingaben bleiben erhalten.</p>
            <button
              type="button"
              onClick={onLoadCurrent}
              aria-disabled={isBusy || undefined}
              aria-busy={isLoading || undefined}
              className={`${ui.primaryButton} shrink-0 aria-disabled:opacity-60`}
            >
              {isLoading ? "Lädt …" : "Aktuellen Stand laden"}
            </button>
          </div>
        </>
      ) : null}
    </div>
  );
}

// Above the entries, which the planner checks next. It is longer than the notice before, and scrolls with the form:
// below the form it would leave no room for the form on a small phone.
export function RideReloadedNotice({ notice, isLoading, followingDates }: RideReloadedNoticeProps) {
  const noticeRef = useRef<HTMLDivElement>(null);
  // The form can only take the focus again once loading is over.
  useEffect(() => {
    if (!isLoading) {
      noticeRef.current?.focus();
    }
  }, [isLoading]);

  const { hasOwnChanges, changedByBoth, removedPassengers, addedTwice } = notice;
  // What was changed, without the request to check it, which stands above already.
  const message = notice.message?.replace(/ Bitte prüfe .*$/, "");
  const alreadyThere = followingDates && hasOwnChanges ? notice.alreadyThere : [];

  return (
    <div ref={noticeRef} role="alert" tabIndex={-1} className={`${noticeClass} mb-5`}>
      <p className="flex items-start gap-2 font-semibold">
        <CheckCircle2 className="mt-1 h-4 w-4 shrink-0" aria-hidden="true" />
        <span className="min-w-0">{describeReloaded(notice, followingDates)}</span>
      </p>

      {message ? <p className="mt-2">{message}</p> : null}
      {followingDates && hasOwnChanges ? (
        <p className="mt-2">
          Geladen ist nur dieser Termin. Was du geändert hast, gilt beim Speichern auch für die folgenden Termine.{" "}
          {message ? "Was dort geändert wurde, siehst du im Kalender." : "Ob dort jemand etwas geändert hat, siehst du nur im Kalender."}
        </p>
      ) : null}

      {changedByBoth.length > 0 ? (
        <>
          <p className="mt-2">Hier hat auch jemand anderes etwas geändert. Im Formular steht deine Eingabe, gespeichert ist zurzeit:</p>
          <ul className="mt-1 list-disc space-y-1 pl-5">
            {changedByBoth.map((change) => <li key={change} className="break-words">{change}</li>)}
          </ul>
        </>
      ) : null}
      {removedPassengers.length > 0 ? (
        <p className="mt-2 break-words">
          Inzwischen nicht mehr in der Fahrt, deine Änderungen dazu sind weg: {removedPassengers.join(", ")}
        </p>
      ) : null}
      {addedTwice.length > 0 ? (
        <p className="mt-2 break-words">
          Steht jetzt zweimal in der Fahrt: {addedTwice.join(", ")}. Bitte entferne einen Eintrag, wenn es dieselbe Person ist.
        </p>
      ) : null}
      {alreadyThere.length > 0 ? (
        <p className="mt-2 break-words">
          Steht an diesem Termin schon so und wird deshalb nicht auf die folgenden Termine übertragen: {alreadyThere.join(", ")}.
          Bitte ändere es dort einzeln.
        </p>
      ) : null}
    </div>
  );
}
