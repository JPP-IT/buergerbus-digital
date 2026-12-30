import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type Dispatch,
  type SetStateAction,
} from "react";
import { snapTimeToFiveMinuteStep } from "../utils/timeUtils";
import { normalizePassengerText } from "../utils/rideDisplayUtils";
import {
  applyThemeDestinationToPassengers,
  changePassengerAddress,
  chooseFollowingDay,
  createEmptyPassenger,
  createInitialRideForms,
  setPassengerReturnTrip,
  toRentalForm,
  toRideForm,
} from "../utils/rideFormUtils";
import { mergeRentalForms, mergeRideForms, type RideMerge } from "../utils/rideMerge";
import type {
  FollowingDayTarget,
  RentalFormState,
  RideFormField,
  RideFormState,
  RideFormType,
  RideSeriesChange,
} from "../types/rideFormTypes";
import type { CalendarRide, RideHistoryEntry, RideStatus, RideType } from "../../../types/DashboardRide";
import type { Fahrgast } from "../../../types/Fahrgast";
import type { Fahrzeug } from "../../../types/Fahrzeug";
import type { FahrerListItem } from "../../../types/FahrerListItem";
import { toDateInputValue } from "../utils/dateUtils";
import { isDateValue } from "../utils/rideTimes";
import { moveDay, movePassenger as moveTo, renamePassenger, sortByPickupAgain } from "../utils/rideEditing";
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

// What the planner has to know because somebody else changed the ride meanwhile (F13). It belongs to the state of
// the ride the form is based on, and disappears with it.
export type RideChangeNotice = { ride: CalendarRide } & (
  // Nothing was saved. Only the current state helps now, so there is no way to save anyway.
  | { kind: "conflict"; message: string; changes: RideHistoryEntry[]; isDraft: boolean; error?: string }
  // The message is that of the refusal, where it was about another date of the series.
  | ({ kind: "reloaded"; message: string | null } & RideMergeResult)
  | { kind: "deleted" }
);

// The form it was found for: changed since then, there is something to save again.
export type RideMergeResult = Omit<RideMerge<unknown>, "form"> & { formKey: unknown };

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
  // The ride as it was when the form was opened: its version is the one that a change is based on.
  rideInEdit: CalendarRide | null;
  // Puts the own changes in the form on top of the current state of the ride, which it is based on from then on.
  mergeCurrentRide: (current: CalendarRide) => RideMergeResult | null;
  // Another number says that the form was closed or opened again, so an answer for it is out of date.
  getFormOpening: () => number;
  rideChangeNotice: RideChangeNotice | null;
  setRideChangeNotice: Dispatch<SetStateAction<RideChangeNotice | null>>;
  rideType: RideType;
  setRideType: (rideType: RideType) => void;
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
  // The index the passenger has afterwards.
  movePassenger: (passengerId: number, toIndex: number) => void;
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

