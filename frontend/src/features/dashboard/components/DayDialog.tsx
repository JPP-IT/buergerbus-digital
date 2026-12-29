import { useEffect, useId, useLayoutEffect, useRef, useState, type Dispatch, type SetStateAction } from "react";
import { CalendarPlus, ChevronDown, ChevronUp, Clock3, Phone, Plus, Undo2, X } from "lucide-react";

import { useDialogAccessibility } from "../../../components/dialogs/useDialogAccessibility";
import { rideStatusMetadata } from "../../../config/rideStatusConfig";
import type { Absence } from "../../../types/Absence";
import type { BlockedPeriod } from "../../../types/BlockedPeriod";
import type { CalendarRide } from "../../../types/DashboardRide";
import type { Fahrzeug } from "../../../types/Fahrzeug";
import { hasBlockedVehicle, type BlockOfDay } from "../../vehicles/blockedPeriods";
import { BlockedVehiclesOfDay } from "../../vehicles/components/BlockedVehiclesOfDay";
import { nameRide } from "../utils/calendarViewUtils";
import { getRideDriver, getRideTimeSummary } from "../utils/rideDisplayUtils";
import {
  formatReturnTrip,
  formatRideClockTime,
  formatTimeLabels,
  getPassengerTimeLabels,
  getReturnTripSummary,
  getRideTimeLabels,
  hasReturnTrips,
  RIDE_TIME_LABELS,
} from "../utils/rideTimeLabels";
import { canToggleDriverAssignmentForRide, describeSelfAssignment, isDriverOfRide, isRideAssignedToDriver } from "../utils/driverAssignmentUtils";
import { findAbsencesForRide, type NamedAbsence } from "../utils/driverAbsences";
import { getPassengerPhones } from "../utils/passengerPhones";
import { toTelHref } from "../utils/phoneLink";
import { RideOverlapError, type WriteOptions } from "../../../services/fahrtApi";
import { normalizeErrorMessage } from "../hooks/useDashboardRideActions";
import { AbsencesOfDay } from "./CalendarAbsences";
import type { RefusedAction } from "./CalendarNotice";
import { AbsencesNotLoaded, DriverAbsenceNotice } from "./DriverAbsenceNotice";
import { RideOccupancyOverview } from "./RideOccupancyOverview";
import { RidePlanBadges } from "./RidePlanBadges";
import { RideLastChange } from "./RideLastChange";
import { RideOverlapNotice } from "./ride-dialog/RideOverlapNotice";
import { describeCheckedPassengers } from "../utils/rideHistory";
import { countOf } from "../../../utils/count";
import type { DeleteScope } from "../hooks/useDashboardRideActions";
type DayRole = "dispo" | "fahrer";

const statusMetadata = rideStatusMetadata;

// Abfahrt and end, as "Abfahrt 09:00 Uhr · Ende ca. 10:00 Uhr, geplant".
function getRideTimesText(ride: CalendarRide) {
  if (ride.type === "rental") return getRideTimeSummary(ride);
  return formatTimeLabels(getRideTimeLabels(ride)) || getRideTimeSummary(ride);
}

function PassengerPhoneList({ passenger }: { passenger: CalendarRide["passengers"][number] }) {
  const phones = getPassengerPhones(passenger);
  if (phones.length === 0) {
    return <div className="mt-1 text-lg font-medium text-slate-800">-</div>;
  }

  return (
    <ul className="mt-1 space-y-1">
      {phones.map(({ label, number }) => {
        const href = toTelHref(number);
        return (
          <li key={label} className="min-w-0">
            {phones.length > 1 ? <span className="text-sm text-slate-600">{label}: </span> : null}
            {href ? (
              // On phones the number opens the dialler directly.
              <a
                href={href}
                className="inline-flex min-h-11 max-w-full items-center break-all text-lg font-medium text-[#0053a0] underline underline-offset-4 hover:text-[#003d73]"
              >
                {number}
              </a>
            ) : (
              <span className="break-all text-lg font-medium text-slate-800">{number}</span>
            )}
          </li>
        );
      })}
    </ul>
  );
}

// A driver sees passengers only on the own rides; other rides only say so.
function getDriverDetailsToggleLabel(ride: CalendarRide, isOpen: boolean) {
  const subject = ride.isOverview ? "Details" : "Fahrgäste";
  return `${subject} ${isOpen ? "ausblenden" : "anzeigen"}`;
}

// The bus of the ride, as in the legend of the calendar: "Bürgerbus 1 (XX-BB 101)".
function VehicleName({ vehicle }: { vehicle: Fahrzeug | undefined }) {
  if (!vehicle) return null;

  return (
    <>
      <span className="text-slate-300">•</span>
      <span className="break-words">
        {vehicle.bezeichnung} ({vehicle.kennzeichen})
      </span>
    </>
  );
}

// Saves the ride as a file for the own calendar (F11). A draft has no fixed date yet, and a ride that somebody else
// drives, in the calendar of a driver, would look like an own one.
function CalendarFileButton({ ride, isBusy, onExport }: { ride: CalendarRide; isBusy: boolean; onExport: (ride: CalendarRide) => void }) {
  if (ride.status === "saved" || ride.isOverview) return null;

  return (
    <button
      type="button"
      onClick={() => onExport(ride)}
      aria-disabled={isBusy || undefined}
      aria-label={`In den Kalender: ${ride.title}`}
      className="inline-flex min-h-11 shrink-0 items-center justify-center gap-2 rounded-xl border border-slate-300 bg-white px-3 py-2 text-sm font-semibold text-slate-700 transition hover:bg-slate-50 aria-disabled:opacity-60"
    >
      <CalendarPlus className="h-5 w-5" aria-hidden="true" />
      In den Kalender
    </button>
  );
}

function ReturnTripBadge({ ride }: { ride: CalendarRide }) {
  if (ride.isOverview || !hasReturnTrips(ride)) return null;

  return (
    <span className="inline-flex items-center gap-1 rounded-xl bg-amber-100 px-3 py-1 text-sm font-semibold text-amber-900">
      <Undo2 className="h-4 w-4" aria-hidden="true" />
      Mit Rückfahrt
    </span>
  );
}

