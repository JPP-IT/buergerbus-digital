import { useCallback, type Dispatch, type SetStateAction } from "react";

import {
  createFahrt,
  createFahrtSerie,
  getFahrt,
  updateFahrt,
  updateFahrtSerie,
  deleteFahrt,
  deleteFahrtSerie,
  updateFahrtteilnehmerAbgehakt,
  meldeFahrerAn,
  meldeFahrerAb,
  RideOverlapError,
  type BackendFahrtSerieDto,
  type WriteOptions,
} from "../../../services/fahrtApi";

import {
  mapBackendRideToCalendarRide,
  mapCalendarRideToBackendWriteDto,
} from "../../../services/dashboardState";

import type {
  CalendarRide,
  CalendarRideDraft,
  RideStatus,
  RideType,
} from "../../../types/DashboardRide";

import type { FahrerListItem } from "../../../types/FahrerListItem";
import { isNetworkError, NETWORK_ERROR_MESSAGE } from "../../../services/errorMessage";
import type { RideFormState } from "../types/rideFormTypes";
import type { RideOverlapWarning } from "./useRideDialogState";
import { describeSeriesDeletion, describeSeriesResult, toSeriesRuleDto, validateSeriesRule } from "../utils/rideSeries";

// What a deletion removes: the ride, or with a series also the following dates or all of them.
export type DeleteScope = "single" | "following" | "all";

import { parseDateInputValue, toDateInputValue } from "../utils/dateUtils";

import {
  getRideStatusByType,
  normalizePassengerText,
} from "../utils/rideDisplayUtils";
import { getDepartureTime, MISSING_DEPARTURE_ERROR } from "../utils/rideFormUtils";

import {
  canManagePassengerChecksForRide,
  canToggleDriverAssignmentForRide,
  isRideAssignedToDriver,
} from "../utils/driverAssignmentUtils";

import { getRideDestination } from "../utils/rideEditing";

type UseDashboardRideActionsParams = {
  isRideCrudRestricted: boolean;

  calendarRides: CalendarRide[];
  setCalendarRides: Dispatch<SetStateAction<CalendarRide[]>>;

  rideInEditId: number | null;
  setRideInEditId: Dispatch<SetStateAction<number | null>>;
  setIsRideDialogOpen: Dispatch<SetStateAction<boolean>>;

  rideType: RideType;
  activeRideForm: RideFormState | null;

  selectedDate: Date;
  setSelectedDate: Dispatch<SetStateAction<Date>>;
  setCurrentMonth: Dispatch<SetStateAction<Date>>;

  selectedInitiativeId: number | null;

  nextRideId: number;
  setNextRideId: Dispatch<SetStateAction<number>>;

  rentalName: string;
  rentalDateFrom: string;
  rentalDateTo: string;
  rentalTimeFrom: string;
  rentalTimeTo: string;
  rentalVehicleId: number | null;
  rentalRemarks: string;

  ridePendingDelete: CalendarRide | null;
  setRidePendingDelete: Dispatch<SetStateAction<CalendarRide | null>>;

  setExpandedRideIds: Dispatch<SetStateAction<number[]>>;
  setRideSaveError: Dispatch<SetStateAction<string | null>>;
  setRideOverlapWarning: Dispatch<SetStateAction<RideOverlapWarning | null>>;
  // The form as it is now, see RideOverlapWarning.
  currentFormKey: unknown;

  currentDriverIdentity: string;
  currentCreatorDisplayName: string;

  fahrerListe: FahrerListItem[];
  reloadFahrten: () => Promise<void>;

  canManageAsStaff: boolean;
  canSelfRegisterAsDriver: boolean;

  // A message for the calendar after the dialog has closed, such as the dates a change of a series left out.
  setRideNotice?: (message: string | null) => void;
};

export function normalizeErrorMessage(error: unknown) {
  // fetch reports a missing connection this way, with a text that depends on the browser.
  if (isNetworkError(error)) {
    return NETWORK_ERROR_MESSAGE;
  }

  const rawMessage =
    error instanceof Error ? error.message : "Fehler beim Speichern der Fahrt.";

  return rawMessage.replace(/^"|"$/g, "").replace(/^Error:\s*/i, "");
}

