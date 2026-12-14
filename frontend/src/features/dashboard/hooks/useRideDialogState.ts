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
  createEmptyPassenger,
  createInitialRideForms,
} from "../utils/rideFormUtils";
import type { RideFormField, RideFormState, RideFormType } from "../types/rideFormTypes";
import type { CalendarRide, RideType } from "../../../types/DashboardRide";
import type { Fahrgast } from "../../../types/Fahrgast";
import type { Fahrzeug } from "../../../types/Fahrzeug";
import type { FahrerListItem } from "../../../types/FahrerListItem";
import { toDateInputValue } from "../utils/dateUtils";
import { calculateDefaultRideEnd } from "../utils/defaultRideEnd";
import { moveDay, renamePassenger } from "../utils/rideEditing";
import { apiFetch } from "../../../services/httpClient";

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
  autofillFahrer: (selectedFahrerId: number) => void;
  autofillFahrzeug: (selectedFahrzeugId: number) => void;
};

type PassengerFormView = RideFormState["passengers"][number];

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
  const endTimeWasManuallyEdited = useRef(false);
  // The date field is empty for a moment while somebody types, for example after the 0 of 04.
  const lastDate = useRef("");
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

  // A dialog belongs to exactly one initiative. Closing it on a switch prevents
  // an already opened dialog from saving a driver or regular passenger selected
  // for the previous initiative.
  useEffect(() => {
    setIsRideDialogOpen(false);
    setRideInEditId(null);
    setRideFormsByType(createInitialRideForms());
    setRentalVehicleId(null);
    setRideSaveError(null);
  }, [selectedInitiativeId]);

  const visibleFahrzeuge = useMemo(() => {
    if (canManageInitiatives && selectedInitiativeId != null) {
      return fahrzeugListe.filter(
        (vehicle) => vehicle.initiativeId === selectedInitiativeId,
      );
    }

    return fahrzeugListe;
  }, [canManageInitiatives, fahrzeugListe, selectedInitiativeId]);

  const activeRideForm = useMemo(() => {
    if (!isRideFormType(rideType)) {
      return null;
    }

    return rideFormsByType[rideType];
  }, [rideFormsByType, rideType]);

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
      endTimeWasManuallyEdited.current = false;
      resetRideForms();
      resetRentalForm(dateValue);
      setRideFormsByType((currentState) => ({
        standard: { ...currentState.standard, date: dateValue, endDate: dateValue, fahrzeugId: initialVehicleId },
        theme: { ...currentState.theme, date: dateValue, endDate: dateValue, fahrzeugId: initialVehicleId },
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
      endTimeWasManuallyEdited.current = true;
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

      seededForms[rideFormKey] = {
        date: rideDateValue,
        endDate: ride.dateBis ? toDateInputValue(ride.dateBis) : rideDateValue,
        // Somebody who has been deactivated is not in the list, but stays in the ride until the field is emptied.
        driverName: ride.driverName || (ride.fahrerId ? "Fahrer nicht in der Liste" : ""),
        fahrerId: ride.fahrerId,
        fahrzeugId: ride.fahrzeugId,
        endTime: normalizePassengerText(ride.endTime).trim(),
        themeTitle: rideFormKey === "theme" ? ride.title : "",
        themeDestination,
        remarks: ride.remarks,
        passengers: passengersForEdit,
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

      if (
        !selectedFahrzeug ||
        currentRideForm.passengers.length >= selectedFahrzeug.kapazitaet
      ) {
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
        if (currentRideForm.date) lastDate.current = currentRideForm.date;
        const earliestPickupTime = currentRideForm.passengers
          .map((passenger) => passenger.time)
          .filter((time): time is string => /^\d{2}:\d{2}$/.test(time))
          .sort()[0];
        const defaultEnd = field === "date" && !endTimeWasManuallyEdited.current && earliestPickupTime
          ? calculateDefaultRideEnd(value, earliestPickupTime, defaultRideDurationMinutes)
          : null;

        return {
          ...currentState,
          [rideFormKey]: {
          ...currentRideForm,
          [field]: value,
          ...(field === "date" ? { endDate: moveDay(currentRideForm.endDate, currentRideForm.date || lastDate.current, value) } : {}),
          ...(defaultEnd ? { endDate: defaultEnd.date, endTime: defaultEnd.time } : {}),
          ...(field === "driverName" ? { fahrerId: null } : {}),
          ...(field === "endTime" || field === "endDate" ? (endTimeWasManuallyEdited.current = true, {}) : {}),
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
    [defaultRideDurationMinutes, rideType],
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
        const passengerValue = field === "time" && typeof value === "string"
          ? snapTimeToFiveMinuteStep(value)
          : value;
        const passengers = currentRideForm.passengers.map((passenger) =>
          passenger.id === passengerId
            ? { ...(field === "name" && typeof value === "string" ? renamePassenger(passenger, value) : passenger), [field]: passengerValue }
            : passenger,
        );
        const earliestPickupTime = passengers
          .map((passenger) => passenger.time)
          .filter((time): time is string => /^\d{2}:\d{2}$/.test(time))
          .sort()[0];
        const defaultEnd = field === "time" && !endTimeWasManuallyEdited.current && earliestPickupTime
          ? calculateDefaultRideEnd(currentRideForm.date, earliestPickupTime, defaultRideDurationMinutes)
          : null;

        return {
          ...currentState,
          [rideFormKey]: {
            ...currentRideForm,
            ...(defaultEnd ? { endDate: defaultEnd.date, endTime: defaultEnd.time } : {}),
            passengers,
          },
        };
      });
    },
    [defaultRideDurationMinutes, rideType],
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
    autofillFahrer,
    autofillFahrzeug,
  };
}