function ReturnTripDetails({ passenger, departureTime }: { passenger: CalendarRide["passengers"][number]; departureTime: string }) {
  const returnTrip = getReturnTripSummary(passenger, departureTime);
  if (!returnTrip) return null;

  return (
    <div className="mt-3 rounded-xl border border-amber-200 bg-amber-50 px-3 py-2 text-amber-950">
      <div className="inline-flex items-center gap-1 text-xs font-semibold uppercase tracking-[0.2em] text-amber-800">
        <Undo2 className="h-3.5 w-3.5" aria-hidden="true" />
        Rückfahrt
      </div>
      <div className="mt-1 break-words text-base font-medium">
        {returnTrip.from || "-"} → {returnTrip.to || "-"}
      </div>
      {returnTrip.times.length > 0 ? (
        <div className="mt-1 text-sm">{formatTimeLabels(returnTrip.times)}</div>
      ) : null}
    </div>
  );
}

function RideDispatchDetails({ ride, part = "all" }: { ride: CalendarRide; part?: "all" | "aids" | "seats" }) {
  if (ride.isOverview) return null;

  const passengersWithAids = ride.passengers.filter((passenger) => passenger.hilfsmittel?.trim());

  return (
    <>
      {part !== "aids" && ride.occupancy ? <RideOccupancyOverview occupancy={ride.occupancy} /> : null}
      {part !== "seats" && passengersWithAids.length > 0 ? (
        <div className="mt-3 rounded-xl border border-amber-300 bg-amber-50 px-3 py-2 text-sm text-amber-950">
          <h4 className="font-semibold">Hilfsmittel</h4>
          <ul className="mt-1 space-y-1">
            {passengersWithAids.map((passenger) => (
              <li key={passenger.id} className="break-words">
                <span className="font-semibold">{passenger.name || "Fahrgast"}:</span> {passenger.hilfsmittel}
              </li>
            ))}
          </ul>
        </div>
      ) : null}
    </>
  );
}

type DayDialogProps = {
  dialogHeading: string;

  selectedDayRides: CalendarRide[];
  // Said instead of the number of rides while they are on their way or when they could not be loaded.
  ridesNotice?: string | null;
  // The ride the day was opened for: it comes into view.
  initialRideId?: number | null;
  hasDriverDayView: boolean;
  dayRole: DayRole;
  setDayRole: Dispatch<SetStateAction<DayRole>>;
  isFahrer: boolean;

  isRideCrudRestricted: boolean;
  ridePendingDelete: CalendarRide | null;
  expandedRideIds: number[];
  collapsedDriverRideIds: number[];
  ownDriverId: number | null;
  // To tell the driver which bus the ride takes.
  fahrzeugListe: Fahrzeug[];
  // To mark the rides whose driver is absent. A driver gets only the own ones.
  absences: Absence[];
  // Who is absent on this day, with or without a ride.
  absencesOfDay: NamedAbsence[];
  hasAbsenceError: boolean;
  // When a vehicle is not available, and which ones on this day (F19).
  blockedPeriods: BlockedPeriod[];
  dayBlocks: BlockOfDay[];

  closeDayDialog: () => void;
  openRideDialogForSelection: () => void;
  openEditRideDialog: (ride: CalendarRide) => void | Promise<void>;
  requestDeleteRide: (ride: CalendarRide) => Promise<void>;
  cancelDeleteRide: () => void;
  confirmDeleteRide: (scope?: DeleteScope) => Promise<string | null>;
  exportRide: (ride: CalendarRide) => Promise<void>;

  toggleRideExpanded: (rideId: number) => void;
  toggleDriverRideCollapsed: (rideId: number) => void;
  toggleDriverSelfAssignment: (ride: CalendarRide, options?: WriteOptions) => void | Promise<void>;
  // An action was refused after the day had been closed, so it can no longer say so itself.
  // "isDone" tells whether the ride meanwhile is as the person wanted it.
  onRefusedAfterClosing: (action: RefusedAction, ride: CalendarRide, message: string, isDone?: (current: CalendarRide) => boolean) => void;
  canToggleDriverAssignment: (ride: CalendarRide) => boolean;
  // The initiative does not let its drivers take rides or give them back (F18).
  isAssignedByDisposition: boolean;
  canManagePassengerChecks: (ride: CalendarRide) => boolean;
  togglePassengerCompleted: (
    ride: CalendarRide,
    passengerId: number,
    checked: boolean,
  ) => void | Promise<void>;
};