export function useDashboardRideActions({
  isRideCrudRestricted,
  calendarRides,
  setCalendarRides,
  rideInEditId,
  setRideInEditId,
  setIsRideDialogOpen,
  rideType,
  activeRideForm,
  selectedDate,
  setSelectedDate,
  setCurrentMonth,
  selectedInitiativeId,
  nextRideId,
  setNextRideId,
  rentalName,
  rentalDateFrom,
  rentalDateTo,
  rentalTimeFrom,
  rentalTimeTo,
  rentalVehicleId,
  rentalRemarks,
  ridePendingDelete,
  setRidePendingDelete,
  setExpandedRideIds,
  setRideSaveError,
  setRideOverlapWarning,
  currentFormKey,
  currentDriverIdentity,
  currentCreatorDisplayName,
  fahrerListe,
  reloadFahrten,
  canManageAsStaff,
  canSelfRegisterAsDriver,
  setRideNotice,
}: UseDashboardRideActionsParams) {
  // Loads the rides again after every action, also after a refusal, because then the ride
  // has changed in the meantime. A failed reload must not hide the result of the action.
  const runAndReload = useCallback(
    async (action: () => Promise<unknown>) => {
      try {
        await action();
      } catch (error) {
        await reloadFahrten().catch(() => undefined);
        throw error;
      }

      await reloadFahrten().catch(() => {
        throw new Error(
          "Gespeichert, aber die Ansicht ist nicht aktuell. Bitte lade die Seite neu.",
        );
      });
    },
    [reloadFahrten],
  );

  const toggleDriverSelfAssignment = useCallback(
    async (ride: CalendarRide) => {
      if (!canSelfRegisterAsDriver || !currentDriverIdentity) {
        return;
      }

      await runAndReload(() =>
        isRideAssignedToDriver(ride, currentDriverIdentity)
          ? meldeFahrerAb(ride.id)
          : meldeFahrerAn(ride.id),
      );
    },
    [canSelfRegisterAsDriver, currentDriverIdentity, runAndReload],
  );

  const canToggleDriverAssignment = useCallback(
    (ride: CalendarRide) => {
      return canSelfRegisterAsDriver
        && canToggleDriverAssignmentForRide(ride, currentDriverIdentity);
    },
    [canSelfRegisterAsDriver, currentDriverIdentity],
  );

  const canManagePassengerChecks = useCallback(
    (ride: CalendarRide) =>
      canManagePassengerChecksForRide(ride, canManageAsStaff),
    [canManageAsStaff],
  );

  const togglePassengerCompleted = useCallback(
    (passengerId: number, checked: boolean) =>
      runAndReload(() => updateFahrtteilnehmerAbgehakt(passengerId, checked)),
    [runAndReload],
  );

  // A ride of a series goes alone, with the following dates or with the whole series. Of a series, what has
  // happened stays: completed dates and those with a passenger checked off. The answer says which dates stayed.
  const confirmDeleteRide = useCallback(async (scope: DeleteScope = "single"): Promise<string | null> => {
    if (isRideCrudRestricted || !ridePendingDelete) {
      return null;
    }

    const rideId = ridePendingDelete.id;
    let notice: string | null = null;

    if (scope === "single") {
      await deleteFahrt(rideId);
      setCalendarRides((current) => current.filter((ride) => ride.id !== rideId));
    } else {
      await runAndReload(async () => {
        const result = await deleteFahrtSerie(rideId, scope === "all");
        notice = describeSeriesDeletion(result.geloescht, result.behalten, scope === "all");
      });
    }

    if (rideInEditId === rideId) {
      setRideInEditId(null);
    }

    setRidePendingDelete(null);
    return notice;
  }, [
    isRideCrudRestricted,
    ridePendingDelete,
    setCalendarRides,
    runAndReload,
    rideInEditId,
    setRideInEditId,
    setRidePendingDelete,
  ]);

  // The ride may have been changed by somebody else. Opening it again has to show that.
  const reportRefusedChange = useCallback(
    async (error: unknown) => {
      setRideSaveError(normalizeErrorMessage(error));
      await reloadFahrten().catch(() => undefined);
    },
    [reloadFahrten, setRideSaveError],
  );

  // Overlaps are not an error: the dialog shows them and saves again with the confirmation.
  const showOverlaps = useCallback(
    (error: unknown, status: RideStatus | undefined) => {
      if (!(error instanceof RideOverlapError)) {
        return false;
      }

      setRideSaveError(null);
      setRideOverlapWarning({ message: error.message, overlaps: error.overlaps, status, formKey: currentFormKey });
      return true;
    },
    [currentFormKey, setRideOverlapWarning, setRideSaveError],
  );

  // A series changes several rides at once, so the calendar loads them again. Dates that were left out are no
  // error, but the planner has to know about them, or it looks as if all of them had changed.
  const finishSeries = useCallback(async (result?: BackendFahrtSerieDto) => {
    await reloadFahrten().catch(() => undefined);
    setRideNotice?.(result ? describeSeriesResult(result.unveraendert ?? 0, result.fahrerBehalten ?? 0) : null);
    setRideInEditId(null);
    setIsRideDialogOpen(false);
  }, [reloadFahrten, setIsRideDialogOpen, setRideInEditId, setRideNotice]);

  // The form starts from the ride as it is now: a driver may have entered themselves since the calendar was
  // loaded, and saving an older state would take them out again. Without an answer it opens with what the
  // calendar shows; the server checks the rest when it is saved.
  const loadCurrentRide = useCallback(async (ride: CalendarRide) => {
    try {
      const current = mapBackendRideToCalendarRide(await getFahrt(ride.id), fahrerListe);
      setCalendarRides((rides) => rides.map((item) => (item.id === ride.id ? current : item)));
      return current;
    } catch {
      return ride;
    }
  }, [fahrerListe, setCalendarRides]);

  const saveRide = useCallback(
    async (statusOverride?: RideStatus, options?: WriteOptions) => {
      if (isRideCrudRestricted) {
        return;
      }

      setRideSaveError(null);
      setRideOverlapWarning(null);

      if (rideType === "rental") {
        if (!rentalDateFrom || !rentalDateTo) {
          setRideSaveError("Bitte ein gültiges Datum von und bis auswählen.");
          return;
        }

        const rideTime =
          rentalTimeFrom && rentalTimeTo
            ? `${rentalTimeFrom}-${rentalTimeTo}`
            : rentalTimeFrom || rentalTimeTo;

        if (rideInEditId !== null) {
          const editedDate = parseDateInputValue(rentalDateFrom);

          const existingRide = calendarRides.find(
            (ride) => ride.id === rideInEditId,
          );

          const editedRentalRide: CalendarRideDraft = {
            id: rideInEditId,
            date: editedDate,
            dateBis: parseDateInputValue(rentalDateTo),
            type: "rental",
            status: statusOverride ?? "rental",
            title: rentalName.trim() || "Vermietung",
            time: rideTime,
            endTime: null,
            driverName: "",
            fahrerId: null,
            fahrzeugId: rentalVehicleId,
            createdByName:
              existingRide?.createdByName ?? currentCreatorDisplayName,
            passengers: [],
            destination: "",
            remarks: rentalRemarks.trim(),
          };

          const payload = mapCalendarRideToBackendWriteDto(
            editedRentalRide,
            selectedInitiativeId,
          );

          let response;

          try {
            response = await updateFahrt(rideInEditId, payload, options);
          } catch (error) {
            if (!showOverlaps(error, statusOverride)) {
              await reportRefusedChange(error);
            }
            return;
          }

          const backendRide = mapBackendRideToCalendarRide(response, fahrerListe);

          setCalendarRides((currentRides) =>
            currentRides.map((ride) =>
              ride.id === rideInEditId ? backendRide : ride,
            ),
          );

          setExpandedRideIds((current) =>
            current.filter((id) => id !== rideInEditId),
          );

          setCurrentMonth(
            new Date(editedDate.getFullYear(), editedDate.getMonth(), 1),
          );

          setSelectedDate(editedDate);
          setRideInEditId(null);
          setIsRideDialogOpen(false);

          return;
        }

        const fromDate = parseDateInputValue(rentalDateFrom);
        const toDate = parseDateInputValue(rentalDateTo);

        const startsAfterEnds = fromDate.getTime() > toDate.getTime();
        const startDate = startsAfterEnds ? toDate : fromDate;
        const endDate = startsAfterEnds ? fromDate : toDate;

        const rentalRide: CalendarRideDraft = {
          id: nextRideId,
          date: startDate,
          dateBis: endDate,
          type: "rental",
          status: statusOverride ?? "rental",
          title: rentalName.trim() || "Vermietung",
          time: rideTime,
          endTime: null,
          driverName: "",
          fahrerId: null,
          fahrzeugId: rentalVehicleId,
          createdByName: currentCreatorDisplayName,
          passengers: [],
          destination: "",
          remarks: rentalRemarks.trim(),
        };

        const payload = mapCalendarRideToBackendWriteDto(
          rentalRide,
          selectedInitiativeId,
        );

        let createdRide;

        try {
          createdRide = await createFahrt(payload, options);
        } catch (error) {
          if (!showOverlaps(error, statusOverride)) {
            setRideSaveError(normalizeErrorMessage(error));
          }
          return;
        }

        const backendRide = mapBackendRideToCalendarRide(
          createdRide,
          fahrerListe,
        );

        setCalendarRides((current) => [...current, backendRide]);
        setNextRideId((current) => current + 1);

        setSelectedDate(startDate);
        setCurrentMonth(
          new Date(startDate.getFullYear(), startDate.getMonth(), 1),
        );

        setRideInEditId(null);
        setIsRideDialogOpen(false);

        return;
      }

      if (!activeRideForm) {
        return;
      }

      if (!activeRideForm.date) {
        setRideSaveError("Bitte ein gültiges Fahrtdatum auswählen.");
        return;
      }

      const { loadedRide, passengers } = activeRideForm;
      const driverName = normalizePassengerText(
        activeRideForm.driverName,
      ).trim();
      const selectedFahrerId = activeRideForm.fahrerId;
      // A driver who is already assigned can be missing in the list, for example because of a deactivation.
      const isDriverAvailable = selectedFahrerId === loadedRide?.fahrerId
        || fahrerListe.some((fahrer) => fahrer.fahrerId === selectedFahrerId);

      if (driverName && !selectedFahrerId) {
        setRideSaveError(
          "Bitte Fahrer aus der Liste auswählen oder das Feld leer lassen.",
        );
        return;
      }

      if (selectedFahrerId && !isDriverAvailable) {
        setRideSaveError(
          "Bitte Fahrer aus der Liste auswählen oder das Feld leer lassen.",
        );
        return;
      }

      const endTime = normalizePassengerText(activeRideForm.endTime).trim();

      // Only a draft may go without departure and pickup; midnight is no stand-in for a missing time.
      if (
        (statusOverride ?? getRideStatusByType(rideType, selectedFahrerId)) !== "saved" &&
        !getDepartureTime(activeRideForm)
      ) {
        setRideSaveError(MISSING_DEPARTURE_ERROR);
        return;
      }

      const destination = rideType === "theme"
        ? activeRideForm.themeDestination.trim()
        : getRideDestination(passengers, loadedRide);

      if (rideInEditId !== null) {
        const baseStatus =
          statusOverride ?? getRideStatusByType(rideType, selectedFahrerId);

        const existingRide = calendarRides.find(
          (ride) => ride.id === rideInEditId,
        );

        const rideTime = getDepartureTime(activeRideForm);

        const tempRide: CalendarRideDraft = {
          id: rideInEditId,
          date: parseDateInputValue(activeRideForm.date || toDateInputValue(selectedDate)),
          // The server learns a later end date from the end time.
          dateBis: null,
          type: rideType,
          status: baseStatus,
          title:
            rideType === "theme"
              ? normalizePassengerText(activeRideForm.themeTitle).trim() ||
                "Themenfahrt"
              : "Standardfahrt",
          time: rideTime,
          endTime,
          endOnFollowingDay: activeRideForm.endOnFollowingDay,
          driverName,
          createdByName:
            existingRide?.createdByName ?? currentCreatorDisplayName,
          fahrerId: selectedFahrerId,
          fahrzeugId: activeRideForm.fahrzeugId,
          passengers,
          destination,
          remarks: normalizePassengerText(activeRideForm.remarks).trim(),
          tour: activeRideForm.tour,
        };

        const payload = mapCalendarRideToBackendWriteDto(
          tempRide,
          selectedInitiativeId,
        );

        // This date and the following ones of the series, as far as the form changes them.
        if (loadedRide?.series && activeRideForm.seriesScope === "following") {
          let changed;
          try {
            changed = await updateFahrtSerie(rideInEditId, {
              ...payload,
              einzelnGeaenderteEinbeziehen: activeRideForm.includeChangedDates,
            }, options);
          } catch (error) {
            if (!showOverlaps(error, statusOverride)) {
              await reportRefusedChange(error);
            }
            return;
          }

          await finishSeries(changed);
          return;
        }

        let response;

        try {
          response = await updateFahrt(rideInEditId, payload, options);
        } catch (error) {
          if (!showOverlaps(error, statusOverride)) {
            await reportRefusedChange(error);
          }
          return;
        }

        const backendRide = mapBackendRideToCalendarRide(response, fahrerListe);

        setCalendarRides((currentRides) =>
          currentRides.map((ride) =>
            ride.id === rideInEditId ? backendRide : ride,
          ),
        );

        setRideInEditId(null);
        setIsRideDialogOpen(false);

        return;
      }

      const baseStatus =
        statusOverride ?? getRideStatusByType(rideType, selectedFahrerId);

      const rideTime = getDepartureTime(activeRideForm);

      const nextRide: CalendarRideDraft = {
        id: nextRideId,
        date: parseDateInputValue(activeRideForm.date || toDateInputValue(selectedDate)),
        dateBis: null,
        type: rideType,
        status: baseStatus,
        title:
          rideType === "theme"
            ? normalizePassengerText(activeRideForm.themeTitle).trim() ||
              "Themenfahrt"
            : "Standardfahrt",
        time: rideTime,
        endTime,
        endOnFollowingDay: activeRideForm.endOnFollowingDay,
        driverName,
        createdByName: currentCreatorDisplayName,
        fahrerId: selectedFahrerId,
        fahrzeugId: activeRideForm.fahrzeugId,
        passengers,
        destination,
        remarks: normalizePassengerText(activeRideForm.remarks).trim(),
        tour: activeRideForm.tour,
      };

      const payload = mapCalendarRideToBackendWriteDto(
        nextRide,
        selectedInitiativeId,
      );

      // The first ride and the further dates of the series at once.
      const seriesRule = toSeriesRuleDto(activeRideForm.series);
      if (seriesRule) {
        const ruleError = validateSeriesRule(seriesRule, activeRideForm.date);
        if (ruleError) {
          setRideSaveError(ruleError);
          return;
        }

        try {
          await createFahrtSerie({ ...payload, regel: seriesRule }, options);
        } catch (error) {
          if (!showOverlaps(error, statusOverride)) {
            setRideSaveError(normalizeErrorMessage(error));
          }
          return;
        }

        await finishSeries();
        return;
      }

      let createdRide;

      try {
        createdRide = await createFahrt(payload, options);
      } catch (error) {
        if (!showOverlaps(error, statusOverride)) {
          setRideSaveError(normalizeErrorMessage(error));
        }
        return;
      }

      const backendRide = mapBackendRideToCalendarRide(
        createdRide,
        fahrerListe,
      );

      setCalendarRides((current) => [...current, backendRide]);

      setRideInEditId(null);
      setIsRideDialogOpen(false);
    },
    [
      isRideCrudRestricted,
      setRideSaveError,
      setRideOverlapWarning,
      reportRefusedChange,
      showOverlaps,
      finishSeries,
      rideType,
      rentalTimeFrom,
      rentalTimeTo,
      rideInEditId,
      activeRideForm,
      rentalDateFrom,
      selectedDate,
      calendarRides,
      rentalDateTo,
      rentalName,
      rentalVehicleId,
      currentCreatorDisplayName,
      rentalRemarks,
      selectedInitiativeId,
      setExpandedRideIds,
      setCurrentMonth,
      setSelectedDate,
      setRideInEditId,
      setIsRideDialogOpen,
      nextRideId,
      fahrerListe,
      setCalendarRides,
      setNextRideId,
    ],
  );

  return {
    saveRide,
    loadCurrentRide,
    confirmDeleteRide,
    toggleDriverSelfAssignment,
    canToggleDriverAssignment,
    canManagePassengerChecks,
    togglePassengerCompleted,
  };
}
