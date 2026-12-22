import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type Dispatch,
  type SetStateAction,
} from "react";
import {
  getRentalStartTime,
  snapTimeToFiveMinuteStep,
} from "../utils/timeUtils";
import { normalizePassengerText } from "../utils/rideDisplayUtils";
import {
  applyThemeDestinationToPassengers,
  chooseFollowingDay,
  createEmptyPassenger,
  createInitialRideForms,
  getEarliestPickupTime,
  setPassengerReturnTrip,
} from "../utils/rideFormUtils";
import type {
  FollowingDayTarget,
  RideFormField,
  RideFormState,
  RideFormType,
  RideSeriesChange,
} from "../types/rideFormTypes";
import type { CalendarRide, RideStatus, RideType } from "../../../types/DashboardRide";
import type { Fahrgast } from "../../../types/Fahrgast";
import type { Fahrzeug } from "../../../types/Fahrzeug";
import type { FahrerListItem } from "../../../types/FahrerListItem";
import { toDateInputValue } from "../utils/dateUtils";
import { moveDay, renamePassenger } from "../utils/rideEditing";
import { apiFetch } from "../../../services/httpClient";
import type { RideOverlap } from "../../../services/fahrtApi";

// Other rides at the same time with the same vehicle or driver. The planner saves anyway or changes the ride.
// It belongs to the form it was found for (formKey) and disappears once the form changes.
export type RideOverlapWarning = {
  message: string;
  overlaps: RideOverlap[];
  status?: RideStatus;
  formKey: unknown;
};

type UseRideDialogStateParams = {
  initialDateValue: string;
  selectedInitiativeId: number | null;
  canManageInitiatives: boolean;
  knownGuests: Fahrgast[];
  fahrerListe: FahrerListItem[];
  fahrzeugListe: Fahrzeug[];
};