export function DayDialog({
  dialogHeading,
  selectedDayRides,
  ridesNotice = null,
  initialRideId = null,
  hasDriverDayView,
  dayRole,
  setDayRole,
  isFahrer,
  isRideCrudRestricted,
  ridePendingDelete,
  expandedRideIds,
  collapsedDriverRideIds,
  ownDriverId,
  fahrzeugListe,
  absences,
  absencesOfDay,
  hasAbsenceError,
  blockedPeriods,
  dayBlocks,
  closeDayDialog,
  openRideDialogForSelection,
  openEditRideDialog,
  requestDeleteRide,
  cancelDeleteRide,
  confirmDeleteRide,
  exportRide,
  toggleRideExpanded,
  toggleDriverRideCollapsed,
  toggleDriverSelfAssignment,
  onRefusedAfterClosing,
  canToggleDriverAssignment,
  isAssignedByDisposition,
  canManagePassengerChecks,
  togglePassengerCompleted,
}: DayDialogProps) {
  const isOpen = useRef(false);
  useEffect(() => {
    isOpen.current = true;
    return () => {
      isOpen.current = false;
    };
  }, []);
  const [actionError, setActionError] = useState<string | null>(null);
  const [actionNotice, setActionNotice] = useState<string | null>(null);
  // The driver is planned elsewhere or absent when this ride takes place, and is asked before taking it (F18). The
  // ride is kept as it was then: once it has changed, the server refuses the answer.
  const [overlapQuestion, setOverlapQuestion] = useState<{ ride: CalendarRide; error: RideOverlapError } | null>(null);
  // "Anmelden" waits for the server: a second tap would otherwise take the next open ride, which moves into the
  // place of the first one. The ref stops the tap before the button is rendered as disabled. Buttons that wait
  // are only marked with aria-disabled, so that the focus stays on them and Escape still reaches the dialog.
  const [isRideActionRunning, setIsRideActionRunning] = useState(false);
  const rideActionRuns = useRef(false);
  // A tick waits for the server too, but only that one: quick taps on the next passengers go through.
  const [pendingChecks, setPendingChecks] = useState<number[]>([]);
  const pendingCheckIds = useRef(new Set<number>());
  // "Bearbeiten" and "Löschen" load the ride first: the day stays open until it is there.
  const [loadingRide, setLoadingRide] = useState<{ id: number; action: "edit" | "delete" } | null>(null);
  // Only the newest load of a ride says when its button is done.
  const rideLoads = useRef(0);
  const headingId = useId();
  // While a deletion runs, a second click would ask for a ride that is already gone. The ref stops a double
  // click before the buttons are rendered as disabled.
  const [isDeleting, setIsDeleting] = useState(false);
  const deletionRuns = useRef(false);
  // Escape first leaves the question whether to delete a ride, then the day.
  const { dialogRef, handleKeyDown } = useDialogAccessibility<HTMLElement>(
    ridePendingDelete ? cancelDeletion : closeDayDialog,
  );
  // The question whether to delete takes the focus, and gives it back when it is gone: a focus on a removed
  // button would leave the dialog, and Escape would no longer reach it.
  const cancelDeletionRef = useRef<HTMLButtonElement>(null);
  const focusBeforeDeletion = useRef<HTMLElement | null>(null);
  useEffect(() => {
    if (ridePendingDelete) {
      cancelDeletionRef.current?.focus();
      return;
    }

    const target = focusBeforeDeletion.current;
    focusBeforeDeletion.current = null;
    if (target) {
      (target.isConnected ? target : dialogRef.current)?.focus();
    }
  }, [ridePendingDelete, dialogRef]);
  // The same when an action has taken its ride, and with it the pressed button, out of the day, when the question about
  // an overlap is answered, and when the disposition assigns the rides by now. At once, or an Escape right after it
  // would go nowhere.
  useLayoutEffect(() => {
    if ((actionError || actionNotice || !overlapQuestion || isAssignedByDisposition) && document.activeElement === document.body) {
      dialogRef.current?.focus();
    }
  }, [actionError, actionNotice, overlapQuestion, isAssignedByDisposition, dialogRef]);
  const overlapQuestionRef = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (overlapQuestion) {
      overlapQuestionRef.current?.scrollIntoView({ block: "start" });
    }
  }, [overlapQuestion]);

  // Only when the day opens. Later the person decides what to look at.
  const initialRideRef = useRef<HTMLElement>(null);
  useEffect(() => {
    initialRideRef.current?.scrollIntoView({ block: "start" });
  }, []);

  async function runAction(action: () => void | Promise<void>) {
    setActionError(null);
    setActionNotice(null);
    try {
      await action();
    } catch (error) {
      setActionError(normalizeErrorMessage(error));
    }
  }

  // The question about an overlap stays until the action is through, so that its buttons keep the focus meanwhile.
  async function runRideAction(ride: CalendarRide, action: () => void | Promise<void>, notice: string, wantsToDrive?: boolean) {
    if (rideActionRuns.current) {
      return;
    }

    rideActionRuns.current = true;
    setIsRideActionRunning(true);
    setActionError(null);
    setActionNotice(null);
    try {
      await action();
      setOverlapQuestion(null);
      setActionNotice(notice);
    } catch (error) {
      const isOverlap = error instanceof RideOverlapError;
      if (!isOpen.current) {
        const message = normalizeErrorMessage(error);
        onRefusedAfterClosing(
          wantsToDrive === undefined ? `file ${ride.id}` : `drive ${ride.id}`,
          ride,
          isOverlap ? `Du bist noch nicht angemeldet: ${nameRide(ride)}. ${message}` : `${nameRide(ride)}: ${message}`,
          (current) => isDriverOfRide(current, ownDriverId) === wantsToDrive,
        );
        return;
      }

      setOverlapQuestion(isOverlap ? { ride, error } : null);
      setActionError(isOverlap ? null : normalizeErrorMessage(error));
    } finally {
      rideActionRuns.current = false;
      setIsRideActionRunning(false);
    }
  }

  const saveCalendarFile = (ride: CalendarRide) => void runRideAction(
    ride,
    () => exportRide(ride),
    "Die Kalenderdatei ist heruntergeladen. Öffne sie, um den Termin in deinen Kalender zu übernehmen.",
  );

  const changeSelfAssignment = (ride: CalendarRide, options?: WriteOptions) => {
    const wantsToDrive = !isRideAssignedToDriver(ride, ownDriverId);
    void runRideAction(ride, () => toggleDriverSelfAssignment(ride, options), describeSelfAssignment(ride, wantsToDrive), wantsToDrive);
  };

  async function toggleCheck(ride: CalendarRide, passengerId: number, checked: boolean) {
    if (pendingCheckIds.current.has(passengerId)) {
      return;
    }

    pendingCheckIds.current.add(passengerId);
    setPendingChecks([...pendingCheckIds.current]);
    try {
      await runAction(async () => {
        try {
          await togglePassengerCompleted(ride, passengerId, checked);
        } catch (error) {
          if (isOpen.current) {
            throw error;
          }

          const index = ride.passengers.findIndex(({ id }) => id === passengerId);
          onRefusedAfterClosing(
            `check ${passengerId}`,
            ride,
            `${nameRide(ride)}, Haken bei ${ride.passengers[index]?.name || `Fahrgast ${index + 1}`}: ${normalizeErrorMessage(error)}`,
            (current) => current.passengers.some(({ id, istAbgehakt }) => id === passengerId && Boolean(istAbgehakt) === checked),
          );
        }
      });
    } finally {
      pendingCheckIds.current.delete(passengerId);
      setPendingChecks([...pendingCheckIds.current]);
    }
  }

  async function loadRide(ride: CalendarRide, action: "edit" | "delete", open: (ride: CalendarRide) => void | Promise<void>) {
    const load = ++rideLoads.current;
    setOverlapQuestion(null);
    setLoadingRide({ id: ride.id, action });
    try {
      await runAction(() => open(ride));
    } finally {
      if (load === rideLoads.current) setLoadingRide(null);
    }
  }

  async function editRide(ride: CalendarRide) {
    if (loadingRide === null) {
      await loadRide(ride, "edit", openEditRideDialog);
    }
  }

  async function deleteRide(scope: DeleteScope) {
    if (deletionRuns.current) {
      return;
    }

    deletionRuns.current = true;
    setIsDeleting(true);
    try {
      await runAction(async () => {
        const notice = await confirmDeleteRide(scope);
        if (notice) setActionNotice(notice);
      });
    } finally {
      deletionRuns.current = false;
      setIsDeleting(false);
    }
  }

  // The ride that "Bearbeiten" is loading is dropped, so its button no longer waits.
  async function askToDelete(ride: CalendarRide) {
    if (loadingRide?.action === "delete") {
      return;
    }

    const focused = document.activeElement;
    focusBeforeDeletion.current =
      focused instanceof HTMLElement && dialogRef.current?.contains(focused) ? focused : dialogRef.current;
    await loadRide(ride, "delete", requestDeleteRide);
  }

  const isLoadingRide = (ride: CalendarRide, action: "edit" | "delete") =>
    loadingRide?.id === ride.id && loadingRide.action === action;

  function cancelDeletion() {
    if (deletionRuns.current) {
      return;
    }

    setActionError(null);
    cancelDeleteRide();
  }

  // A ride that is over has been driven.

  const checkedPassengers = ridePendingDelete && describeCheckedPassengers(ridePendingDelete.passengers);

  return (
    <div
      className="fixed inset-0 z-40 flex items-center justify-center bg-slate-900/50 p-2 backdrop-blur-sm sm:p-4"
      onClick={closeDayDialog}
    >
      <section
        ref={dialogRef}
        role="dialog"
        aria-modal="true"
        aria-labelledby={headingId}
        tabIndex={-1}
        onKeyDown={handleKeyDown}
        // With large letters or on a small screen the header leaves too little room for the rides: then the whole
        // day scrolls, header and all. Otherwise only the rides do.
        className="relative flex h-[calc(100dvh-1rem)] w-full max-w-4xl flex-col overflow-y-auto overflow-x-hidden rounded-3xl bg-white shadow-[0_35px_80px_rgba(15,23,42,0.4)] outline-none sm:h-auto sm:max-h-[calc(100dvh-2rem)]"
        onClick={(event) => event.stopPropagation()}
      >
        {/* A phone held sideways leaves under 400 px: a smaller header leaves room for the rides. */}
        <header className="shrink-0 bg-[#0053a0] px-4 py-4 text-white sm:px-8 sm:py-5 [@media(max-height:480px)]:py-2">
          <div className="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between sm:gap-4">
            <div className="flex min-w-0 items-start justify-between gap-3 sm:flex-1">
              <div className="min-w-0">
                <h2 id={headingId} className="break-words text-2xl font-semibold tracking-tight leading-tight sm:text-4xl [@media(max-height:480px)]:text-2xl">
                  {dialogHeading}
                </h2>
                <p className="mt-1 text-sm text-white/80 sm:text-base" aria-live="polite">
                  {ridesNotice ?? countOf(selectedDayRides.length, "Fahrt", "Fahrten")}
                </p>
              </div>

              <button
                type="button"
                onClick={closeDayDialog}
                className="inline-flex h-11 w-11 shrink-0 items-center justify-center rounded-xl text-white transition hover:bg-white/10"
                aria-label="Dialog schließen"
              >
                <X className="h-6 w-6" aria-hidden="true" />
              </button>
            </div>

            <div className="flex w-full min-w-0 flex-col gap-3 sm:w-auto sm:flex-row sm:items-center sm:gap-4">
              {!hasDriverDayView ? (
                <div className="inline-flex w-full rounded-2xl bg-white/20 p-1 sm:w-auto">
                  <button
                    type="button"
                    className="min-h-11 w-full rounded-xl bg-white px-4 py-2 text-sm font-semibold text-slate-700 sm:w-auto"
                    disabled
                  >
                    Übersicht
                  </button>
                </div>
              ) : isFahrer ? (
                <div className="inline-flex w-full rounded-2xl bg-white/20 p-1 sm:w-auto">
                  <button
                    type="button"
                    className="min-h-11 w-full rounded-xl bg-white px-4 py-2 text-sm font-semibold text-slate-700 sm:w-auto"
                    disabled
                  >
                    Fahrer
                  </button>
                </div>
              ) : (
                <div className="inline-flex w-full flex-wrap gap-2 rounded-2xl bg-white/20 p-1 sm:w-auto sm:gap-0">
                  <button
                    type="button"
                    onClick={() => setDayRole("dispo")}
                    className={`min-h-11 flex-1 rounded-xl px-4 py-2 text-sm font-semibold transition sm:flex-none ${
                      dayRole === "dispo"
                        ? "bg-white text-slate-700"
                        : "text-white hover:bg-black/10"
                    }`}
                  >
                    Dispo
                  </button>
                  <button
                    type="button"
                    onClick={() => setDayRole("fahrer")}
                    className={`min-h-11 flex-1 rounded-xl px-4 py-2 text-sm font-semibold transition sm:flex-none ${
                      dayRole === "fahrer"
                        ? "bg-white text-slate-700"
                        : "text-white hover:bg-black/10"
                    }`}
                  >
                    Fahrer
                  </button>
                </div>
              )}
            </div>
          </div>
        </header>

        {actionError ? (
          <div
            role="alert"
            className="shrink-0 border-b border-rose-200 bg-rose-50 px-4 py-3 text-sm font-medium text-rose-700 sm:px-8"
          >
            {actionError}
          </div>
        ) : null}

        {overlapQuestion ? (
          <div ref={overlapQuestionRef} className="shrink-0 px-4 pt-3 sm:px-8">
            <RideOverlapNotice
              warning={overlapQuestion.error}
              isSaving={isRideActionRunning}
              hint={`Du bist noch nicht angemeldet: ${overlapQuestion.ride.title}.`}
              confirmLabel="Trotzdem anmelden"
              onConfirm={() => changeSelfAssignment(overlapQuestion.ride, { confirmOverlaps: true })}
              onCancel={() => {
                if (!rideActionRuns.current) setOverlapQuestion(null);
              }}
            />
          </div>
        ) : null}

        <div role="status" className="shrink-0">
          {actionNotice ? (
            <div className="flex items-center justify-between gap-3 border-b border-emerald-200 bg-emerald-50 px-4 py-1 text-sm font-medium text-emerald-800 sm:px-8">
              <span className="min-w-0 break-words">{actionNotice}</span>
              <button
                type="button"
                onClick={() => setActionNotice(null)}
                className="inline-flex h-11 w-11 shrink-0 items-center justify-center rounded-xl transition hover:bg-emerald-100"
                aria-label="Hinweis schließen"
              >
                <X className="h-5 w-5" aria-hidden="true" />
              </button>
            </div>
          ) : null}
        </div>

        <div
          className={`relative flex-1 overflow-y-auto overflow-x-hidden px-4 sm:px-8 ${overlapQuestion
            ? "min-h-0 sm:flex-[0_9999_460px]"
            : "min-h-40 py-4 sm:flex-[0_1_460px] sm:py-5 [@media(max-height:480px)]:py-3"}`}
        >
          <BlockedVehiclesOfDay blocks={dayBlocks} className="mb-3" />
          {selectedDayRides.length === 0 ? (
            <div className={`flex flex-col ${dayBlocks.length > 0 ? "" : "h-full"}`}>
              <AbsencesOfDay absences={absencesOfDay} className="shrink-0" />
              <div className={`flex flex-1 items-center justify-center text-center text-slate-400 ${dayBlocks.length > 0 ? "min-h-40" : ""}`}>
                <p className="text-2xl font-medium text-slate-400 sm:text-4xl">
                  {ridesNotice ?? "Keine Fahrten an diesem Tag"}
                </p>
              </div>
            </div>
          ) : (
            <div className="space-y-3">
              {hasAbsenceError && !isFahrer ? (
                <AbsencesNotLoaded>Fahrten mit abwesendem Fahrer sind deshalb nicht gekennzeichnet.</AbsencesNotLoaded>
              ) : null}
              <AbsencesOfDay absences={absencesOfDay} />
              {dayRole === "fahrer" && isAssignedByDisposition
                && selectedDayRides.some((ride) => canToggleDriverAssignmentForRide(ride, ownDriverId)) ? (
                <p role="status" className="rounded-2xl border border-slate-200 bg-slate-50 px-4 py-3 text-sm text-slate-700">
                  Die Fahrten teilt in deiner Initiative die Disposition ein. Bitte wende dich an sie, wenn du eine Fahrt übernehmen oder abgeben möchtest.
                </p>
              ) : null}
              {selectedDayRides.map((ride) => (
                <article
                  key={ride.id}
                  ref={ride.id === initialRideId ? initialRideRef : undefined}
                  className="min-w-0 scroll-mt-4 overflow-hidden rounded-2xl border border-slate-200 bg-white p-4 narrow:p-3"
                >
                  {dayRole === "fahrer" && ride.type !== "rental" ? (
                    <>
                      {/* Title above the actions up to tablet width: side by side the title would be squeezed. */}
                      <div className="flex flex-col gap-3 lg:flex-row lg:items-start lg:justify-between">
                        <div className="min-w-0 flex-1">
                          <h3 className="break-words text-2xl font-semibold tracking-tight text-slate-800 sm:text-3xl">
                            {ride.title}
                          </h3>
                          <p className="mt-1 flex flex-wrap gap-x-2 gap-y-1 text-sm leading-6 text-slate-500 sm:text-lg">
                            <span className="break-words">
                              {getRideTimesText(ride)}
                            </span>
                            <span className="text-slate-300">•</span>
                            <span className="break-words">
                              {countOf(ride.passengerCount ?? ride.passengers.length, "Fahrgast", "Fahrgäste")}
                            </span>
                            <VehicleName vehicle={fahrzeugListe.find((vehicle) => vehicle.id === ride.fahrzeugId)} />
                            {ride.hasDriver ? (
                              <>
                                <span className="text-slate-300">•</span>
                                <span className="break-all">
                                  {ride.driverName || "Fahrer eingetragen"}
                                </span>
                              </>
                            ) : null}
                            {ride.hasInactiveDriver ? (
                              <>
                                <span className="text-slate-300">•</span>
                                <span className="font-semibold text-amber-800">Fahrer nicht mehr aktiv</span>
                              </>
                            ) : null}
                            {ride.createdByName ? (
                              <>
                                <span className="text-slate-300">•</span>
                                <span className="break-all">
                                  Erstellt von {ride.createdByName}
                                </span>
                              </>
                            ) : null}
                          </p>
                        </div>

                        <div className="flex min-w-0 flex-col gap-2 sm:flex-row sm:flex-wrap sm:items-center lg:max-w-[55%] lg:justify-end">
                          <ReturnTripBadge ride={ride} />
                          <RidePlanBadges ride={ride} isVehicleBlocked={hasBlockedVehicle(blockedPeriods, ride)} />
                          <span
                            className={`inline-flex max-w-full items-center rounded-xl px-3 py-1 text-center text-sm font-semibold leading-tight text-white break-words ${statusMetadata[ride.status].color}`}
                          >
                            {statusMetadata[ride.status].label}
                          </span>
                          {canToggleDriverAssignment(ride) ? (
                            <button
                              type="button"
                              aria-disabled={isRideActionRunning || undefined}
                              onClick={() => changeSelfAssignment(ride)}
                              className={`min-h-11 rounded-xl px-3 py-2 text-sm font-semibold transition aria-disabled:opacity-60 ${
                                isRideAssignedToDriver(ride, ownDriverId)
                                  ? "bg-rose-50 text-rose-700 hover:bg-rose-100"
                                  : "bg-[#0053a0] text-white hover:brightness-105"
                              }`}
                            >
                              {isRideAssignedToDriver(ride, ownDriverId)
                                ? "Abmelden"
                                : "Anmelden"}
                            </button>
                          ) : null}
                          <CalendarFileButton ride={ride} isBusy={isRideActionRunning} onExport={saveCalendarFile} />
                          {/* Despite the name, collapsedDriverRideIds holds the rides shown open. */}
                          <button
                            type="button"
                            onClick={(event) => {
                              const button = event.currentTarget;
                              const opens = !collapsedDriverRideIds.includes(ride.id);
                              toggleDriverRideCollapsed(ride.id);
                              if (opens) requestAnimationFrame(() => button.scrollIntoView({ block: "start" }));
                            }}
                            aria-expanded={collapsedDriverRideIds.includes(ride.id)}
                            aria-label={`${getDriverDetailsToggleLabel(ride, collapsedDriverRideIds.includes(ride.id))}: ${ride.title}`}
                            className="inline-flex min-h-11 shrink-0 items-center justify-center gap-2 rounded-xl border border-slate-300 bg-white px-3 py-2 text-sm font-semibold text-slate-700 transition hover:bg-slate-50"
                          >
                            {collapsedDriverRideIds.includes(ride.id) ? (
                              <ChevronUp
                                className="h-5 w-5"
                                aria-hidden="true"
                              />
                            ) : (
                              <ChevronDown
                                className="h-5 w-5"
                                aria-hidden="true"
                              />
                            )}
                            {getDriverDetailsToggleLabel(ride, collapsedDriverRideIds.includes(ride.id))}
                          </button>
                        </div>
                      </div>

                      <DriverAbsenceNotice
                        absences={findAbsencesForRide(absences, ride)}
                        driverName={ride.driverName}
                        isOwn={isFahrer}
                        className="mt-3"
                      />
                      <RideDispatchDetails ride={ride} part="aids" />
                      {!collapsedDriverRideIds.includes(
                        ride.id,
                      ) ? null : ride.isOverview ? (
                        <p className="mt-4 border-t border-slate-200 pt-3 text-base leading-7 text-slate-500">
                          Fahrgäste und Bemerkungen siehst du nur bei deinen
                          eigenen Fahrten.
                        </p>
                      ) : (
                        <div className="mt-4 space-y-3 border-t border-slate-200 pt-3">
                          {ride.remarks?.trim() ? (
                            <div className="rounded-2xl border border-slate-200 bg-slate-50 px-4 py-3">
                              <div className="text-xs font-semibold uppercase tracking-[0.18em] text-slate-500 narrow:tracking-normal">
                                Bemerkungen
                              </div>
                              <div className="mt-2 break-words whitespace-pre-line text-base leading-7 text-slate-700">
                                {ride.remarks}
                              </div>
                            </div>
                          ) : null}
                          {ride.passengers.length > 0 ? (
                            <ul className="space-y-3" aria-label={`Fahrgäste: ${ride.title}`}>
                            {ride.passengers.map((passenger, passengerIndex) => {
                              const canEditChecks =
                                canManagePassengerChecks(ride);
                              const furtherTimes = getPassengerTimeLabels(
                                passenger,
                                ride.time,
                              ).filter(
                                (entry) =>
                                  entry.label !== RIDE_TIME_LABELS.pickup,
                              );

                              return (
                                <li
                                  key={passenger.id}
                                  className={`min-w-0 rounded-2xl border border-slate-200 bg-white p-3 transition narrow:p-2 ${passenger.istAbgehakt ? "opacity-70" : ""}`}
                                >
                                  <div className="flex flex-wrap items-start justify-between gap-2">
                                    <label className="inline-flex min-h-11 min-w-0 items-center gap-3 text-lg font-semibold text-slate-800 narrow:gap-2 sm:text-2xl">
                                      <input
                                        type="checkbox"
                                        checked={Boolean(passenger.istAbgehakt)}
                                        disabled={!canEditChecks}
                                        aria-disabled={pendingChecks.includes(passenger.id) || undefined}
                                        onChange={(event) =>
                                          void toggleCheck(ride, passenger.id, event.target.checked)
                                        }
                                        className={`h-6 w-6 shrink-0 rounded-md border-slate-300 aria-disabled:opacity-40 ${canEditChecks ? "" : "cursor-not-allowed opacity-50"}`}
                                      />
                                      <span
                                        className={`min-w-0 break-words ${
                                          passenger.istAbgehakt
                                            ? "line-through text-slate-400"
                                            : ""
                                        }`}
                                      >
                                        {passenger.name ||
                                          `Fahrgast ${passengerIndex + 1}`}
                                      </span>
                                    </label>
                                    <span className="inline-flex items-center gap-1 rounded-xl bg-[#0053a0]/12 px-3 py-1 text-sm font-semibold text-[#0053a0]">
                                      <Clock3
                                        className="h-4 w-4"
                                        aria-hidden="true"
                                      />
                                      {RIDE_TIME_LABELS.pickup}{" "}
                                      {formatRideClockTime(passenger.time, ride.time, passenger.followingDay?.time) || "-"}
                                    </span>
                                  </div>
                                  {passenger.hatBegleitperson || furtherTimes.length > 0 ? (
                                    <p className="mt-2 text-sm text-slate-700">
                                      {formatTimeLabels(furtherTimes)}
                                      {furtherTimes.length > 0 && passenger.hatBegleitperson ? " · " : null}
                                      {passenger.hatBegleitperson ? "Mit Begleitperson" : null}
                                    </p>
                                  ) : null}

                                  <div className="mt-3 grid grid-cols-1 gap-2 md:grid-cols-3">
                                    <div className="min-w-0 rounded-xl bg-slate-50 px-3 py-2 narrow:px-2">
                                      <div className="text-xs font-semibold uppercase tracking-[0.16em] text-slate-500">
                                        Abholort
                                      </div>
                                      <div className="mt-1 break-words text-lg font-medium text-slate-800">
                                        {passenger.pickupAddress || "-"}
                                      </div>
                                    </div>
                                    <div className="min-w-0 rounded-xl bg-slate-50 px-3 py-2 narrow:px-2">
                                      <div className="text-xs font-semibold uppercase tracking-[0.16em] text-slate-500">
                                        Ziel
                                      </div>
                                      <div className="mt-1 break-words text-lg font-medium text-slate-800">
                                        {passenger.destinationAddress || "-"}
                                      </div>
                                    </div>
                                    <div className="min-w-0 rounded-xl bg-slate-50 px-3 py-2 narrow:px-2">
                                      <div className="inline-flex items-center gap-1 text-xs font-semibold uppercase tracking-[0.16em] text-slate-500">
                                        <Phone
                                          className="h-3.5 w-3.5"
                                          aria-hidden="true"
                                        />
                                        Telefon
                                      </div>
                                      <PassengerPhoneList passenger={passenger} />
                                    </div>
                                  </div>
                                  {passenger.hinweise?.trim() ? (
                                    <div className="mt-2 rounded-xl border border-amber-300 bg-amber-50 px-3 py-2 text-amber-950">
                                      <div className="text-xs font-semibold uppercase tracking-[0.16em]">
                                        Hinweise
                                      </div>
                                      <p className="mt-1 whitespace-pre-line break-words">
                                        {passenger.hinweise}
                                      </p>
                                    </div>
                                  ) : null}
                                  <ReturnTripDetails
                                    passenger={passenger}
                                    departureTime={ride.time}
                                  />
                                </li>
                              );
                            })}
                            </ul>
                          ) : (
                            <p className="text-sm text-slate-500">
                              Keine Fahrgäste hinterlegt.
                            </p>
                          )}
                        </div>
                      )}
                      <RideDispatchDetails ride={ride} part="seats" />
                      {!isRideCrudRestricted ? <RideLastChange ride={ride} /> : null}
                    </>
                  ) : (
                    <>
                      <div className="flex flex-col gap-3 sm:flex-row sm:flex-wrap sm:items-start">
                        <div className="min-w-0 flex-1 sm:min-w-64">
                          <h3 className="break-words text-2xl font-semibold text-slate-800">
                            {ride.title}
                          </h3>
                          <p className="mt-1 break-words text-sm text-slate-500 sm:text-base">
                            {getRideTimesText(ride)}
                          </p>
                        </div>
                        <ReturnTripBadge ride={ride} />
                        <RidePlanBadges ride={ride} isVehicleBlocked={hasBlockedVehicle(blockedPeriods, ride)} />
                        <span
                          className={`inline-flex max-w-full items-center rounded-xl px-3 py-1 text-center text-sm font-semibold leading-tight text-white break-words ${statusMetadata[ride.status].color}`}
                        >
                          {statusMetadata[ride.status].label}
                        </span>
                      </div>

                      <DriverAbsenceNotice
                        absences={findAbsencesForRide(absences, ride)}
                        driverName={ride.driverName}
                        isOwn={isFahrer}
                        className="mt-3"
                      />
                      <div className="mt-3 grid grid-cols-1 gap-2 text-sm text-slate-600 sm:grid-cols-2">
                        <div className="min-w-0 break-words">
                          <span className="font-semibold text-slate-700">
                            Fahrtart:
                          </span>{" "}
                          {ride.type === "theme"
                            ? "Themenfahrt"
                            : ride.type === "rental"
                              ? "Vermietung"
                              : "Standardfahrt"}
                        </div>
                        {ride.type !== "rental" ? (
                          <>
                            <div className="min-w-0 break-words">
                              <span className="font-semibold text-slate-700">
                                Fahrgäste:
                              </span>{" "}
                              {ride.passengerCount}
                            </div>
                            <div className="min-w-0 break-words">
                              <span className="font-semibold text-slate-700">
                                Fahrer:
                              </span>{" "}
                              {ride.hasInactiveDriver ? (
                                <span className="font-semibold text-amber-800">{getRideDriver(ride)}</span>
                              ) : (
                                ride.driverName || (ride.hasDriver ? "Fahrer eingetragen" : "-")
                              )}
                            </div>
                            {getRideTimeLabels(ride).map((entry) => (
                              <div key={entry.label} className="min-w-0 break-words">
                                <span className="font-semibold text-slate-700">
                                  {entry.label}:
                                </span>{" "}
                                {entry.value}
                              </div>
                            ))}
                          </>
                        ) : null}
                        {!ride.isOverview ? (
                          <>
                            <div className="min-w-0 break-words">
                              <span className="font-semibold text-slate-700">
                                Erstellt von:
                              </span>{" "}
                              {ride.createdByName || "-"}
                            </div>
                            {!isRideCrudRestricted ? (
                              <div className="sm:col-span-2">
                                <RideLastChange ride={ride} />
                              </div>
                            ) : null}
                            <div className="sm:col-span-2">
                              <div className="min-w-0 rounded-2xl border border-slate-200 bg-slate-50 px-4 py-3">
                                <div className="text-xs font-semibold uppercase tracking-[0.18em] text-slate-500 narrow:tracking-normal">
                                  Bemerkungen
                                </div>
                                <div className="mt-2 break-words whitespace-pre-line text-base leading-7 text-slate-700">
                                  {ride.remarks || "-"}
                                </div>
                              </div>
                            </div>
                          </>
                        ) : null}
                      </div>

                      {ride.type !== "rental" ? (
                        <RideDispatchDetails ride={ride} />
                      ) : null}
                      {ride.type !== "rental" ? (
                        <div className="mt-3 border-t border-slate-200 pt-3">
                          <button
                            type="button"
                            onClick={() => toggleRideExpanded(ride.id)}
                            className="inline-flex min-h-11 items-center gap-2 rounded-xl border border-slate-300 bg-white px-3 py-2 text-sm font-semibold text-slate-700 transition hover:bg-slate-50"
                          >
                            {expandedRideIds.includes(ride.id) ? (
                              <ChevronUp
                                className="h-4 w-4"
                                aria-hidden="true"
                              />
                            ) : (
                              <ChevronDown
                                className="h-4 w-4"
                                aria-hidden="true"
                              />
                            )}
                            {expandedRideIds.includes(ride.id)
                              ? "Gäste ausblenden"
                              : "Alle Gäste anzeigen"}
                          </button>

                          {expandedRideIds.includes(ride.id) ? (
                            <div className="mt-3 rounded-xl border border-slate-200 bg-slate-50 p-3">
                              <h4 className="text-sm font-semibold text-slate-700">
                                Fahrgäste
                              </h4>
                              {ride.passengers.length > 0 ? (
                                <ul className="mt-2 space-y-2">
                                  {ride.passengers.map(
                                    (passenger, passengerIndex) => (
                                      <li
                                        key={passenger.id}
                                        className="min-w-0 rounded-lg border border-slate-200 bg-white p-2 text-sm text-slate-700"
                                      >
                                        <div className="break-words font-semibold text-slate-800">
                                          {passenger.name ||
                                            `Fahrgast ${passengerIndex + 1}`}
                                        </div>
                                        <div className="mt-1 flex flex-col gap-1 text-xs text-slate-500 sm:flex-row sm:flex-wrap sm:items-center sm:gap-x-2 sm:gap-y-1">
                                          <span className="break-words">
                                            {getPassengerPhones(passenger)
                                              .map(({ label, number }) => `${label}: ${number}`)
                                              .join(" · ") || "Telefon: -"}
                                          </span>
                                          <span className="hidden text-slate-300 sm:inline">
                                            |
                                          </span>
                                          <span className="break-words">
                                            Abholort:{" "}
                                            {passenger.pickupAddress || "-"}
                                          </span>
                                          <span className="hidden text-slate-300 sm:inline">
                                            |
                                          </span>
                                          <span className="break-words">
                                            Ziel:{" "}
                                            {passenger.destinationAddress ||
                                              "-"}
                                          </span>
                                          <span className="hidden text-slate-300 sm:inline">
                                            |
                                          </span>
                                          <span className="break-words">
                                            {formatTimeLabels(getPassengerTimeLabels(passenger, ride.time)) || `${RIDE_TIME_LABELS.pickup}: -`}
                                          </span>
                                          {passenger.hasReturnTrip ? (
                                            <span className="break-words font-semibold text-amber-800">
                                              Rückfahrt: {formatReturnTrip(passenger, ride.time)}
                                            </span>
                                          ) : null}
                                          {passenger.hatBegleitperson ? (
                                            <span className="break-words font-semibold">Mit Begleitperson</span>
                                          ) : null}
                                        </div>
                                        {passenger.hinweise?.trim() ? (
                                          <p className="mt-1 whitespace-pre-line break-words text-xs text-amber-900">
                                            Hinweise: {passenger.hinweise}
                                          </p>
                                        ) : null}
                                      </li>
                                    ),
                                  )}
                                </ul>
                              ) : (
                                <p className="mt-2 text-sm text-slate-500">
                                  Keine Fahrgäste hinterlegt.
                                </p>
                              )}
                            </div>
                          ) : null}
                        </div>
                      ) : null}

                      {!(isFahrer && ride.type === "rental") ? (
                        <div className="mt-3 flex flex-wrap justify-end gap-2 border-t border-slate-200 pt-3">
                          <CalendarFileButton ride={ride} isBusy={isRideActionRunning} onExport={saveCalendarFile} />
                          <button
                            type="button"
                            onClick={() => void askToDelete(ride)}
                            aria-disabled={loadingRide?.action === "delete" || undefined}
                            aria-busy={isLoadingRide(ride, "delete") || undefined}
                            className="min-h-11 rounded-xl border border-rose-200 bg-rose-50 px-4 py-2 text-sm font-semibold text-rose-700 transition hover:bg-rose-100 aria-disabled:opacity-60"
                          >
                            {isLoadingRide(ride, "delete") ? "Lädt …" : "Löschen"}
                          </button>
                          <button
                            type="button"
                            onClick={() => void editRide(ride)}
                            aria-disabled={loadingRide !== null || undefined}
                            aria-busy={isLoadingRide(ride, "edit") || undefined}
                            className="min-h-11 rounded-xl bg-[#0053a0] px-4 py-2 text-sm font-semibold text-white transition hover:brightness-105 aria-disabled:opacity-60"
                          >
                            {isLoadingRide(ride, "edit") ? "Lädt …" : "Bearbeiten"}
                          </button>
                        </div>
                      ) : null}
                    </>
                  )}
                </article>
              ))}
            </div>
          )}

          {!isRideCrudRestricted ? (
            <button
              type="button"
              onClick={openRideDialogForSelection}
              className="sticky bottom-[calc(1rem+env(safe-area-inset-bottom))] mr-1 ml-auto mt-4 inline-flex h-16 w-16 items-center justify-center rounded-full bg-[#0053a0] text-white shadow-[0_14px_30px_rgba(0,83,160,0.45)] transition hover:brightness-110 sm:bottom-4 sm:mr-0"
              aria-label="Neue Fahrt erstellen"
            >
              <Plus className="h-7 w-7" aria-hidden="true" />
            </button>
          ) : null}
        </div>

        {ridePendingDelete ? (
          // Fixed, because the day may be scrolled.
          <div className="fixed inset-0 z-10 flex items-center justify-center bg-slate-900/45 p-2 backdrop-blur-[2px] sm:p-4">
            <section className="max-h-[calc(100dvh-1rem)] w-full max-w-md scroll-pt-28 overflow-y-auto rounded-2xl border border-slate-200 bg-white p-5 pb-[calc(env(safe-area-inset-bottom)+12px)] shadow-2xl sm:max-h-[calc(100dvh-2rem)] sm:scroll-pt-16 sm:pb-5">
              {/* Stays above the buttons when large letters make all of this higher than the screen. */}
              <h3 className="sticky -top-5 -mx-5 -mt-5 bg-white px-5 pt-5 pb-2 text-xl font-semibold text-slate-800">
                Fahrt wirklich löschen?
              </h3>
              <p className="text-sm text-slate-600">
                Die Fahrt{" "}
                <span className="font-semibold text-slate-800">
                  {ridePendingDelete.title}
                </span>{" "}
                wird dauerhaft aus dem Kalender entfernt.
              </p>
              {checkedPassengers ? (
                <p className="mt-2 rounded-xl border border-amber-300 bg-amber-50 px-3 py-2 text-sm font-medium text-amber-950">
                  {checkedPassengers}
                </p>
              ) : null}
              {ridePendingDelete.series ? (
                <p className="mt-2 text-sm text-slate-600">
                  Sie gehört zu einer Serie. Mit den folgenden Terminen oder der ganzen Serie bleiben
                  abgeschlossene Termine und Termine mit abgehakten Fahrgästen erhalten, mit der ganzen
                  Serie auch vergangene Termine.
                </p>
              ) : null}
              {actionError ? (
                <p role="alert" className="mt-3 rounded-xl border border-rose-200 bg-rose-50 px-3 py-2 text-sm font-medium text-rose-700">
                  {actionError}
                </p>
              ) : null}

              <div className="mt-5 flex flex-col-reverse gap-2 sm:flex-row sm:flex-wrap sm:justify-end">
                <button
                  ref={cancelDeletionRef}
                  type="button"
                  onClick={cancelDeletion}
                  aria-disabled={isDeleting || undefined}
                  className="min-h-11 rounded-xl border border-slate-300 bg-white px-3 py-2 text-sm font-semibold text-slate-600 transition hover:bg-slate-50 aria-disabled:opacity-60"
                >
                  Abbrechen
                </button>
                {(ridePendingDelete.series
                  ? ([["single", "Nur diesen Termin"], ["following", "Diesen und alle folgenden"], ["all", "Ganze Serie"]] as Array<[DeleteScope, string]>)
                  : ([["single", "Endgültig löschen"]] as Array<[DeleteScope, string]>)
                ).map(([scope, label]) => (
                  <button
                    key={scope}
                    type="button"
                    onClick={() => deleteRide(scope)}
                    disabled={isRideCrudRestricted}
                    aria-disabled={isDeleting || undefined}
                    className="min-h-11 rounded-xl border border-rose-200 bg-rose-600 px-3 py-2 text-sm font-semibold text-white transition hover:bg-rose-700 aria-disabled:opacity-60"
                  >
                    {label}
                  </button>
                ))}
              </div>
            </section>
          </div>
        ) : null}
      </section>
    </div>
  );
}
