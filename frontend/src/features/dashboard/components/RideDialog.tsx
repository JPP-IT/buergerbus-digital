import { useId, useRef, useState, type Dispatch, type SetStateAction } from "react";
import { X } from "lucide-react";

import type { FollowingDayTarget, RideFormField, RideFormState, RideSeriesChange } from "../types/rideFormTypes";
import type { RideStatus, RideType } from "../../../types/DashboardRide";
import type { BlockedPeriod } from "../../../types/BlockedPeriod";
import type { Fahrgast } from "../../../types/Fahrgast";
import type { Absence } from "../../../types/Absence";
import type { FahrerListItem } from "../../../types/FahrerListItem";
import type { Fahrzeug } from "../../../types/Fahrzeug";
import type { Zieladresse } from "../../../types/Zieladresse";
import type { WriteOptions } from "../../../services/fahrtApi";
import { useAnswerInSight } from "../../../components/dialogs/useAnswerInSight";
import { useDialogAccessibility } from "../../../components/dialogs/useDialogAccessibility";
import type { VehiclesState } from "../hooks/useDashboardData";
import type { RideChangeNotice as RideChange, RideOverlapWarning } from "../hooks/useRideDialogState";

import { RentalRideForm } from "./ride-dialog/RentalRideForm";
import { RideTypeTabs } from "./ride-dialog/RideTypeTabs";
import { ThemeRideForm } from "./ride-dialog/ThemeRideForm";
import { RegularRideForm } from "./ride-dialog/RegularRideForm";
import { RideSeriesSection } from "./ride-dialog/RideSeriesSection";
import { RideOverlapNotice } from "./ride-dialog/RideOverlapNotice";
import { RideChangeNotice, RideReloadedNotice } from "./ride-dialog/RideChangeNotice";

type RideDialogProps = {
  isOpen: boolean;
  isRideCrudRestricted: boolean;
  rideInEditId: number | null;
  dialogHeading: string;

  rideType: RideType;
  setRideType: (rideType: RideType) => void;
  activeRideForm: RideFormState | null;

  rideSaveError: string | null;
  rideOverlapWarning: RideOverlapWarning | null;
  rideChangeNotice: RideChange | null;
  closeRideDialog: () => void;

  visibleFahrzeuge: Fahrzeug[];
  vehiclesState: VehiclesState;
  // To mark the vehicles that are not available.
  blockedPeriods: BlockedPeriod[];
  fahrerListe: FahrerListItem[];
  hasDriverError: boolean;
  absences: Absence[];
  hasAbsenceError: boolean;
  knownGuests: Fahrgast[];
  hasGuestsError: boolean;
  targetAddresses: Zieladresse[];

  rentalName: string;
  setRentalName: Dispatch<SetStateAction<string>>;
  rentalDateFrom: string;
  setRentalDateFrom: (value: string) => void;
  rentalDateTo: string;
  setRentalDateTo: (value: string) => void;
  rentalTimeFrom: string;
  setRentalTimeFrom: Dispatch<SetStateAction<string>>;
  rentalTimeTo: string;
  setRentalTimeTo: Dispatch<SetStateAction<string>>;
  rentalVehicleId: number | null;
  rentalRemarks: string;
  setRentalRemarks: Dispatch<SetStateAction<string>>;

  remarksPlaceholder: string;

  selectedRideVehicle: Fahrzeug | null;
  defaultRideDurationMinutes: number;

  updateRideField: (
    field: RideFormField,
    value: string,
  ) => void;

  updatePassengerField: (
    passengerId: number,
    field: keyof Omit<
      RideFormState["passengers"][number],
      "id" | "sourceGuestId" | "saveAsGuest"
    >,
    value: string | boolean,
  ) => void;

  autofillPassengerFromKnownGuest: (
    passengerId: number,
    selectedGuestId: number,
  ) => void;

  updatePassengerSaveAsGuest: (passengerId: number, value: boolean) => void;
  setFollowingDay: (target: FollowingDayTarget, onFollowingDay: boolean) => void;
  updateRideSeries: (change: RideSeriesChange) => void;

  autofillFahrer: (selectedFahrerId: number) => void;
  autofillFahrzeug: (selectedFahrzeugId: number) => void;

  addPassengerField: () => void;
  removePassengerField: (passengerId: number) => void;
  movePassenger: (passengerId: number, toIndex: number) => void;

  saveRide: (statusOverride?: RideStatus, options?: WriteOptions) => void | Promise<void>;
  loadCurrentState: () => Promise<void>;
};

