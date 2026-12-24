import { Bus, CalendarOff, Check, Clock3, Route, UserRound } from "lucide-react";
import { useEffect, useRef, useState } from "react";

import { FiveMinuteTimeField } from "../FiveMinuteTimeField";
import { AbsencesNotLoaded, DriverAbsenceNotice } from "../DriverAbsenceNotice";
import { RideOccupancyOverview } from "../RideOccupancyOverview";
import { PassengerList } from "./PassengerList";
import { findAbsencesForForm } from "../../utils/driverAbsences";
import { getRideOccupancyPreview } from "../../utils/rideOccupancy";
import {
  getEarliestPickupTime,
  getPeriodOfForm,
  getPlannedEndOfForm,
  isRideEndOnFollowingDay,
} from "../../utils/rideFormUtils";
import { dateOfTimestamp, timeOfTimestamp } from "../../utils/rideTimes";
import { formatAbsencePeriod } from "../../../absences/utils";
import { BlockedVehicleHint } from "../../../vehicles/components/BlockedVehicleHint";
import { VehicleOptions } from "./VehicleOptions";

import type { FollowingDayTarget, RideFormField, RideFormState } from "../../types/rideFormTypes";
import type { RideType } from "../../../../types/DashboardRide";
import type { BlockedPeriod } from "../../../../types/BlockedPeriod";
import type { Fahrgast } from "../../../../types/Fahrgast";
import type { Absence } from "../../../../types/Absence";
import type { FahrerListItem } from "../../../../types/FahrerListItem";
import type { Fahrzeug } from "../../../../types/Fahrzeug";
import type { Zieladresse } from "../../../../types/Zieladresse";
import { NO_AUTOFILL } from "../../../../utils/autofill";

type PassengerForm = RideFormState["passengers"][number];

type UpdatePassengerField = (
  passengerId: number,
  field: keyof Omit<PassengerForm, "id" | "sourceGuestId" | "saveAsGuest">,
  value: string | boolean,
) => void;

type RegularRideFormProps = {
  rideType: RideType;
  activeRideForm: RideFormState | null;

  visibleFahrzeuge: Fahrzeug[];
  blockedPeriods: BlockedPeriod[];
  fahrerListe: FahrerListItem[];
  absences: Absence[];
  hasAbsenceError: boolean;
  knownGuests: Fahrgast[];
  targetAddresses: Zieladresse[];

  selectedRideVehicle: Fahrzeug | null;
  defaultRideDurationMinutes: number;

  updateRideField: (
    field: RideFormField,
    value: string,
  ) => void;

  updatePassengerField: UpdatePassengerField;

  autofillFahrer: (selectedFahrerId: number) => void;
  autofillFahrzeug: (selectedFahrzeugId: number) => void;

  autofillPassengerFromKnownGuest: (
    passengerId: number,
    selectedGuestId: number,
  ) => void;

  updatePassengerSaveAsGuest: (passengerId: number, value: boolean) => void;
  setFollowingDay: (target: FollowingDayTarget, onFollowingDay: boolean) => void;

  addPassengerField: () => void;
  removePassengerField: (passengerId: number) => void;
  movePassenger: (passengerId: number, toIndex: number) => void;
};

