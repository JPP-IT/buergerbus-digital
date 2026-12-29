import { useCallback, type Dispatch, type SetStateAction } from "react";

import {
  createFahrt,
  createFahrtSerie,
  getFahrt,
  getFahrtVerlauf,
  updateFahrt,
  updateFahrtSerie,
  deleteFahrt,
  deleteFahrtSerie,
  updateFahrtteilnehmerAbgehakt,
  meldeFahrerAn,
  meldeFahrerAb,
  NotFoundError,
  RideChangedError,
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
import type { RefusedAction } from "../components/CalendarNotice";
import type { RideFormState } from "../types/rideFormTypes";
import type { RideChangeNotice, RideMergeResult, RideOverlapWarning } from "./useRideDialogState";
import { RIDE_DELETED_MESSAGE } from "../utils/rideHistory";
import { describeSeriesDeletion, describeSeriesResult, toSeriesRuleDto, validateSeriesRule } from "../utils/rideSeries";

// What a deletion removes: the ride, or with a series also the following dates or all of them.
export type DeleteScope = "single" | "following" | "all";

import { nameRide } from "../utils/calendarViewUtils";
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

import { getRideDestination, splitName } from "../utils/rideEditing";

type UseDashboardRideActionsParams = {
  isRideCrudRestricted: boolean;

  calendarRides: CalendarRide[];
  setCalendarRides: Dispatch<SetStateAction<CalendarRide[]>>;

  rideInEditId: number | null;
  setRideInEditId: Dispatch<SetStateAction<number | null>>;
  // The ride the form is based on, see useRideDialogState. Its version is sent with the change, never the one in
  // the calendar: that is loaded again after a refusal, and a second try would then overwrite the other change.
  rideInEdit: CalendarRide | null;
  mergeCurrentRide: (current: CalendarRide) => RideMergeResult | null;
  getFormOpening: () => number;
  setRideChangeNotice: Dispatch<SetStateAction<RideChangeNotice | null>>;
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

  ownDriverId: number | null;
  currentCreatorDisplayName: string;

  fahrerListe: FahrerListItem[];
  reloadFahrten: () => Promise<void>;
  reloadGuests?: () => Promise<void>;

  canManageAsStaff: boolean;
  canSelfRegisterAsDriver: boolean;

  // A message for the calendar after the dialog has closed, such as the dates a change of a series left out.
  setRideNotice?: (message: string | null) => void;
  // With the message of a series, if there is one: the calendar can then say both.
  onRideSaved?: (ride: CalendarRide, seriesMessage?: string | null) => void;
  // The form was closed before the answer, so it can no longer say so itself. A new ride has only the number of its form.
  // With what was sent, to know later whether the same has been saved after all.
  onRefusedAfterClosing?: (action: RefusedAction, ride: CalendarRide | null, message: string, content: string) => void;
  // As soon as the server has stored a changed ride, also if the form was closed before the answer.
  onChangeStored?: (rideId: number, content: string) => void;
  // Also if somebody else has deleted it and this is how the page finds out.
  onRideDeleted?: (ride: CalendarRide, scope: DeleteScope) => void;
  // As soon as the server has stored it, also if the rides cannot be loaded again afterwards.
  onSelfAssignmentSaved?: (rideId: number) => void;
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

const isRideDeleted = (rideId: number) =>
  getFahrt(rideId).then(() => false, (error: unknown) => error instanceof NotFoundError);

// The calendar may have loaded a new ride before the answer to saving it arrives. It then has the more recent state.
const withNewRide = (ride: CalendarRide) => (rides: CalendarRide[]) =>
  rides.some(({ id }) => id === ride.id) ? rides : [...rides, ride];

export function useDashboardRideActions({
  isRideCrudRestricted,
  calendarRides,
  setCalendarRides,
  rideInEditId,
  setRideInEditId,
  rideInEdit,
  mergeCurrentRide,
  getFormOpening,
  setRideChangeNotice,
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
  ownDriverId,
  currentCreatorDisplayName,
  fahrerListe,
  reloadFahrten,
  reloadGuests,
  canManageAsStaff,
  canSelfRegisterAsDriver,
  setRideNotice,
  onRideSaved,
  onRefusedAfterClosing,
  onChangeStored,
  onRideDeleted,
  onSelfAssignmentSaved,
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
    async (ride: CalendarRide, options?: WriteOptions) => {
      // Also if drivers may not any more, for example while a question is open: the server refuses it and says why.
      await runAndReload(async () => {
        try {
          await (isRideAssignedToDriver(ride, ownDriverId)
            ? meldeFahrerAb(ride.id, ride.version)
            : meldeFahrerAn(ride.id, ride.version, options));
        } catch (error) {
          if (error instanceof NotFoundError) {
            onRideDeleted?.(ride, "single");
          }
          throw error;
        }
        onSelfAssignmentSaved?.(ride.id);
      });
    },
    [ownDriverId, runAndReload, onRideDeleted, onSelfAssignmentSaved],
  );

  const canToggleDriverAssignment = useCallback(
    (ride: CalendarRide) => {
      return canSelfRegisterAsDriver
        && canToggleDriverAssignmentForRide(ride, ownDriverId);
    },
    [canSelfRegisterAsDriver, ownDriverId],
  );

  const canManagePassengerChecks = useCallback(
    (ride: CalendarRide) =>
      canManagePassengerChecksForRide(ride, canManageAsStaff),
    [canManageAsStaff],
  );

  // A driver ticks off a person. If something else in the ride has changed since the day was opened, such as a
  // remark, that is still right: tried again once with the current state, without a word.
  const togglePassengerCompleted = useCallback(
    (ride: CalendarRide, passengerId: number, checked: boolean) =>
      runAndReload(async () => {
        try {
          await updateFahrtteilnehmerAbgehakt(passengerId, ride.version, checked);
        } catch (error) {
          if (!(error instanceof RideChangedError)) {
            throw error;
          }

          const current = await getFahrt(ride.id).then(mapBackendRideToCalendarRide, () => null);
          const [shown, now] = [ride, current].map((item) =>
            item?.passengers.find((passenger) => passenger.id === passengerId));
          if (!current || !now || now.name !== shown?.name || Boolean(now.istAbgehakt) === checked) {
            throw error;
          }

          await updateFahrtteilnehmerAbgehakt(passengerId, current.version, checked);
        }
      }),
    [runAndReload],
  );

  // A ride of a series goes alone, with the following dates or with the whole series. Of a series, what has
  // happened stays: completed dates and those with a passenger checked off. The answer says which dates stayed.
  const confirmDeleteRide = useCallback(async (scope: DeleteScope = "single"): Promise<string | null> => {
    if (isRideCrudRestricted || !ridePendingDelete) {
      return null;
    }

    const { id: rideId, version } = ridePendingDelete;
    let notice: string | null = null;
    let isDone = false;

    try {
      await runAndReload(async () => {
        if (scope === "single") {
          await deleteFahrt(rideId, version);
          setCalendarRides((current) => current.filter((ride) => ride.id !== rideId));
        } else {
          const result = await deleteFahrtSerie(rideId, version, scope === "all");
          notice = describeSeriesDeletion(result.geloescht, result.behalten, scope === "all");
        }
        isDone = true;
        onRideDeleted?.(ridePendingDelete, scope);
      });
    } catch (error) {
      const isGone = error instanceof NotFoundError;
      // The question was about a ride that is gone or has changed. Asked again, it is about the current one.
      if (isDone || isGone || error instanceof RideChangedError) {
        setRidePendingDelete(null);
      }
      if (isGone) {
        onRideDeleted?.(ridePendingDelete, "single");
      }
      throw isGone ? new Error(RIDE_DELETED_MESSAGE, { cause: error }) : error;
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
    onRideDeleted,
  ]);

  // The ride may have been changed by somebody else. Opening it again has to show that.
  const reportRefusedChange = useCallback(
    async (error: unknown, status: RideStatus | undefined, isStillOpen: () => boolean, reportAfterClosing: (error: unknown) => void) => {
      if (rideInEdit && isStillOpen() && error instanceof RideChangedError) {
        setRideChangeNotice({ kind: "conflict", ride: rideInEdit, message: error.message, changes: [], isDraft: status === "saved" });
        // The notice does not wait for what was changed, and does without it when it cannot be loaded.
        void getFahrtVerlauf(rideInEdit.id, rideInEdit.version).then(
          (changes) => setRideChangeNotice((notice) =>
            notice?.kind === "conflict" && notice.ride === rideInEdit ? { ...notice, changes } : notice),
          () => undefined,
        );
        void reloadFahrten().catch(() => undefined);
        return;
      }

      // Other than the ride, a vehicle or a passenger that is gone can be replaced in the form.
      const isDeleted = rideInEdit && error instanceof NotFoundError && await isRideDeleted(rideInEdit.id);
      if (isDeleted) {
        onRideDeleted?.(rideInEdit, "single");
      }
      if (isStillOpen()) {
        if (isDeleted) {
          setRideChangeNotice({ kind: "deleted", ride: rideInEdit });
        } else {
          setRideSaveError(normalizeErrorMessage(error));
        }
      } else {
        reportAfterClosing(isDeleted ? new Error(RIDE_DELETED_MESSAGE, { cause: error }) : error);
      }
      await reloadFahrten().catch(() => undefined);
    },
    [onRideDeleted, reloadFahrten, rideInEdit, setRideChangeNotice, setRideSaveError],
  );

  // After a refusal: the form gets the current state of the ride and keeps the own entries. It is only saved with
  // the normal button, once the planner has seen both together.
  const loadCurrentState = async () => {
    if (!rideInEdit) {
      return;
    }

    const opening = getFormOpening();
    let current: CalendarRide;
    try {
      current = mapBackendRideToCalendarRide(await getFahrt(rideInEdit.id), fahrerListe);
    } catch (error) {
      if (opening !== getFormOpening()) {
        return;
      }

      if (error instanceof NotFoundError) {
        setRideChangeNotice({ kind: "deleted", ride: rideInEdit });
        onRideDeleted?.(rideInEdit, "single");
        await reloadFahrten().catch(() => undefined);
      } else {
        setRideChangeNotice((notice) =>
          notice?.kind === "conflict" ? { ...notice, error: normalizeErrorMessage(error) } : notice);
      }
      return;
    }

    if (opening !== getFormOpening()) {
      return;
    }

    setCalendarRides((rides) => rides.map((item) => (item.id === current.id ? current : item)));
    const merge = mergeCurrentRide(current);
    if (!merge) {
      return;
    }

    setRideSaveError(null);
    // It was about the ride as it was before.
    setRideOverlapWarning(null);
    // With the ride as it was, the refusal was about another date of the series. Only its message says which one.
    const isUnchanged = JSON.stringify({ ...current, version: "" }) === JSON.stringify({ ...rideInEdit, version: "" });
    setRideChangeNotice((notice) => ({
      ...merge,
      kind: "reloaded",
      ride: current,
      message: isUnchanged && notice?.kind === "conflict" ? notice.message : null,
      // Publishing a draft is a change too, also without another one in the form.
      hasOwnChanges: merge.hasOwnChanges
        || (notice?.kind === "conflict" && notice.isDraft !== (current.status === "saved")),
    }));
  };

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
  const finishSeries = useCallback(async (isStillOpen: () => boolean, series: BackendFahrtSerieDto, result: string | null) => {
    const isReloaded = await reloadFahrten().then(() => true, () => false);
    const message = isReloaded ? result : `${result ?? "Die Serie wurde gespeichert."} Die Ansicht ist nicht aktuell. Bitte lade die Seite neu.`;
    if (message !== null) {
      setRideNotice?.(message);
    }
    if (!isStillOpen()) {
      return;
    }

    // Of a new series the first date, otherwise the one that was open in the form.
    const ride = series.fahrten.find(({ id }) => id === rideInEditId) ?? series.fahrten[0];
    if (ride) {
      onRideSaved?.(mapBackendRideToCalendarRide(ride, fahrerListe), message);
    }

    setRideInEditId(null);
    setIsRideDialogOpen(false);
  }, [fahrerListe, onRideSaved, reloadFahrten, rideInEditId, setIsRideDialogOpen, setRideInEditId, setRideNotice]);

  // The form starts from the ride as it is now: a driver may have entered themselves since the calendar was
  // loaded, and saving an older state would take them out again. Without an answer it opens with what the
  // calendar shows; the server checks the rest when it is saved. The question whether to delete starts the same way.
  const loadCurrentRide = useCallback(async (ride: CalendarRide) => {
    try {
      const current = mapBackendRideToCalendarRide(await getFahrt(ride.id), fahrerListe);
      setCalendarRides((rides) => rides.map((item) => (item.id === ride.id ? current : item)));
      return current;
    } catch (error) {
      if (!(error instanceof NotFoundError)) {
        return ride;
      }

      onRideDeleted?.(ride, "single");
      await reloadFahrten().catch(() => undefined);
      throw new Error(RIDE_DELETED_MESSAGE, { cause: error });
    }
  }, [fahrerListe, onRideDeleted, reloadFahrten, setCalendarRides]);

  const saveRide = useCallback(
    async (statusOverride?: RideStatus, options?: WriteOptions) => {
      if (isRideCrudRestricted) {
        return;
      }

      setRideSaveError(null);
      setRideOverlapWarning(null);
      setRideChangeNotice(null);
      const version = rideInEdit?.version ?? "";
      // The form can be closed before the answer arrives, and another one opened. That one is left alone.
      const opening = getFormOpening();
      const isStillOpen = () => opening === getFormOpening();
      const toFields = (ride: CalendarRideDraft): Record<string, unknown> => {
        const { fahrt, teilnehmer } = mapCalendarRideToBackendWriteDto(ride, selectedInitiativeId);
        return { ...fahrt, teilnehmer };
      };
      // Only what the form has changed: the next attempt can start from a ride that somebody else has changed meanwhile.
      const describeContent = (draft: CalendarRideDraft) => {
        const before = rideInEdit ? toFields({ ...rideInEdit, destination: rideInEdit.stored?.destination ?? "" }) : {};
        const after = toFields(draft);
        return JSON.stringify([
          Object.keys({ ...before, ...after }).filter((field) => JSON.stringify(before[field]) !== JSON.stringify(after[field]))
            .map((field) => [field, after[field]]),
          // The same for this date only is not the same for all that follow.
          activeRideForm?.seriesScope, activeRideForm?.includeChangedDates,
        ]);
      };
      const reportError = async (error: unknown, draft: CalendarRideDraft) => {
        if (isStillOpen() && showOverlaps(error, statusOverride)) {
          return;
        }

        const reportAfterClosing = (reason: unknown) => {
          // As it still stands in the calendar. Only a new ride is not there.
          const ride = nameRide(rideInEdit ?? draft);
          const message = normalizeErrorMessage(reason);
          // Without a connection only the answer may have been lost.
          onRefusedAfterClosing?.(
            rideInEdit ? `form ${rideInEdit.id}` : `new ${opening}`,
            rideInEdit,
            reason instanceof Error && isNetworkError(reason.cause) ? `${ride}: ${message}` : `Nicht gespeichert: ${ride}. ${message}`,
            describeContent(draft),
          );
        };

        if (rideInEditId !== null) {
          await reportRefusedChange(error, statusOverride, isStillOpen, reportAfterClosing);
        } else if (isStillOpen()) {
          setRideSaveError(normalizeErrorMessage(error));
        } else {
          reportAfterClosing(error);
        }
      };

      if (rideType === "rental") {
        if (!rentalDateFrom || !rentalDateTo) {
          setRideSaveError("Bitte ein gültiges Datum von und bis auswählen.");
          return;
        }

        const fromDate = parseDateInputValue(rentalDateFrom);
        const toDate = parseDateInputValue(rentalDateTo);
        if (fromDate > toDate) {
          setRideSaveError("„Datum bis“ darf nicht vor „Datum von“ liegen.");
          return;
        }

        // Without a time from which it is needed, the vehicle is away from the start of the first day. Until midnight of
        // the same day is the whole day.
        const isWholeDay = !rentalTimeFrom && rentalTimeTo === "00:00" && rentalDateFrom === rentalDateTo;
        const rideTime = rentalTimeTo && !isWholeDay
          ? `${rentalTimeFrom || "00:00"}-${rentalTimeTo}`
          : rentalTimeFrom;

        if (rideInEditId !== null) {
          const existingRide = calendarRides.find(
            (ride) => ride.id === rideInEditId,
          );

          const editedRentalRide: CalendarRideDraft = {
            id: rideInEditId,
            date: fromDate,
            dateBis: toDate,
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
            response = await updateFahrt(rideInEditId, version, payload, options);
          } catch (error) {
            await reportError(error, editedRentalRide);
            return;
          }
          onChangeStored?.(rideInEditId, describeContent(editedRentalRide));

          const backendRide = mapBackendRideToCalendarRide(response, fahrerListe);

          setCalendarRides((currentRides) =>
            currentRides.map((ride) =>
              ride.id === rideInEditId ? backendRide : ride,
            ),
          );
          if (!isStillOpen()) {
            return;
          }

          onRideSaved?.(backendRide);

          setExpandedRideIds((current) =>
            current.filter((id) => id !== rideInEditId),
          );

          setCurrentMonth(
            new Date(fromDate.getFullYear(), fromDate.getMonth(), 1),
          );

          setSelectedDate(fromDate);
          setRideInEditId(null);
          setIsRideDialogOpen(false);

          return;
        }

        const rentalRide: CalendarRideDraft = {
          id: nextRideId,
          date: fromDate,
          dateBis: toDate,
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
          await reportError(error, rentalRide);
          return;
        }

        const backendRide = mapBackendRideToCalendarRide(
          createdRide,
          fahrerListe,
        );

        setCalendarRides(withNewRide(backendRide));
        setNextRideId((current) => current + 1);
        if (!isStillOpen()) {
          return;
        }

        onRideSaved?.(backendRide);

        setSelectedDate(fromDate);
        setCurrentMonth(
          new Date(fromDate.getFullYear(), fromDate.getMonth(), 1),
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

      const { loadedRide, passengers, passengerOrder } = activeRideForm;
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

      // The server would save a draft without the regular passenger, and nobody would know.
      const isGuestNameMissing = passengers.some((passenger) => {
        const { vorname, nachname } = splitName(passenger);
        return passenger.saveAsGuest && passenger.sourceGuestId == null && !(vorname && nachname);
      });
      if (isGuestNameMissing) {
        setRideSaveError(
          "Wer als Stammgast gespeichert wird, braucht Vorname und Nachname. Bitte ergänze den Namen.",
        );
        return;
      }

      // For the next form, also if this one was closed meanwhile.
      const offerNewGuests = () => {
        if (passengers.some(({ saveAsGuest, sourceGuestId }) => saveAsGuest && sourceGuestId == null)) {
          void reloadGuests?.();
        }
      };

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
              // The form does not show the title of a regular ride, so it stays as it is.
              : (loadedRide?.type === "standard" && loadedRide.title.trim()) || "Standardfahrt",
          time: rideTime,
          endTime,
          endOnFollowingDay: activeRideForm.endOnFollowingDay,
          driverName,
          createdByName:
            existingRide?.createdByName ?? currentCreatorDisplayName,
          fahrerId: selectedFahrerId,
          fahrzeugId: activeRideForm.fahrzeugId,
          passengers,
          savesPassengerOrder: passengerOrder === "changed",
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
            changed = await updateFahrtSerie(rideInEditId, version, {
              ...payload,
              einzelnGeaenderteEinbeziehen: activeRideForm.includeChangedDates,
            }, options);
          } catch (error) {
            await reportError(error, tempRide);
            return;
          }

          onChangeStored?.(rideInEditId, describeContent(tempRide));
          offerNewGuests();
          await finishSeries(isStillOpen, changed, describeSeriesResult(changed.unveraendert ?? 0, changed.fahrerBehalten ?? 0));
          return;
        }

        let response;

        try {
          response = await updateFahrt(rideInEditId, version, payload, options);
        } catch (error) {
          await reportError(error, tempRide);
          return;
        }

        onChangeStored?.(rideInEditId, describeContent(tempRide));
        offerNewGuests();
        const backendRide = mapBackendRideToCalendarRide(response, fahrerListe);

        setCalendarRides((currentRides) =>
          currentRides.map((ride) =>
            ride.id === rideInEditId ? backendRide : ride,
          ),
        );
        if (!isStillOpen()) {
          return;
        }

        onRideSaved?.(backendRide);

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
        savesPassengerOrder: passengerOrder === "changed",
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

        let created;
        try {
          created = await createFahrtSerie({ ...payload, regel: seriesRule }, options);
        } catch (error) {
          await reportError(error, nextRide);
          return;
        }

        offerNewGuests();
        await finishSeries(isStillOpen, created, null);
        return;
      }

      let createdRide;

      try {
        createdRide = await createFahrt(payload, options);
      } catch (error) {
        await reportError(error, nextRide);
        return;
      }

      offerNewGuests();
      const backendRide = mapBackendRideToCalendarRide(
        createdRide,
        fahrerListe,
      );

      setCalendarRides(withNewRide(backendRide));
      if (!isStillOpen()) {
        return;
      }

      onRideSaved?.(backendRide);

      setRideInEditId(null);
      setIsRideDialogOpen(false);
    },
    [
      isRideCrudRestricted,
      setRideSaveError,
      setRideOverlapWarning,
      setRideChangeNotice,
      rideInEdit,
      getFormOpening,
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
      onRideSaved,
      onRefusedAfterClosing,
      onChangeStored,
      reloadGuests,
    ],
  );

  return {
    saveRide,
    loadCurrentRide,
    loadCurrentState,
    confirmDeleteRide,
    toggleDriverSelfAssignment,
    canToggleDriverAssignment,
    canManagePassengerChecks,
    togglePassengerCompleted,
  };
}
