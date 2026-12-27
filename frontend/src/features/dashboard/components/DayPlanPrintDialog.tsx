import { useEffect, useId, useState } from "react";
import { Printer, X } from "lucide-react";

import { useDialogAccessibility } from "../../../components/dialogs/useDialogAccessibility";
import { ui } from "../../../design/ui";
import type { BlockedPeriod } from "../../../types/BlockedPeriod";
import type { CalendarRide } from "../../../types/DashboardRide";
import type { Fahrzeug } from "../../../types/Fahrzeug";
import { formatDialogHeading } from "../utils/calendarViewUtils";
import { buildDayPlan, countDrafts, describeDayPlan, getPrintChoices, withoutPersonalData } from "../utils/dayPlan";
import { DayPlanSheet } from "./DayPlanSheet";

type DayPlanPrintDialogProps = {
  day: Date;
  // All rides of the day this role may see, whatever the filter of the calendar shows.
  dayRides: CalendarRide[];
  vehicles: Fahrzeug[];
  blockedPeriods: BlockedPeriod[];
  isPlanner: boolean;
  initiativeName: string;
  loadedAt: Date | null;
  reloadRides: () => Promise<void>;
  reloadBlockedPeriods: () => Promise<void>;
  onClose: () => void;
};

/** Asks which rides and which data are needed on paper, so that nobody carries around more than that (F10). */
export function DayPlanPrintDialog({
  day,
  dayRides,
  vehicles,
  blockedPeriods,
  isPlanner,
  initiativeName,
  loadedAt,
  reloadRides,
  reloadBlockedPeriods,
  onClose,
}: DayPlanPrintDialogProps) {
  const titleId = useId();
  const contentId = useId();
  const { dialogRef, handleKeyDown } = useDialogAccessibility<HTMLElement>(onClose);
  const [selected, setSelected] = useState<string | null>(null);
  const [isAnonymous, setIsAnonymous] = useState(false);
  // The calendar may have been open for hours: what goes on paper is loaded once more.
  const [reload, setReload] = useState<{ hasOldRides: boolean; hasOldBlocks: boolean } | null>(null);

  useEffect(() => {
    let isActive = true;
    void Promise.allSettled([reloadRides(), reloadBlockedPeriods()]).then(([rides, blocks]) => {
      if (isActive) setReload({ hasOldRides: rides.status === "rejected", hasOldBlocks: blocks.status === "rejected" });
    });
    return () => {
      isActive = false;
    };
  }, [reloadBlockedPeriods, reloadRides]);

  const choices = getPrintChoices(dayRides, isPlanner);
  // Somebody else may have taken the last ride of a choice while the dialog was open.
  const choice = choices.find((item) => item.value === selected) ?? choices[0];
  const fullPlan = buildDayPlan(choice.rides, vehicles, blockedPeriods, day);
  // For a driver the rides of others have no personal data anyway.
  const canLeaveOut = fullPlan.some((ride) => !ride.isOverview);
  const plan = isAnonymous ? fullPlan.map(withoutPersonalData) : fullPlan;
  const isWaiting = reload === null;

  return (
    <>
      <div className="fixed inset-0 z-40 flex items-center justify-center bg-slate-900/50 p-2 backdrop-blur-sm sm:p-4">
        <section
          ref={dialogRef}
          role="dialog"
          aria-modal="true"
          aria-labelledby={titleId}
          tabIndex={-1}
          onKeyDown={handleKeyDown}
          className="flex max-h-[calc(100dvh-1rem)] w-full max-w-lg flex-col overflow-hidden rounded-2xl bg-white shadow-xl sm:max-h-[calc(100dvh-2rem)] low-screen-long:block low-screen-long:overflow-y-auto"
        >
          <div className="flex shrink-0 items-center justify-between gap-3 border-b border-slate-200 px-4 py-3 sm:px-6">
            <h2 id={titleId} className="min-w-0 break-words text-xl font-bold text-slate-800">
              Tagesplan drucken
            </h2>
            <button
              type="button"
              onClick={onClose}
              className="inline-flex h-11 w-11 shrink-0 items-center justify-center rounded-xl text-slate-500 transition hover:bg-slate-100"
              aria-label="Dialog schließen"
            >
              <X className="h-5 w-5" aria-hidden="true" />
            </button>
          </div>

          <div className="min-h-0 flex-1 space-y-4 overflow-y-auto px-4 py-4 text-sm text-slate-700 sm:px-6">
            <p className="font-semibold text-slate-800">{formatDialogHeading(day)}</p>
            <fieldset className="min-w-0">
              <legend className={ui.label}>Fahrten</legend>
              {choices.map((item) => (
                <label key={item.value} className="flex min-h-11 items-center gap-3">
                  <input
                    type="radio"
                    name="print-rides"
                    checked={item === choice}
                    onChange={() => setSelected(item.value)}
                    className="h-5 w-5 shrink-0 accent-[#0053a0]"
                  />
                  <span className="min-w-0 break-words">
                    {item.label} ({item.rides.length})
                  </span>
                </label>
              ))}
            </fieldset>
            <fieldset disabled={!canLeaveOut} className="min-w-0">
              <legend className={ui.label}>Inhalt</legend>
              {[
                { anonymous: false, label: "Mit Fahrgastdaten", hint: "Namen, Adressen, Telefonnummern und Hinweise, zum Fahren." },
                { anonymous: true, label: "Ohne personenbezogene Daten", hint: "Zeiten, Fahrtart, Fahrzeug und Zahl der Fahrgäste, etwa zum Aushängen." },
              ].map(({ anonymous, label, hint }) => (
                <label key={label} className="flex min-h-11 items-start gap-3 py-2">
                  <input
                    type="radio"
                    name="print-content"
                    checked={(isAnonymous || !canLeaveOut) === anonymous}
                    onChange={() => setIsAnonymous(anonymous)}
                    aria-describedby={`${contentId}-${anonymous}`}
                    className="mt-0.5 h-5 w-5 shrink-0 accent-[#0053a0]"
                  />
                  <span className="min-w-0">
                    <span className="block">{label}</span>
                    <span id={`${contentId}-${anonymous}`} className="block text-xs text-slate-600">
                      {hint}
                    </span>
                  </span>
                </label>
              ))}
            </fieldset>
            <p role="status">{isWaiting ? "Die Fahrten werden aktualisiert …" : describeDayPlan(plan)}</p>
            {reload?.hasOldRides ? (
              <p role="alert" className={`rounded-xl border px-4 py-3 ${ui.attention}`}>
                Die Fahrten konnten nicht aktualisiert werden. Der Druck zeigt den Stand, der oben auf dem Blatt steht.
              </p>
            ) : null}
            {reload?.hasOldBlocks ? (
              <p role="alert" className={`rounded-xl border px-4 py-3 ${ui.attention}`}>
                Die Sperrzeiten konnten nicht aktualisiert werden. Auf dem Blatt kann fehlen, dass ein Fahrzeug gesperrt ist.
              </p>
            ) : null}
          </div>

          <div className="flex shrink-0 flex-col-reverse gap-2 border-t border-slate-200 px-4 py-3 pb-[calc(env(safe-area-inset-bottom)+12px)] sm:flex-row sm:justify-end sm:gap-3 sm:px-6">
            <button type="button" onClick={onClose} className={ui.secondaryButton}>
              Schließen
            </button>
            <button
              type="button"
              onClick={() => window.print()}
              disabled={isWaiting || plan.length === 0}
              className={`${ui.primaryButton} inline-flex items-center justify-center gap-2`}
            >
              <Printer className="h-4 w-4" aria-hidden="true" />
              Drucken
            </button>
          </div>
        </section>
      </div>
      <DayPlanSheet
        day={day}
        initiativeName={initiativeName}
        selection={plan !== fullPlan && choice.isDriver ? "Fahrten eines Fahrers" : choice.label}
        plan={plan}
        loadedAt={loadedAt}
        draftCount={isPlanner && choice.value === "all" ? countDrafts(dayRides) : 0}
      />
    </>
  );
}