type UseRideDialogStateResult = {
  isRideDialogOpen: boolean;
  setIsRideDialogOpen: Dispatch<SetStateAction<boolean>>;
  rideInEditId: number | null;
  setRideInEditId: Dispatch<SetStateAction<number | null>>;
  rideType: RideType;
  setRideType: Dispatch<SetStateAction<RideType>>;
  rideFormsByType: Record<RideFormType, RideFormState>;
  setRideFormsByType: Dispatch<
    SetStateAction<Record<RideFormType, RideFormState>>
  >;
  activeRideForm: RideFormState | null;
  rentalRemarks: string;
  setRentalRemarks: Dispatch<SetStateAction<string>>;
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
  setRentalVehicleId: Dispatch<SetStateAction<number | null>>;
  rideSaveError: string | null;
  setRideSaveError: Dispatch<SetStateAction<string | null>>;
  rideOverlapWarning: RideOverlapWarning | null;
  setRideOverlapWarning: Dispatch<SetStateAction<RideOverlapWarning | null>>;
  currentFormKey: unknown;
  defaultRideDurationMinutes: number;
  visibleFahrzeuge: Fahrzeug[];
  resetRideForms: () => void;
  resetRentalForm: (dateValue: string) => void;
  clearRideMessages: () => void;
  openRideDialog: (dateValue: string, initialVehicleId: number | null) => void;
  closeRideDialog: () => void;
  loadRideIntoDialog: (ride: CalendarRide) => void;
  addPassengerField: () => void;
  removePassengerField: (passengerId: number) => void;
  updateRideField: (
    field: RideFormField,
    value: string,
  ) => void;
  updatePassengerField: (
    passengerId: number,
    field: keyof Omit<
      PassengerFormView,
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
};

type PassengerFormView = RideFormState["passengers"][number];

const passengerTimeFields = new Set<string>(["time", "appointmentTime", "endTime", "returnTime", "returnEndTime"]);

function isRideFormType(value: RideType): value is RideFormType {
  return value === "standard" || value === "theme";
}

export function useRideDialogState({
  initialDateValue,
  selectedInitiativeId,
  canManageInitiatives,
  knownGuests,
  fahrerListe,
  fahrzeugListe,
}: UseRideDialogStateParams): UseRideDialogStateResult {
  const [isRideDialogOpen, setIsRideDialogOpen] = useState(false);
  const [rideInEditId, setRideInEditId] = useState<number | null>(null);
  const [defaultRideDurationMinutes, setDefaultRideDurationMinutes] = useState(60);
  const rentalPeriod = useRef({ from: "", to: "" });

  useEffect(() => {
    void apiFetch("/api/v1/app-settings")
      .then(async response => response.ok ? response.json() as Promise<{ defaultRideDurationMinutes?: number }> : null)
      .then(settings => {
        if (settings && Number.isFinite(settings.defaultRideDurationMinutes) && settings.defaultRideDurationMinutes! >= 15 && settings.defaultRideDurationMinutes! <= 1440) {
          setDefaultRideDurationMinutes(settings.defaultRideDurationMinutes!);
        }
      })
      .catch(() => undefined);
  }, []);
  const [rideType, setRideType] = useState<RideType>("standard");
  const [rideFormsByType, setRideFormsByType] = useState<
    Record<RideFormType, RideFormState>
  >(createInitialRideForms());
  const [rentalRemarks, setRentalRemarks] = useState("");
  const [rentalName, setRentalName] = useState("");
  const [rentalDateFrom, setRentalDateFrom] = useState(initialDateValue);
  const [rentalDateTo, setRentalDateTo] = useState(initialDateValue);
  const [rentalTimeFrom, setRentalTimeFrom] = useState("");
  const [rentalTimeTo, setRentalTimeTo] = useState("");
  const [rentalVehicleId, setRentalVehicleId] = useState<number | null>(null);
  const [rideSaveError, setRideSaveError] = useState<string | null>(null);
  const [overlapWarning, setRideOverlapWarning] = useState<RideOverlapWarning | null>(null);

  // A dialog belongs to exactly one initiative. Closing it on a switch prevents
  // an already opened dialog from saving a driver or regular passenger selected
  // for the previous initiative.
  useEffect(() => {
    setIsRideDialogOpen(false);
    setRideInEditId(null);
    setRideFormsByType(createInitialRideForms());
    setRentalVehicleId(null);
    setRideSaveError(null);
    setRideOverlapWarning(null);
  }, [selectedInitiativeId]);

  const visibleFahrzeuge = useMemo(() => {
    if (canManageInitiatives && selectedInitiativeId != null) {
      return fahrzeugListe.filter(
        (vehicle) => vehicle.initiativeId === selectedInitiativeId,
      );
    }

    return fahrzeugListe;
  }, [canManageInitiatives, fahrzeugListe, selectedInitiativeId]);

  // The form can open before the vehicles have been loaded. A new ride then gets the only vehicle as soon as it
  // is known, as the form says. A saved ride without a vehicle stays without one.
  const onlyVehicleId = visibleFahrzeuge.length === 1 ? visibleFahrzeuge[0].id : null;
  useEffect(() => {
    if (!isRideDialogOpen || rideInEditId !== null || onlyVehicleId === null) {
      return;
    }

    setRideFormsByType(({ standard, theme }) => ({
      standard: { ...standard, fahrzeugId: standard.fahrzeugId ?? onlyVehicleId },
      theme: { ...theme, fahrzeugId: theme.fahrzeugId ?? onlyVehicleId },
    }));
    setRentalVehicleId((vehicleId) => vehicleId ?? onlyVehicleId);
  }, [isRideDialogOpen, onlyVehicleId, rideInEditId]);

  const activeRideForm = useMemo(() => {
    if (!isRideFormType(rideType)) {
      return null;
    }

    return rideFormsByType[rideType];
  }, [rideFormsByType, rideType]);

  // What the planner sees in the form. Every change gives a new key, so a warning about overlaps is shown only
  // for the form it was found for.
  const rentalFormKey = useMemo(
    () => JSON.stringify([rentalName, rentalDateFrom, rentalDateTo, rentalTimeFrom, rentalTimeTo, rentalVehicleId, rentalRemarks]),
    [rentalName, rentalDateFrom, rentalDateTo, rentalTimeFrom, rentalTimeTo, rentalVehicleId, rentalRemarks],
  );
  const currentFormKey: unknown = rideType === "rental" ? rentalFormKey : activeRideForm;
  const rideOverlapWarning = overlapWarning?.formKey === currentFormKey ? overlapWarning : null;

  const resetRideForms = useCallback(() => {
    setRideFormsByType(createInitialRideForms());
  }, []);

  const resetRentalForm = useCallback((dateValue: string) => {
    setRentalName("");
    setRentalRemarks("");
    setRentalDateFrom(dateValue);
    setRentalDateTo(dateValue);
    rentalPeriod.current = { from: dateValue, to: dateValue };
    setRentalTimeFrom("");
    setRentalTimeTo("");
    setRentalVehicleId(null);
  }, []);

  const clearRideMessages = useCallback(() => {
    setRideSaveError(null);
    setRideOverlapWarning(null);
  }, []);

  // The end stays, unless the rental would start after it. Then it moves along, so the rental keeps its length.
  // That is the length before somebody started to type, because the field is empty or far in the past meanwhile.
  const changeRentalDateFrom = useCallback((value: string) => {
    const { from, to } = rentalPeriod.current;
    setRentalDateTo(value > to ? moveDay(to, from, value) : to);
    setRentalDateFrom(value);
  }, []);

  const changeRentalDateTo = useCallback(
    (value: string) => {
      rentalPeriod.current = { from: rentalDateFrom < value ? rentalDateFrom : value, to: value };
      setRentalDateTo(value);
    },
    [rentalDateFrom],
  );

  const openRideDialog = useCallback(
    (dateValue: string, initialVehicleId: number | null) => {
      clearRideMessages();
      setRideInEditId(null);
      resetRideForms();
      resetRentalForm(dateValue);
      setRideFormsByType((currentState) => ({
        standard: { ...currentState.standard, date: dateValue, fahrzeugId: initialVehicleId },
        theme: { ...currentState.theme, date: dateValue, fahrzeugId: initialVehicleId },
      }));
      setRentalVehicleId(initialVehicleId);
      setIsRideDialogOpen(true);
    },
    [clearRideMessages, resetRentalForm, resetRideForms],
  );

  const closeRideDialog = useCallback(() => {
    clearRideMessages();
    setRideInEditId(null);
    setIsRideDialogOpen(false);
  }, [clearRideMessages]);

  const loadRideIntoDialog = useCallback(
    (ride: CalendarRide) => {
      clearRideMessages();
      setRideInEditId(ride.id);
      setRideType(ride.type);
      setIsRideDialogOpen(true);

      if (ride.type === "rental") {
        const rideDateValue = toDateInputValue(ride.date);

        resetRideForms();
        resetRentalForm(rideDateValue);
        setRentalName(ride.title);
        setRentalRemarks(ride.remarks);
        const rentalEnd = ride.dateBis ? toDateInputValue(ride.dateBis) : rideDateValue;
        setRentalDateTo(rentalEnd);
        rentalPeriod.current = { from: rideDateValue, to: rentalEnd };
        setRentalTimeFrom(getRentalStartTime(ride.time));
        setRentalTimeTo(
          normalizePassengerText(ride.endTime).trim() ||
            normalizePassengerText(ride.time).split("-")[1]?.trim() ||
            "",
        );
        setRentalVehicleId(ride.fahrzeugId ?? null);
        return;
      }

      const rideDateValue = toDateInputValue(ride.date);
      const seededForms = createInitialRideForms();
      const rideFormKey: RideFormType =
        ride.type === "theme" ? "theme" : "standard";
      const themeDestination =
        rideFormKey === "theme"
          ? ride.stored?.destination || (ride.passengers[0]?.destinationAddress ?? "")
          : "";
      const passengersForEdit =
        ride.passengers.length > 0
          ? ride.passengers
          : applyThemeDestinationToPassengers([createEmptyPassenger(1)], themeDestination);

      const departureTime = normalizePassengerText(ride.time).trim();

      seededForms[rideFormKey] = {
        date: rideDateValue,
        // A departure at the first pickup stays empty, so that it moves along when the pickups change.
        departureTime:
          departureTime === getEarliestPickupTime(ride.passengers) ? "" : departureTime,
        // Somebody who has been deactivated is not in the list, but stays in the ride until the field is emptied.
        driverName: ride.driverName || (ride.fahrerId ? "Fahrer nicht in der Liste" : ""),
        fahrerId: ride.fahrerId,
        fahrzeugId: ride.fahrzeugId,
        endTime: normalizePassengerText(ride.endTime).trim(),
        // Kept as saved, so that a ride ending on the following day, also after 24 hours, keeps its end.
        endOnFollowingDay: ride.endOnFollowingDay ?? null,
        themeTitle: rideFormKey === "theme" ? ride.title : "",
        themeDestination,
        remarks: ride.remarks,
        tour: ride.tour ?? "",
        passengers: passengersForEdit,
        // A series is created with its first ride; a ride of a series changes this date unless chosen otherwise.
        series: seededForms[rideFormKey].series,
        seriesScope: "single",
        includeChangedDates: false,
        loadedRide: ride,
      };

      resetRentalForm(rideDateValue);
      setRideFormsByType(seededForms);
    },
    [clearRideMessages, resetRentalForm, resetRideForms],
  );

  const addPassengerField = useCallback(() => {
    if (rideType === "rental") {
      return;
    }

    const rideFormKey: RideFormType =
      rideType === "theme" ? "theme" : "standard";

    setRideFormsByType((currentState) => {
      const currentRideForm = currentState[rideFormKey];
      const selectedFahrzeug = visibleFahrzeuge.find(
        (vehicle) => vehicle.id === currentRideForm.fahrzeugId,
      );

      if (!selectedFahrzeug) {
        return currentState;
      }

      const nextAvailablePassengerId =
        currentRideForm.passengers.reduce(
          (maxId, passenger) => Math.max(maxId, passenger.id),
          0,
        ) + 1;

      return {
        ...currentState,
        [rideFormKey]: {
          ...currentRideForm,
          passengers: [
            ...currentRideForm.passengers,
            rideType === "theme"
              ? {
                  ...createEmptyPassenger(nextAvailablePassengerId),
                  destinationAddress: currentState.theme.themeDestination,
                }
              : createEmptyPassenger(nextAvailablePassengerId),
          ],
        },
      };
    });
  }, [rideType, visibleFahrzeuge]);

  const removePassengerField = useCallback(
    (passengerId: number) => {
      if (rideType === "rental") {
        return;
      }

      const rideFormKey: RideFormType =
        rideType === "theme" ? "theme" : "standard";

      setRideFormsByType((currentState) => ({
        ...currentState,
        [rideFormKey]: {
          ...currentState[rideFormKey],
          passengers: currentState[rideFormKey].passengers.filter(
            (passenger) => passenger.id !== passengerId,
          ),
        },
      }));
    },
    [rideType],
  );

  const updateRideField = useCallback(
    (field: RideFormField, value: string) => {
      if (rideType === "rental") {
        return;
      }

      const rideFormKey: RideFormType =
        rideType === "theme" ? "theme" : "standard";

      setRideFormsByType((currentState) => {
        const currentRideForm = currentState[rideFormKey];
        const fieldValue = field === "departureTime" || field === "endTime"
          ? snapTimeToFiveMinuteStep(value)
          : value;

        return {
          ...currentState,
          [rideFormKey]: {
          ...currentRideForm,
          [field]: fieldValue,
          ...(field === "driverName" ? { fahrerId: null } : {}),
          ...(rideFormKey === "theme" && field === "themeDestination"
            ? {
                passengers: applyThemeDestinationToPassengers(
                  currentRideForm.passengers,
                  value,
                ),
              }
            : {}),
        },
        };
      });
    },
    [rideType],
  );

  const updatePassengerField = useCallback(
    (
      passengerId: number,
      field: keyof Omit<
        PassengerFormView,
        "id" | "sourceGuestId" | "saveAsGuest"
      >,
      value: string | boolean,
    ) => {
      if (rideType === "rental") {
        return;
      }

      const rideFormKey: RideFormType =
        rideType === "theme" ? "theme" : "standard";

      setRideFormsByType((currentState) => {
        const currentRideForm = currentState[rideFormKey];
        const passengerValue = passengerTimeFields.has(field) && typeof value === "string"
          ? snapTimeToFiveMinuteStep(value)
          : value;
        const passengers = currentRideForm.passengers.map((passenger) => {
          if (passenger.id !== passengerId) {
            return passenger;
          }

          if (field === "hasReturnTrip") {
            return setPassengerReturnTrip(passenger, Boolean(value));
          }

          return {
            ...(field === "name" && typeof value === "string" ? renamePassenger(passenger, value) : passenger),
            [field]: passengerValue,
          };
        });

        return {
          ...currentState,
          [rideFormKey]: {
            ...currentRideForm,
            passengers,
          },
        };
      });
    },
    [rideType],
  );

  const setFollowingDay = useCallback(
    (target: FollowingDayTarget, onFollowingDay: boolean) => {
      if (rideType === "rental") {
        return;
      }

      const rideFormKey: RideFormType =
        rideType === "theme" ? "theme" : "standard";

      setRideFormsByType((currentState) => ({
        ...currentState,
        [rideFormKey]: chooseFollowingDay(
          currentState[rideFormKey],
          target,
          onFollowingDay,
        ),
      }));
    },
    [rideType],
  );

  const updateRideSeries = useCallback(
    (change: RideSeriesChange) => {
      if (rideType === "rental") {
        return;
      }

      const rideFormKey: RideFormType =
        rideType === "theme" ? "theme" : "standard";

      setRideFormsByType((currentState) => {
        const currentRideForm = currentState[rideFormKey];
        const { series, ...rest } = change;

        return {
          ...currentState,
          [rideFormKey]: {
            ...currentRideForm,
            ...rest,
            series: series ? { ...currentRideForm.series, ...series } : currentRideForm.series,
            // The date of a series changes only for a single date, see the server.
            date: rest.seriesScope === "following" && currentRideForm.loadedRide
              ? toDateInputValue(currentRideForm.loadedRide.date)
              : currentRideForm.date,
          },
        };
      });
    },
    [rideType],
  );

  const autofillPassengerFromKnownGuest = useCallback(
    (passengerId: number, selectedGuestId: number) => {
      if (rideType === "rental") {
        return;
      }

      const selectedGuest = knownGuests.find(
        (guest) => guest.id === selectedGuestId,
      );
      const rideFormKey: RideFormType =
        rideType === "theme" ? "theme" : "standard";

      setRideFormsByType((currentState) => ({
        ...currentState,
        [rideFormKey]: {
          ...currentState[rideFormKey],
          passengers: currentState[rideFormKey].passengers.map((passenger) => {
            if (passenger.id !== passengerId) {
              return passenger;
            }

            if (!selectedGuest) {
              return {
                ...passenger,
                sourceGuestId: null,
                saveAsGuest: false,
              };
            }

            return {
              ...passenger,
              sourceGuestId: selectedGuestId,
              saveAsGuest: false,
              name: `${normalizePassengerText(selectedGuest.vorname)} ${normalizePassengerText(selectedGuest.nachname)}`.trim(),
              phone: normalizePassengerText(selectedGuest.telefonnummer),
              festnetznummer: normalizePassengerText(selectedGuest.festnetznummer),
              handynummer: normalizePassengerText(selectedGuest.handynummer),
              hinweise: normalizePassengerText(selectedGuest.hinweise),
              pickupAddress: normalizePassengerText(selectedGuest.adresse),
            };
          }),
        },
      }));
    },
    [knownGuests, rideType],
  );

  const updatePassengerSaveAsGuest = useCallback(
    (passengerId: number, value: boolean) => {
      if (rideType === "rental") {
        return;
      }

      const rideFormKey: RideFormType =
        rideType === "theme" ? "theme" : "standard";

      setRideFormsByType((currentState) => ({
        ...currentState,
        [rideFormKey]: {
          ...currentState[rideFormKey],
          passengers: currentState[rideFormKey].passengers.map((passenger) =>
            passenger.id === passengerId
              ? {
                  ...passenger,
                  saveAsGuest: value,
                }
              : passenger,
          ),
        },
      }));
    },
    [rideType],
  );

  const autofillFahrer = useCallback(
    (selectedFahrerId: number) => {
      const selectedFahrer = fahrerListe.find(
        (fahrer) => fahrer.fahrerId === selectedFahrerId,
      );

      if (!selectedFahrer || rideType === "rental") {
        return;
      }

      setRideSaveError(null);

      const rideFormKey: RideFormType =
        rideType === "theme" ? "theme" : "standard";

      setRideFormsByType((currentState) => ({
        ...currentState,
        [rideFormKey]: {
          ...currentState[rideFormKey],
          fahrerId: selectedFahrer.fahrerId,
          driverName: selectedFahrer.name,
        },
      }));
    },
    [fahrerListe, rideType],
  );

  const autofillFahrzeug = useCallback(
    (selectedFahrzeugId: number) => {
      const selectedFahrzeug = visibleFahrzeuge.find(
        (vehicle) => vehicle.id === selectedFahrzeugId,
      );

      if (!selectedFahrzeug) {
        return;
      }

      if (rideType === "rental") {
        setRentalVehicleId(selectedFahrzeugId);
        return;
      }

      const rideFormKey: RideFormType =
        rideType === "theme" ? "theme" : "standard";

      setRideFormsByType((currentState) => ({
        ...currentState,
        [rideFormKey]: {
          ...currentState[rideFormKey],
          fahrzeugId: selectedFahrzeug.id,
        },
      }));
    },
    [rideType, visibleFahrzeuge],
  );

  return {
    isRideDialogOpen,
    setIsRideDialogOpen,
    rideInEditId,
    setRideInEditId,
    rideType,
    setRideType,
    rideFormsByType,
    setRideFormsByType,
    activeRideForm,
    rentalRemarks,
    setRentalRemarks,
    rentalName,
    setRentalName,
    rentalDateFrom,
    setRentalDateFrom: changeRentalDateFrom,
    rentalDateTo,
    setRentalDateTo: changeRentalDateTo,
    rentalTimeFrom,
    setRentalTimeFrom,
    rentalTimeTo,
    setRentalTimeTo,
    rentalVehicleId,
    setRentalVehicleId,
    rideSaveError,
    setRideSaveError,
    rideOverlapWarning,
    setRideOverlapWarning,
    currentFormKey,
    defaultRideDurationMinutes,
    visibleFahrzeuge,
    resetRideForms,
    resetRentalForm,
    clearRideMessages,
    openRideDialog,
    closeRideDialog,
    loadRideIntoDialog,
    addPassengerField,
    removePassengerField,
    updateRideField,
    updatePassengerField,
    autofillPassengerFromKnownGuest,
    updatePassengerSaveAsGuest,
    setFollowingDay,
    updateRideSeries,
    autofillFahrer,
    autofillFahrzeug,
  };
}