export function RegularRideForm({
  rideType,
  activeRideForm,
  visibleFahrzeuge,
  blockedPeriods,
  fahrerListe,
  absences,
  hasAbsenceError,
  knownGuests,
  targetAddresses,
  selectedRideVehicle,
  defaultRideDurationMinutes,
  updateRideField,
  updatePassengerField,
  autofillFahrer,
  autofillFahrzeug,
  autofillPassengerFromKnownGuest,
  updatePassengerSaveAsGuest,
  setFollowingDay,
  addPassengerField,
  removePassengerField,
  movePassenger,
}: RegularRideFormProps) {
  const [isDriverDropdownOpen, setIsDriverDropdownOpen] = useState(false);
  const driverSearchRef = useRef<HTMLDivElement>(null);
  const isDriverAssigned = Boolean(activeRideForm?.fahrerId);
  const driverQuery = (activeRideForm?.driverName ?? "").trim().toLowerCase();
  const occupancyPreview = activeRideForm && selectedRideVehicle
    ? getRideOccupancyPreview(activeRideForm, selectedRideVehicle.kapazitaet, defaultRideDurationMinutes, rideType)
    : null;
  const endIsOnFollowingDay = activeRideForm ? isRideEndOnFollowingDay(activeRideForm) : false;
  const firstPickupTime = activeRideForm ? getEarliestPickupTime(activeRideForm.passengers) : "";
  const plannedEnd = activeRideForm && !activeRideForm.endTime
    ? getPlannedEndOfForm(activeRideForm, defaultRideDurationMinutes)
    : null;
  const period = activeRideForm ? getPeriodOfForm(activeRideForm, defaultRideDurationMinutes) : null;
  const plannedEndIsOnFollowingDay = Boolean(
    plannedEnd && activeRideForm && dateOfTimestamp(plannedEnd) > activeRideForm.date,
  );

  const absencesOf = (driverId: number | null) =>
    activeRideForm ? findAbsencesForForm(absences, driverId, activeRideForm, defaultRideDurationMinutes) : [];
  const assignedDriverAbsences = absencesOf(activeRideForm?.fahrerId ?? null);

  const matchingDrivers =
    driverQuery.length > 0
      ? fahrerListe
          .filter((driver) => {
            const searchable =
              `${driver.name} ${driver.telefonnummer ?? ""}`.toLowerCase();

            return searchable.includes(driverQuery);
          })
          .slice(0, 6)
      : [];

  useEffect(() => {
    function closeOnOutsideClick(event: MouseEvent) {
      if (!driverSearchRef.current?.contains(event.target as Node)) {
        setIsDriverDropdownOpen(false);
      }
    }

    document.addEventListener("mousedown", closeOnOutsideClick);
    return () => document.removeEventListener("mousedown", closeOnOutsideClick);
  }, []);

  function selectDriver(fahrerId: number) {
    autofillFahrer(fahrerId);
    setIsDriverDropdownOpen(false);
  }

  return (
    <>
      <div className="mt-6">
        <label
          htmlFor="vehicle-name"
          className="inline-flex items-center gap-2 text-sm font-semibold text-slate-700"
        >
          <Bus className="h-4 w-4 text-[#0053a0]" aria-hidden="true" />
          Fahrzeug
        </label>

        <select
          id="vehicle-name"
          value={activeRideForm?.fahrzeugId ?? ""}
          onChange={(event) => autofillFahrzeug(Number(event.target.value))}
          className="mt-2 h-12.5 w-full rounded-xl border border-slate-300 bg-white px-4 py-3 text-slate-700 outline-none transition focus:border-[#0053a0] focus:ring-4 focus:ring-[#0053a0]/15"
        >
          <option value="">Fahrzeug auswählen</option>

          <VehicleOptions vehicles={visibleFahrzeuge} blockedPeriods={blockedPeriods} period={period} />
        </select>
        <BlockedVehicleHint blocks={blockedPeriods} vehicleId={activeRideForm?.fahrzeugId ?? null} period={period} />

        {visibleFahrzeuge.length === 0 ? (
          <p className="mt-2 text-sm text-amber-700">
            Kein Fahrzeug verfügbar.
          </p>
        ) : visibleFahrzeuge.length === 1 ? (
          <p className="mt-2 text-sm text-emerald-700">
            Ein Fahrzeug wurde automatisch vorausgewählt.
          </p>
        ) : null}

        {occupancyPreview?.error ? (
          <p className="mt-2 text-sm font-medium text-red-700">
            {occupancyPreview.error}
          </p>
        ) : null}
        {occupancyPreview?.occupancy ? (
          <RideOccupancyOverview occupancy={occupancyPreview.occupancy} />
        ) : null}
      </div>

      <div className="mt-6">
        <label
          htmlFor="ride-tour"
          className="inline-flex items-center gap-2 text-sm font-semibold text-slate-700"
        >
          <Route className="h-4 w-4 text-[#0053a0]" aria-hidden="true" />
          Fahrzeugtour (optional)
        </label>
        <input
          id="ride-tour"
          type="text"
          maxLength={60}
          value={activeRideForm?.tour ?? ""}
          onChange={(event) => updateRideField("tour", event.target.value)}
          placeholder="z. B. Vormittag"
          className="mt-2 w-full rounded-xl border border-slate-300 bg-white px-4 py-3 text-slate-700 outline-none transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-4 focus:ring-[#0053a0]/15"
        />
        <p className="mt-1 text-xs text-slate-500">
          Fahrten derselben Tour mit diesem Fahrzeug am selben Tag dürfen sich zeitlich überschneiden. Fahrer sehen
          den Namen der Tour, bitte keine Namen von Personen.
        </p>
      </div>

      <div className="mt-6" ref={driverSearchRef}>
        <label className="block text-sm font-semibold text-slate-700">
          <span className="inline-flex items-center gap-2">
            <UserRound className="h-4 w-4 text-[#0053a0]" aria-hidden="true" />
            Fahrer (max. 1)
            {assignedDriverAbsences.length > 0 ? (
              <span className="ml-2 inline-flex items-center gap-1 text-xs font-semibold text-amber-800">
                <CalendarOff className="h-3.5 w-3.5" aria-hidden="true" />
                Fahrer abwesend
              </span>
            ) : isDriverAssigned ? (
              <span className="ml-2 inline-flex items-center gap-1 text-xs font-semibold text-emerald-700">
                <Check className="h-3.5 w-3.5" aria-hidden="true" />
                Fahrer zugewiesen
              </span>
            ) : null}
          </span>
          <input
            type="text"
            autoComplete={NO_AUTOFILL}
            value={activeRideForm?.driverName ?? ""}
            onChange={(event) => {
              updateRideField("driverName", event.target.value);
              setIsDriverDropdownOpen(true);
            }}
            onFocus={() => {
              if (driverQuery.length > 0) setIsDriverDropdownOpen(true);
            }}
            onKeyDown={(event) => {
              if (event.key === "Escape") {
                setIsDriverDropdownOpen(false);
              }
              if (event.key === "Enter" && isDriverDropdownOpen && matchingDrivers.length > 0) {
                event.preventDefault();
                selectDriver(matchingDrivers[0].fahrerId);
              }
            }}
            placeholder="Name des Fahrers"
            className="mt-2 w-full text-base font-normal rounded-xl border border-slate-300 bg-white px-4 py-3 text-slate-700 outline-none transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-4 focus:ring-[#0053a0]/15"
          />
        </label>

        {isDriverDropdownOpen && matchingDrivers.length > 0 ? (
          <div className="mt-1 max-h-44 overflow-y-auto rounded-xl border border-slate-200 bg-white shadow-sm">
            {matchingDrivers.map((driver) => (
              <button
                key={driver.fahrerId}
                type="button"
                onMouseDown={(event) => {
                  // This fires before an input blur/outside-click handler can
                  // unmount the result list. `fahrerId` is the persisted ride
                  // foreign key, not the linked BenutzerId.
                  event.preventDefault();
                  selectDriver(driver.fahrerId);
                }}
                className="flex w-full flex-col items-start border-b border-slate-100 px-3 py-2 text-left text-sm text-slate-700 transition hover:bg-slate-50 last:border-b-0"
              >
                <span className="font-semibold text-slate-800">
                  {driver.name}
                </span>

                <span className="text-xs text-slate-500">
                  {driver.telefonnummer ?? "Keine Telefonnummer"}
                </span>

                {absencesOf(driver.fahrerId).map((absence) => (
                  <span
                    key={absence.id}
                    className="mt-1 inline-flex items-start gap-1 text-xs font-semibold text-amber-800"
                  >
                    <CalendarOff className="mt-0.5 h-3.5 w-3.5 shrink-0" aria-hidden="true" />
                    Abwesend: {absence.art}, {formatAbsencePeriod(absence)}
                  </span>
                ))}
              </button>
            ))}
          </div>
        ) : null}

        {/* Always there, so that a screen reader announces the notice when it appears. */}
        <div role="status">
          <DriverAbsenceNotice
            absences={assignedDriverAbsences}
            driverName={activeRideForm?.driverName ?? ""}
            className="mt-2"
          />
        </div>
        {hasAbsenceError ? (
          <AbsencesNotLoaded className="mt-2">Beim Speichern wird der Fahrer trotzdem geprüft.</AbsencesNotLoaded>
        ) : null}
      </div>

      <div className="mt-6 rounded-2xl border border-slate-200 bg-slate-50/50 p-3">
        <p className="inline-flex items-center gap-2 text-sm font-semibold text-slate-700">
          <Clock3 className="h-4 w-4 text-[#0053a0]" aria-hidden="true" />
          Zeiten der Fahrt
        </p>

        <div className="mt-2 grid gap-3 sm:grid-cols-2">
          <fieldset className="min-w-0">
            <legend className="text-sm font-semibold text-slate-700">
              Abfahrt
            </legend>
            <FiveMinuteTimeField
              value={activeRideForm?.departureTime ?? ""}
              label="Abfahrt"
              onChange={(nextValue) => updateRideField("departureTime", nextValue)}
            />
            <p className="mt-1 text-xs text-slate-500">
              {activeRideForm?.departureTime
                ? "Beginn der Fahrt. Bei Fahrten über Mitternacht gelten frühere Uhrzeiten als Folgetag."
                : `Leer: erste Abholung${firstPickupTime ? ` (${firstPickupTime} Uhr)` : ""}. Bei Fahrten über Mitternacht bitte angeben.`}
            </p>
          </fieldset>

          <fieldset className="min-w-0">
            <legend className="text-sm font-semibold text-slate-700">
              Endzeit (optional)
            </legend>
            <FiveMinuteTimeField
              value={activeRideForm?.endTime ?? ""}
              label="Endzeit"
              onChange={(nextValue) => updateRideField("endTime", nextValue)}
            />
            {activeRideForm?.endTime ? (
              <label className="mt-1 flex min-h-11 cursor-pointer items-center gap-2 text-sm font-semibold text-slate-700">
                <input
                  type="checkbox"
                  checked={endIsOnFollowingDay}
                  onChange={(event) => setFollowingDay("rideEnd", event.target.checked)}
                  className="h-4 w-4 accent-[#0053a0]"
                />
                Ende am Folgetag
              </label>
            ) : null}
            <p className="mt-1 text-xs text-slate-500">
              {activeRideForm?.endTime
                ? "Bis dahin sind Fahrzeug und Fahrer verplant."
                : plannedEnd
                  ? `Ohne Endzeit verplant bis ca. ${timeOfTimestamp(plannedEnd)} Uhr${plannedEndIsOnFollowingDay ? " am Folgetag" : ""}: ${defaultRideDurationMinutes} Minuten ab Abfahrt, mindestens bis zum letzten Ausstieg, Termin oder Ende der Rückfahrt.`
                  : `Ohne Endzeit gilt die Standarddauer von ${defaultRideDurationMinutes} Minuten ab Abfahrt.`}
            </p>
          </fieldset>
        </div>
      </div>

      <PassengerList
        rideType={rideType}
        activeRideForm={activeRideForm}
        knownGuests={knownGuests}
        targetAddresses={targetAddresses}
        selectedRideVehicle={selectedRideVehicle}
        updatePassengerField={updatePassengerField}
        autofillPassengerFromKnownGuest={autofillPassengerFromKnownGuest}
        updatePassengerSaveAsGuest={updatePassengerSaveAsGuest}
        rideEndsOnFollowingDay={endIsOnFollowingDay}
        setFollowingDay={setFollowingDay}
        addPassengerField={addPassengerField}
        removePassengerField={removePassengerField}
        movePassenger={movePassenger}
      />
    </>
  );
}
