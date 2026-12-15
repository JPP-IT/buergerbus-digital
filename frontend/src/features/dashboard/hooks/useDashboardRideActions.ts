import { useCallback, type Dispatch, type SetStateAction } from "react";

import {
  createFahrt,
  updateFahrt,
  deleteFahrt,
  updateFahrtteilnehmerAbgehakt,
  meldeFahrerAn,
  meldeFahrerAb,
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
import type { RideFormState } from "../types/rideFormTypes";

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

  currentDriverIdentity: string;
  currentCreatorDisplayName: string;

  fahrerListe: FahrerListItem[];
  reloadFahrten: () => Promise<void>;

  canManageAsStaff: boolean;
  canSelfRegisterAsDriver: boolean;
};

export function normalizeErrorMessage(error: unknown) {
  // fetch reports a missing connection this way, with a text that depends on the browser.
  if (error instanceof TypeError) {
    return "Keine Verbindung zum Server. Bitte versuche es noch einmal.";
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
  currentDriverIdentity,
  currentCreatorDisplayName,
  fahrerListe,
  reloadFahrten,
  canManageAsStaff,
  canSelfRegisterAsDriver,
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

  const confirmDeleteRide = useCallback(async () => {
    if (isRideCrudRestricted) {
      return;
    }

    if (!ridePendingDelete) {
      return;
    }

    const rideId = ridePendingDelete.id;

    await deleteFahrt(rideId);

    setCalendarRides((current) => current.filter((ride) => ride.id !== rideId));

    if (rideInEditId === rideId) {
      setRideInEditId(null);
    }

    setRidePendingDelete(null);
  }, [
    isRideCrudRestricted,
    ridePendingDelete,
    setCalendarRides,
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

  const saveRide = useCallback(
    async (statusOverride?: RideStatus) => {
      if (isRideCrudRestricted) {
        return;
      }

      setRideSaveError(null);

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
            response = await updateFahrt(rideInEditId, payload);
          } catch (error) {
            await reportRefusedChange(error);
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
          createdRide = await createFahrt(payload);
        } catch (error) {
          setRideSaveError(normalizeErrorMessage(error));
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
        };

        const payload = mapCalendarRideToBackendWriteDto(
          tempRide,
          selectedInitiativeId,
        );

        let response;

        try {
          response = await updateFahrt(rideInEditId, payload);
        } catch (error) {
          await reportRefusedChange(error);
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
      };

      const payload = mapCalendarRideToBackendWriteDto(
        nextRide,
        selectedInitiativeId,
      );

      let createdRide;

      try {
        createdRide = await createFahrt(payload);
      } catch (error) {
        setRideSaveError(normalizeErrorMessage(error));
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
      reportRefusedChange,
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
    confirmDeleteRide,
    toggleDriverSelfAssignment,
    canToggleDriverAssignment,
    canManagePassengerChecks,
    togglePassengerCompleted,
  };
}