const rentalKey = ({ name, dateFrom, dateTo, timeFrom, timeTo, vehicleId, remarks }: RentalFormState) =>
  JSON.stringify([name, dateFrom, dateTo, timeFrom, timeTo, vehicleId, remarks]);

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
  const [rideInEdit, setRideInEdit] = useState<CalendarRide | null>(null);
  // How the form of that ride opened, or what the own changes were applied to since then.
  const [savedRideForm, setSavedRideForm] = useState<RideFormState | null>(null);
  const formOpenings = useRef(0);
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
  const [changeNotice, setRideChangeNotice] = useState<RideChangeNotice | null>(null);

  // A dialog belongs to exactly one initiative. Closing it on a switch prevents
  // an already opened dialog from saving a driver or regular passenger selected
  // for the previous initiative.
  useEffect(() => {
    formOpenings.current += 1;
    setIsRideDialogOpen(false);
    setRideInEditId(null);
    setRideInEdit(null);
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
  const rentalForm: RentalFormState = {
    name: rentalName,
    remarks: rentalRemarks,
    dateFrom: rentalDateFrom,
    dateTo: rentalDateTo,
    timeFrom: rentalTimeFrom,
    timeTo: rentalTimeTo,
    vehicleId: rentalVehicleId,
  };
  const currentFormKey: unknown = rideType === "rental" ? rentalKey(rentalForm) : activeRideForm;
  const rideOverlapWarning = overlapWarning?.formKey === currentFormKey ? overlapWarning : null;
  const currentNotice = changeNotice && changeNotice.ride === rideInEdit ? changeNotice : null;
  // "Already saved" is only true until somebody types again.
  const rideChangeNotice = currentNotice?.kind === "reloaded" && currentNotice.formKey !== currentFormKey
    ? { ...currentNotice, hasOwnChanges: true }
    : currentNotice;

  const resetRideForms = useCallback(() => {
    setRideFormsByType(createInitialRideForms());
  }, []);

  const fillRentalForm = useCallback((form: RentalFormState) => {
    setRentalName(form.name);
    setRentalRemarks(form.remarks);
    setRentalDateFrom(form.dateFrom);
    setRentalDateTo(form.dateTo);
    rentalPeriod.current = { from: form.dateFrom, to: form.dateTo };
    setRentalTimeFrom(form.timeFrom);
    setRentalTimeTo(form.timeTo);
    setRentalVehicleId(form.vehicleId);
  }, []);

  const resetRentalForm = useCallback((dateValue: string) => {
    fillRentalForm({ name: "", remarks: "", dateFrom: dateValue, dateTo: dateValue, timeFrom: "", timeTo: "", vehicleId: null });
  }, [fillRentalForm]);

  const clearRideMessages = useCallback(() => {
    setRideSaveError(null);
    setRideOverlapWarning(null);
    setRideChangeNotice(null);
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

  // Another type starts with an empty form, but on the day that was chosen. A rental keeps its length.
  const changeRideType = (type: RideType) => {
    const date = activeRideForm ? activeRideForm.date : rentalDateFrom;
    if (type !== rideType && isDateValue(date)) {
      if (type === "rental") {
        fillRentalForm({ ...rentalForm, dateFrom: date, dateTo: moveDay(rentalDateTo, rentalDateFrom, date) });
      } else {
        setRideFormsByType((forms) => ({ ...forms, [type]: { ...forms[type], date } }));
      }
    }
    setRideType(type);
  };

  const openRideDialog = useCallback(
    (dateValue: string, initialVehicleId: number | null) => {
      formOpenings.current += 1;
      clearRideMessages();
      setRideInEditId(null);
      setRideInEdit(null);
      setRideType("standard");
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
    formOpenings.current += 1;
    clearRideMessages();
    setRideInEditId(null);
    setRideInEdit(null);
    setIsRideDialogOpen(false);
  }, [clearRideMessages]);

  const loadRideIntoDialog = useCallback(
    (ride: CalendarRide) => {
      formOpenings.current += 1;
      clearRideMessages();
      setRideInEditId(ride.id);
      setRideInEdit(ride);
      setRideType(ride.type);
      setIsRideDialogOpen(true);

      if (ride.type === "rental") {
        resetRideForms();
        fillRentalForm(toRentalForm(ride));
        return;
      }

      resetRentalForm(toDateInputValue(ride.date));
      const savedForm = toRideForm(ride);
      setSavedRideForm(savedForm);
      setRideFormsByType({ ...createInitialRideForms(), [ride.type]: savedForm });
    },
    [clearRideMessages, fillRentalForm, resetRentalForm, resetRideForms],
  );

  const mergeCurrentRide = (current: CalendarRide): RideMergeResult | null => {
    if (!rideInEdit) {
      return null;
    }

    setRideInEdit(current);
    if (rideType === "rental") {
      const { form, ...result } = mergeRentalForms(toRentalForm(rideInEdit), rentalForm, toRentalForm(current), visibleFahrzeuge);
      fillRentalForm(form);
      return { ...result, formKey: rentalKey(form) };
    }

    const { form, base, ...result } = mergeRideForms(
      savedRideForm ?? toRideForm(rideInEdit), rideFormsByType[rideType], toRideForm(current), rideType, visibleFahrzeuge,
    );
    setSavedRideForm(base);
    setRideFormsByType((forms) => ({ ...forms, [rideType]: form }));
    return { ...result, formKey: form };
  };

  const getFormOpening = useCallback(() => formOpenings.current, []);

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
          ...sortByPickupAgain(currentRideForm),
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

  const movePassenger = useCallback(
    (passengerId: number, toIndex: number) => {
      if (rideType === "rental") {
        return;
      }

      setRideFormsByType((currentState) => {
        const currentRideForm = currentState[rideType];
        const passengers = moveTo(currentRideForm.passengers, passengerId, toIndex);
        return passengers === currentRideForm.passengers
          ? currentState
          : { ...currentState, [rideType]: { ...currentRideForm, passengers, passengerOrder: "changed" } };
      });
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
        const isOtherPickup = field === "time"
          && currentRideForm.passengers.some(({ id, time }) => id === passengerId && time !== passengerValue);
        const passengers = currentRideForm.passengers.map((passenger) => {
          if (passenger.id !== passengerId) {
            return passenger;
          }

          if (field === "hasReturnTrip") {
            return setPassengerReturnTrip(passenger, Boolean(value));
          }

          if (field === "pickupAddress" || field === "destinationAddress") {
            return changePassengerAddress(passenger, field, String(value));
          }

          return {
            ...(field === "name" && typeof value === "string" ? renamePassenger(passenger, value) : passenger),
            [field]: passengerValue,
            // Entered by hand, so it is compared with the way there again.
            ...(field === "returnPickupAddress" || field === "returnDestinationAddress"
              ? { ownReturnAddresses: { ...passenger.ownReturnAddresses, [field]: false } }
              : {}),
          };
        });

        return {
          ...currentState,
          [rideFormKey]: {
            ...(isOtherPickup ? sortByPickupAgain(currentRideForm) : currentRideForm),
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
          target !== "rideEnd" && target.field === "time" ? sortByPickupAgain(currentState[rideFormKey]) : currentState[rideFormKey],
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
              ...changePassengerAddress(passenger, "pickupAddress", normalizePassengerText(selectedGuest.adresse)),
              sourceGuestId: selectedGuestId,
              saveAsGuest: false,
              name: `${normalizePassengerText(selectedGuest.vorname)} ${normalizePassengerText(selectedGuest.nachname)}`.trim(),
              phone: normalizePassengerText(selectedGuest.telefonnummer),
              festnetznummer: normalizePassengerText(selectedGuest.festnetznummer),
              handynummer: normalizePassengerText(selectedGuest.handynummer),
              hinweise: normalizePassengerText(selectedGuest.hinweise),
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
      // The first entry of the list, "Fahrzeug auswählen", has no id.
      const fahrzeugId = selectedFahrzeugId || null;

      if (fahrzeugId !== null && !visibleFahrzeuge.some((vehicle) => vehicle.id === fahrzeugId)) {
        return;
      }

      if (rideType === "rental") {
        setRentalVehicleId(fahrzeugId);
        return;
      }

      const rideFormKey: RideFormType =
        rideType === "theme" ? "theme" : "standard";

      setRideFormsByType((currentState) => ({
        ...currentState,
        [rideFormKey]: {
          ...currentState[rideFormKey],
          fahrzeugId,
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
    rideInEdit,
    mergeCurrentRide,
    getFormOpening,
    rideChangeNotice,
    setRideChangeNotice,
    rideType,
    setRideType: changeRideType,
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
    movePassenger,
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