// Every opening starts anew: an answer that never comes for a form that was closed must not lock the next one.
export function RideDialog(props: RideDialogProps) {
  return props.isOpen ? <OpenRideDialog {...props} /> : null;
}

function OpenRideDialog({
  isOpen,
  isRideCrudRestricted,
  rideInEditId,
  dialogHeading,
  rideType,
  setRideType,
  activeRideForm,
  rideSaveError,
  rideOverlapWarning,
  rideChangeNotice,
  closeRideDialog,
  visibleFahrzeuge,
  vehiclesState,
  blockedPeriods,
  fahrerListe,
  hasDriverError,
  absences,
  hasAbsenceError,
  knownGuests,
  hasGuestsError,
  targetAddresses,
  rentalName,
  setRentalName,
  rentalDateFrom,
  setRentalDateFrom,
  rentalDateTo,
  setRentalDateTo,
  rentalTimeFrom,
  setRentalTimeFrom,
  rentalTimeTo,
  setRentalTimeTo,
  rentalVehicleId,
  rentalRemarks,
  setRentalRemarks,
  remarksPlaceholder,
  selectedRideVehicle,
  defaultRideDurationMinutes,
  updateRideField,
  updatePassengerField,
  autofillPassengerFromKnownGuest,
  updatePassengerSaveAsGuest,
  setFollowingDay,
  updateRideSeries,
  autofillFahrer,
  autofillFahrzeug,
  addPassengerField,
  removePassengerField,
  movePassenger,
  saveRide,
  loadCurrentState,
}: RideDialogProps) {
  const [isSaving, setIsSaving] = useState(false);
  const [isLoadingCurrent, setIsLoadingCurrent] = useState(false);
  // While saving, the buttons are only marked with aria-disabled: the focus stays on them and in the dialog.
  // The ref keeps a second tap from saving twice before the state has been rendered.
  const savingRuns = useRef(false);
  const headingId = useId();
  // The keyboard stays in the form instead of reaching the day behind it. Escape does not close it, because
  // all entries would be gone.
  const { dialogRef, handleKeyDown } = useDialogAccessibility<HTMLElement>(closeRideDialog, isOpen, {
    closeOnEscape: false,
  });
  useAnswerInSight(dialogRef);

  const isRegularRide = rideType !== "rental";
  const isNewSeries = isRegularRide && rideInEditId === null
    && activeRideForm !== null && activeRideForm.series.repeat !== "none";
  const changesFollowingDates = isRegularRide && rideInEditId !== null
    && Boolean(activeRideForm?.loadedRide?.series) && activeRideForm?.seriesScope === "following";

  async function runOnce(action: () => void | Promise<void>) {
    if (savingRuns.current || isRideCrudRestricted) {
      return;
    }

    savingRuns.current = true;
    setIsSaving(true);
    try {
      await action();
    } finally {
      savingRuns.current = false;
      setIsSaving(false);
    }
  }

  const save = (status?: RideStatus, options?: WriteOptions) => runOnce(() => saveRide(status, options));

  const loadCurrent = () => runOnce(async () => {
    setIsLoadingCurrent(true);
    try {
      await loadCurrentState();
    } finally {
      setIsLoadingCurrent(false);
    }
  });

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-slate-900/65 p-2 backdrop-blur-sm sm:p-4">
      <section
        ref={dialogRef}
        role="dialog"
        aria-modal="true"
        aria-labelledby={headingId}
        tabIndex={-1}
        onKeyDown={handleKeyDown}
        className="flex h-[calc(100dvh-1rem)] w-full max-w-4xl flex-col overflow-hidden rounded-[1.75rem] bg-white shadow-[0_40px_100px_rgba(15,23,42,0.45)] outline-none sm:h-auto sm:max-h-[calc(100dvh-2rem)] low-screen-long:block low-screen-long:overflow-y-auto"
        onClick={(event) => event.stopPropagation()}
      >
        {/* On a phone held sideways the header, the form and the footer are lower, so that the buttons and a notice
            about overlaps still fit below the form. */}
        <header className="shrink-0 bg-[#0053a0] px-5 py-4 text-white sm:px-8 sm:py-5 [@media(max-height:480px)]:py-2">
          <div className="flex items-start justify-between gap-4">
            <div className="min-w-0 [@media(max-height:480px)]:flex [@media(max-height:480px)]:flex-wrap [@media(max-height:480px)]:items-baseline [@media(max-height:480px)]:gap-x-3">
              <h2 id={headingId} className="text-2xl font-semibold tracking-tight narrow:text-xl sm:text-4xl [@media(max-height:480px)]:text-2xl">
                {rideInEditId !== null
                  ? "Fahrt bearbeiten"
                  : "Neue Fahrt erstellen"}
              </h2>
              <p className="mt-1 text-sm text-white/80 sm:mt-2 sm:text-base [@media(max-height:480px)]:mt-0 [@media(max-height:480px)]:text-sm">
                {dialogHeading}
              </p>
            </div>

            <button
              type="button"
              onClick={closeRideDialog}
              className="inline-flex h-11 w-11 shrink-0 items-center justify-center rounded-xl text-white transition hover:bg-white/15"
              aria-label="Dialog schließen"
            >
              <X className="h-7 w-7" aria-hidden="true" />
            </button>
          </div>
        </header>

        {/* What is typed while the current state is loading would be lost. */}
        <div inert={isLoadingCurrent} className="min-h-0 flex-1 overflow-y-auto px-5 py-5 sm:px-8 sm:py-6 narrow:px-3 [@media(max-height:480px)]:py-2">
          {rideChangeNotice?.kind === "reloaded" ? (
            <RideReloadedNotice notice={rideChangeNotice} isLoading={isLoadingCurrent} followingDates={changesFollowingDates} />
          ) : null}

          {/* Another type starts with an empty form, apart from the date. Saving that would delete the passengers of the ride. */}
          {rideInEditId === null ? (
            <RideTypeTabs rideType={rideType} onRideTypeChange={setRideType} />
          ) : null}

          {isRegularRide ? (
            <label className="mt-6 block text-sm font-semibold text-slate-700">
              {isNewSeries ? "Datum des ersten Termins" : "Datum der Fahrt"}
              <input
                type="date"
                value={activeRideForm?.date ?? ""}
                onChange={(event) => updateRideField("date", event.target.value)}
                disabled={changesFollowingDates}
                required
                className="mt-2 w-full rounded-xl border border-slate-300 bg-white px-4 py-3 text-slate-700 outline-none transition focus:border-[#0053a0] focus:ring-4 focus:ring-[#0053a0]/15 disabled:bg-slate-100 disabled:text-slate-500"
              />
            </label>
          ) : null}

          {isRegularRide ? (
            <RideSeriesSection
              activeRideForm={activeRideForm}
              isNewRide={rideInEditId === null}
              updateRideSeries={updateRideSeries}
            />
          ) : null}

          {rideType === "theme" ? (
            <ThemeRideForm
              activeRideForm={activeRideForm}
              targetAddresses={targetAddresses}
              updateRideField={updateRideField}
            />
          ) : null}
          {rideType === "rental" ? (
            <RentalRideForm
              rentalName={rentalName}
              setRentalName={setRentalName}
              rentalVehicleId={rentalVehicleId}
              visibleFahrzeuge={visibleFahrzeuge}
              vehiclesState={vehiclesState}
              blockedPeriods={blockedPeriods}
              autofillFahrzeug={autofillFahrzeug}
              rentalDateFrom={rentalDateFrom}
              setRentalDateFrom={setRentalDateFrom}
              rentalDateTo={rentalDateTo}
              setRentalDateTo={setRentalDateTo}
              rentalTimeFrom={rentalTimeFrom}
              setRentalTimeFrom={setRentalTimeFrom}
              rentalTimeTo={rentalTimeTo}
              setRentalTimeTo={setRentalTimeTo}
            />
          ) : (
            <RegularRideForm
              rideType={rideType}
              activeRideForm={activeRideForm}
              visibleFahrzeuge={visibleFahrzeuge}
              vehiclesState={vehiclesState}
              blockedPeriods={blockedPeriods}
              fahrerListe={fahrerListe}
              hasDriverError={hasDriverError}
              absences={absences}
              hasAbsenceError={hasAbsenceError}
              knownGuests={knownGuests}
              hasGuestsError={hasGuestsError}
              targetAddresses={targetAddresses}
              selectedRideVehicle={selectedRideVehicle}
              defaultRideDurationMinutes={defaultRideDurationMinutes}
              updateRideField={updateRideField}
              updatePassengerField={updatePassengerField}
              autofillFahrer={autofillFahrer}
              autofillFahrzeug={autofillFahrzeug}
              autofillPassengerFromKnownGuest={autofillPassengerFromKnownGuest}
              updatePassengerSaveAsGuest={updatePassengerSaveAsGuest}
              setFollowingDay={setFollowingDay}
              addPassengerField={addPassengerField}
              removePassengerField={removePassengerField}
              movePassenger={movePassenger}
            />
          )}
          <div className="mt-6">
            <label
              htmlFor="ride-remarks"
              className="inline-flex items-center gap-2 text-sm font-semibold text-slate-700"
            >
              <span className="inline-block h-3 w-3 rounded-sm border border-[#0053a0]" />
              Bemerkungen
            </label>
            <textarea
              id="ride-remarks"
              rows={4}
              maxLength={1000}
              value={
                rideType === "rental"
                  ? rentalRemarks
                  : (activeRideForm?.remarks ?? "")
              }
              onChange={(event) => {
                if (rideType === "rental") {
                  setRentalRemarks(event.target.value);
                  return;
                }

                updateRideField("remarks", event.target.value);
              }}
              placeholder={remarksPlaceholder}
              className="mt-2 w-full rounded-2xl border border-slate-300 bg-white px-4 py-3 text-slate-700 outline-none transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-4 focus:ring-[#0053a0]/15"
            />
          </div>
        </div>

        {/* Where the footer does not fit below the header, it scrolls itself, so that its last button can still be
            reached. Otherwise the form above it gives way. */}
        <footer className="min-h-0 overflow-y-auto border-t border-slate-200 bg-white px-4 py-4 pb-[calc(env(safe-area-inset-bottom)+12px)] sm:bg-slate-50 sm:px-8 sm:pb-4 sm:max-h-[calc(100dvh-13rem)] sm:shrink-0 [@media(max-height:480px)]:max-h-[calc(100dvh-7rem)] low-screen-long:max-h-none! [@media(max-height:480px)]:py-2">
          {/* Next to the buttons, where the planner looks after saving. */}
          {rideSaveError ? (
            <div role="alert" className="mb-3 rounded-2xl border border-rose-200 bg-rose-50 px-4 py-3 text-sm font-medium text-rose-700 [@media(max-height:480px)]:mb-2 [@media(max-height:480px)]:py-2">
              {rideSaveError}
            </div>
          ) : null}
          {rideOverlapWarning ? (
            <RideOverlapNotice
              warning={rideOverlapWarning}
              isSaving={isSaving}
              onConfirm={() => save(rideOverlapWarning.status, { confirmOverlaps: true })}
            />
          ) : null}
          {rideChangeNotice && rideChangeNotice.kind !== "reloaded" ? (
            <RideChangeNotice
              notice={rideChangeNotice}
              isBusy={isSaving}
              isLoading={isLoadingCurrent}
              onLoadCurrent={() => void loadCurrent()}
            />
          ) : null}
          <div className="flex flex-col gap-2 sm:flex-row sm:flex-wrap sm:items-center sm:justify-end sm:gap-3">
            <button
              type="button"
              onClick={closeRideDialog}
              className="min-h-11 w-full rounded-2xl border border-slate-300 bg-white px-5 py-2.5 text-sm font-semibold text-slate-500 transition hover:bg-slate-100 sm:w-auto"
            >
              Abbrechen
            </button>
            <button
              type="button"
              onClick={() => save("saved")}
              disabled={isRideCrudRestricted}
              aria-disabled={isSaving || undefined}
              className="min-h-11 w-full rounded-2xl border border-[#0053a0]/30 bg-[#0053a0]/8 px-5 py-2.5 text-sm font-semibold text-[#0053a0] transition hover:bg-[#0053a0]/15 aria-disabled:opacity-60 sm:w-auto"
            >
              {rideInEditId !== null
                ? "Entwurf speichern"
                : "Entwurf speichern"}
            </button>
            <button
              type="button"
              onClick={() => save()}
              disabled={isRideCrudRestricted}
              aria-disabled={isSaving || undefined}
              className="min-h-11 w-full rounded-2xl bg-[#0053a0] px-5 py-2.5 text-sm font-semibold text-white transition hover:brightness-105 aria-disabled:opacity-60 sm:w-auto"
            >
              {rideInEditId !== null
                ? changesFollowingDates
                  ? "Ab diesem Termin übernehmen"
                  : "Änderungen übernehmen"
                : isNewSeries
                  ? "Serie erstellen"
                  : "Fahrt erstellen"}
            </button>
          </div>
        </footer>
      </section>
    </div>
  );
}
