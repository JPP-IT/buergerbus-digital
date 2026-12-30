import { DayTimelineCalendar } from "../features/dashboard/components/DayTimelineCalendar";
import { MonthWeekCalendar } from "../features/dashboard/components/MonthWeekCalendar";
import { DashboardToolbar } from "../features/dashboard/components/DashboardToolbar";
import { DashboardHeader } from "../features/dashboard/components/DashboardHeader";
import { DayDialog } from "../features/dashboard/components/DayDialog";
import { DayPlan } from "../features/dashboard/components/DayPlan";
import { DayPlanPrintDialog } from "../features/dashboard/components/DayPlanPrintDialog";
import { RideDialog } from "../features/dashboard/components/RideDialog";
import { RentalRequestDialog } from "../features/rentals/components/RentalRequestDialog";
import { isShownByFilter, useDashboardCalendarModel } from "../features/dashboard/hooks/useDashboardCalendarModel";

import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { useNavigate } from "react-router-dom";
import { useAuth } from "../context/AuthContext";
import { useInitiative } from "../context/InitiativeContext";
import { useDashboardData } from "../features/dashboard/hooks/useDashboardData";
import { useVehicleOccupancy } from "../features/dashboard/hooks/useVehicleOccupancy";
import { useDriverAbsences } from "../features/dashboard/hooks/useDriverAbsences";
import { findAbsencesOnDay, nameAbsences } from "../features/dashboard/utils/driverAbsences";
import { AbsencesNotLoaded } from "../features/dashboard/components/DriverAbsenceNotice";
import { useBlockedPeriods } from "../features/vehicles/hooks/useBlockedPeriods";
import { getBlocksOfDay } from "../features/vehicles/blockedPeriods";
import { useRideDialogState } from "../features/dashboard/hooks/useRideDialogState";
import { useRoleVisibility } from "../hooks/useRoleVisibility";
import { useTargetAddresses } from "../features/targetAddresses/useTargetAddresses";
import { useDriversMayTakeRides } from "../features/dashboard/hooks/useDriversMayTakeRides";
import { normalizeErrorMessage, useDashboardRideActions, type DeleteScope } from "../features/dashboard/hooks/useDashboardRideActions";
import { NotFoundError } from "../services/fahrtApi";
import { downloadOwnRidesCalendar, downloadRideCalendar } from "../services/rideCalendarApi";
import {
  normalizeDate,
  addDays,
  addMonths,
  toDateInputValue,
  toDateKey,
} from "../features/dashboard/utils/dateUtils";
import { formatDialogHeading, getVisiblePeriod, type CalendarView } from "../features/dashboard/utils/calendarViewUtils";
import { buildDayPlan, getRidesOfDay } from "../features/dashboard/utils/dayPlan";
import { buildDriverDisplayName } from "../features/dashboard/utils/rideDisplayUtils";
import { isDeletedWith } from "../features/dashboard/utils/rideSeries";
import { CalendarLoadingNotice } from "../features/dashboard/components/CalendarLoadingNotice";
import { CalendarNotice, type RefusedAction } from "../features/dashboard/components/CalendarNotice";
import { StatusLegend } from "../features/dashboard/components/StatusLegend";
import { VehicleLegend } from "../features/dashboard/components/VehicleLegend";
import ProtectedSideMenu from "../components/ProtectedSideMenu";
import { DashboardNotificationBanner } from "../features/dashboard/components/DashboardNotificationBanner";

import type { CalendarRide } from "../types/DashboardRide";
type DayRole = "dispo" | "fahrer";
// A new ride that was refused is not in the calendar.
type Refusal = {
  action: RefusedAction;
  ride: CalendarRide | null;
  text: string;
  isDone?: (current: CalendarRide) => boolean;
  isDeleted?: boolean;
  // Of a form: what it wanted to save.
  content?: string;
};

const calendarViews: CalendarView[] = ["Monat", "Woche", "Tag"];

const topFilters = ["Offene Fahrten", "Meine Fahrten", "Alle Fahrten"];

function DashboardPage() {
  // Routing, Auth und Rollen
  const navigate = useNavigate();
  const { currentUser } = useAuth();
  const {
    canManageDataCrud,
    canManageInitiatives,
    canManagePassengers,
    canManageTargetAddresses,
    canViewRides,
    canViewDrivers,
    isAdmin,
    isDisponent,
    isFahrer,
    hasFahrerRole,
    isGast,
  } = useRoleVisibility();

  // Rollenabhängige UI-Regeln
  const isRideCrudRestricted = !canManageDataCrud;
  const hasOwnRides = !isDisponent || hasFahrerRole;
  const visibleTopFilters = !canViewRides
    ? []
    : !hasOwnRides
      ? topFilters.filter((filter) => filter !== "Meine Fahrten")
      : topFilters;

  // Kalender-Grunddatum
  const today = useMemo(() => normalizeDate(new Date()), []);

  // Lokaler UI-State für Filter, Kalenderansicht, Dialoge und Menü
  const [selectedFilter, setSelectedFilter] = useState("Alle Fahrten");
  const [selectedView, setSelectedView] = useState<CalendarView>("Monat");
  const [currentMonth, setCurrentMonth] = useState(
    new Date(today.getFullYear(), today.getMonth(), 1),
  );
  const [selectedDate, setSelectedDate] = useState(today);
  const [isSideMenuOpen, setIsSideMenuOpen] = useState(false);
  const [isDayDialogOpen, setIsDayDialogOpen] = useState(false);
  // Die Fahrt, für die der Tagesdialog geöffnet wurde
  const [dayDialogRideId, setDayDialogRideId] = useState<number | null>(null);
  const [isRentalRequestOpen, setIsRentalRequestOpen] = useState(false);
  const [isPrintOpen, setIsPrintOpen] = useState(false);
  const [dayRole, setDayRole] = useState<DayRole>("dispo");

  // Tagesdialog: Löschen, Aufklappen und Fahreransicht
  const [ridePendingDelete, setRidePendingDelete] =
    useState<CalendarRide | null>(null);
  const [expandedRideIds, setExpandedRideIds] = useState<number[]>([]);
  const [collapsedDriverRideIds, setCollapsedDriverRideIds] = useState<
    number[]
  >([]);

  // Lokale ID nur als Fallback für neue UI-Objekte, echte IDs kommen vom Backend
  const [nextRideId, setNextRideId] = useState(1);
  // Shown above the calendar after the ride dialog has closed, see useDashboardRideActions.
  const [shownNotice, setShownNotice] = useState<{
    text: string;
    savedRide: CalendarRide | null;
  } | null>(null);
  const rideNotice = shownNotice?.text ?? null;
  const setRideNotice = useCallback(
    (text: string | null) => setShownNotice(text === null ? null : { text, savedRide: null }),
    [],
  );
  const [isExportingOwnRides, setIsExportingOwnRides] = useState(false);
  // Counts the openings of the ride form and of the question whether to delete: an answer for "Bearbeiten" or
  // "Löschen" that arrives after the day was closed or another ride was opened is out of date and is dropped.
  const rideFormOpenings = useRef(0);
  // On a phone the page may be scrolled down to the day when the dialog closes: the notice comes into view.
  const rideNoticeRef = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (rideNotice) {
      rideNoticeRef.current?.scrollIntoView({ block: "nearest" });
    }
  }, [rideNotice]);
  // What the server refused after the day had been closed, such as "Anmelden" (F18): the newest answer for each ride,
  // and for its calendar file, so that none hides another.
  const [refusals, setRefusals] = useState<Refusal[]>([]);
  const refusalsRef = useRef<HTMLDivElement>(null);
  const hasUnseenRefusal = useRef(false);

  // Aktive Initiative für Admins / initiativeübergreifende Ansicht
  const { activeInitiativeId: selectedInitiativeId, setActiveInitiativeId: setSelectedInitiativeId } = useInitiative();

  // Fahrten und Belegung werden nur für die Tage geladen, die der Kalender zeigt
  const visiblePeriod = getVisiblePeriod(selectedView, currentMonth, selectedDate);

  // Lädt Fahrten, Fahrer, Fahrzeuge, Fahrgäste und Initiativen
  const {
    calendarRides,
    setCalendarRides,
    fahrerListe,
    hasFahrerError,
    fahrzeugListe,
    vehiclesState,
    initiativeListe,
    knownGuests,
    hasGuestsError,
    reloadGuests,
    isLoadingRides,
    ridesLoadedAt,
    ridesError,
    reloadFahrten,
  } = useDashboardData({
    selectedInitiativeId,
    visiblePeriod,
    canManageInitiatives,
    canManagePassengers,
    canViewRides,
    canViewDrivers,
  });
  const targetAddresses = useTargetAddresses(canManageTargetAddresses, selectedInitiativeId);

  // Gäste sehen statt der Fahrten nur, wann welches Fahrzeug belegt ist
  const { occupiedTimes, hasOccupancyError, isLoadingOccupancy } = useVehicleOccupancy(
    !canViewRides,
    fahrzeugListe,
    visiblePeriod,
  );

  // Gesperrte Fahrzeuge werden im Kalender und in der Fahrzeugauswahl gekennzeichnet (F19)
  const { blockedPeriods, blockedPeriodsError, reloadBlockedPeriods } = useBlockedPeriods(canViewRides);

  // Verwaltet den kompletten Zustand vom Fahrt-erstellen/-bearbeiten-Dialog
  const {
    rideInEditId,
    setRideInEditId,
    rideInEdit,
    mergeCurrentRide,
    getFormOpening,
    rideChangeNotice,
    setRideChangeNotice,
    isRideDialogOpen,
    setIsRideDialogOpen,
    rideType,
    setRideType,
    activeRideForm,
    rentalRemarks,
    setRentalRemarks,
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
    rideSaveError,
    setRideSaveError,
    rideOverlapWarning,
    setRideOverlapWarning,
    currentFormKey,
    defaultRideDurationMinutes,
    visibleFahrzeuge,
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
  } = useRideDialogState({
    initialDateValue: toDateInputValue(today),
    selectedInitiativeId,
    canManageInitiatives,
    knownGuests,
    fahrerListe,
    fahrzeugListe,
  });

  // Behind an open day nobody sees a refusal, and closing the day scrolls back to it. So this waits until then.
  const isRideOrDayOpen = isDayDialogOpen || isRideDialogOpen;
  useEffect(() => {
    if (hasUnseenRefusal.current && !isRideOrDayOpen) {
      hasUnseenRefusal.current = false;
      // Whoever has taken the ride meanwhile has nothing left to see there.
      if (refusals.length > 0) refusalsRef.current?.scrollIntoView({ block: "nearest" });
    }
  }, [refusals, isRideOrDayOpen]);

  // Abwesende Fahrer werden im Kalender, im Tagesdialog und in der Fahrerauswahl gekennzeichnet
  const { absences, hasAbsenceError } = useDriverAbsences(
    canViewDrivers && (!canManageInitiatives || selectedInitiativeId != null),
    selectedInitiativeId,
    isRideOrDayOpen,
  );
  const namedAbsences = useMemo(
    () => nameAbsences(absences, fahrerListe),
    [absences, fahrerListe],
  );
  const absencesOfDay = useMemo(
    () => findAbsencesOnDay(namedAbsences, selectedDate),
    [namedAbsences, selectedDate],
  );

  // Dynamischer Platzhaltertext je nach Fahrtart
  const remarksPlaceholder = useMemo(() => {
    if (rideType === "theme") {
      return "Zusätzliche Informationen zur Themenfahrt...";
    }

    if (rideType === "rental") {
      return "Bemerkungen zur Vermietung...";
    }

    return "Zusätzliche Informationen zur Fahrt...";
  }, [rideType]);

  const ownDriverId = currentUser?.fahrer?.id ?? null;
  const currentCreatorDisplayName = currentUser
    ? buildDriverDisplayName(currentUser.username, currentUser.email, currentUser.vorname ?? undefined, currentUser.nachname ?? undefined)
    : "";
  // The driver can also be changed in the form or by a colleague. Once the calendar shows the ride as the person wanted it,
  // the refusal is over for good, and so it is with the ride. Of a deleted series some dates can stay.
  const isOver = ({ ride, isDone, isDeleted }: Refusal) => {
    const current = calendarRides.find(({ id }) => id === ride?.id);
    return current ? isDone?.(current) : isDeleted;
  };
  if (refusals.some(isOver)) {
    setRefusals(refusals.filter((refusal) => !isOver(refusal)));
  }
  // The same with the ride that was just saved, once its day is loaded without it: somebody else has deleted or moved it.
  const savedRide = shownNotice?.savedRide;
  const savedRideDay = savedRide ? toDateKey(savedRide.date) : "";
  if (
    savedRide && ridesLoadedAt !== null && savedRideDay >= visiblePeriod.from && savedRideDay <= visiblePeriod.to
    && !calendarRides.some(({ id, date }) => id === savedRide.id && toDateKey(date) === savedRideDay)
  ) {
    setShownNotice(null);
  }
  // Only admins see the rides of another initiative. The server lets nobody take them or give them back.
  const isOwnInitiative = !canManageInitiatives || selectedInitiativeId === currentUser?.initiative?.id;
  const { driversMayTakeRides, reloadDriversMayTakeRides } = useDriversMayTakeRides(hasFahrerRole ? currentUser?.initiative?.id ?? null : null);

  // Eine Fahrt, die nach dem Speichern nicht zu sehen ist, soll nicht verloren wirken. Zu einer Vermietung springt
  // der Kalender von selbst. Ein anderer Hinweis bleibt stehen: Er kann hinter dem Formular angekommen sein.
  const tellWhereSavedRideIs = useCallback((ride: CalendarRide, seriesMessage: string | null = null) => {
    const isElsewhere = ride.type !== "rental" && toDateKey(ride.date) !== toDateKey(selectedDate);
    const parts = [
      isElsewhere ? `Die Fahrt steht am ${formatDialogHeading(ride.date)} im Kalender.` : null,
      isShownByFilter(ride, selectedFilter, ownDriverId)
        ? null
        : `Unter „${selectedFilter}“ ist ${isElsewhere ? "sie" : "die Fahrt"} nicht zu sehen.`,
    ].filter((part) => part !== null);
    if (parts.length > 0) {
      setShownNotice({ text: `${seriesMessage ?? "Gespeichert:"} ${parts.join(" ")}`, savedRide: seriesMessage === null ? ride : null });
    }
  }, [ownDriverId, selectedDate, selectedFilter]);
  const forgetDeletedRide = useCallback((deleted: CalendarRide, scope: DeleteScope) => {
    setShownNotice((current) => (current?.savedRide ? null : current));
    setRefusals((shown) => shown.map((refusal) => (refusal.ride && isDeletedWith(refusal.ride, deleted, scope) ? { ...refusal, isDeleted: true } : refusal)));
  }, []);
  // Once it has worked, the calendar no longer says that it was refused before.
  const forgetRefusal = useCallback((action: RefusedAction) => {
    setRefusals((shown) => shown.filter((refusal) => refusal.action !== action));
  }, []);
  // An earlier attempt can have been refused behind the form. If it wanted something else, that is still not saved.
  const forgetRefusalOfStored = useCallback((rideId: number, content: string) => {
    setRefusals((shown) => shown.filter((refusal) => refusal.action !== `form ${rideId}` || refusal.content !== content));
  }, []);
  const addRefusal = useCallback((added: Refusal) => {
    hasUnseenRefusal.current = true;
    setRefusals((shown) => [...shown.filter((refusal) => refusal.action !== added.action), added]);
  }, []);

  const {
    saveRide,
    loadCurrentRide,
    loadCurrentState,
    confirmDeleteRide,
    toggleDriverSelfAssignment,
    canToggleDriverAssignment,
    canManagePassengerChecks,
    togglePassengerCompleted,
  } = useDashboardRideActions({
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

    canManageAsStaff: isAdmin || isDisponent,
    canSelfRegisterAsDriver: hasFahrerRole && isOwnInitiative && driversMayTakeRides,
    setRideNotice,
    onRideSaved: tellWhereSavedRideIs,
    onRefusedAfterClosing: (action, ride, text, content) => addRefusal({ action, ride, text, content }),
    onChangeStored: forgetRefusalOfStored,
    onRideDeleted: forgetDeletedRide,
    onSelfAssignmentSaved: (rideId) => forgetRefusal(`drive ${rideId}`),
  });

  // Admins bekommen automatisch eine Initiative vorausgewählt, falls noch keine gesetzt ist oder es sie nicht mehr gibt
  useEffect(() => {
    if (!canManageInitiatives) {
      return;
    }

    if (initiativeListe.length > 0 && !initiativeListe.some(({ id }) => id === selectedInitiativeId)) {
      setSelectedInitiativeId(initiativeListe[0].id);
    }
  }, [canManageInitiatives, initiativeListe, selectedInitiativeId, setSelectedInitiativeId]);

  // Tagesdialog öffnen/schließen. Gäste kommen stattdessen in die Tagesansicht.
  function openDayDialog(date: Date, rideId: number | null = null) {
    if (!canViewRides) {
      setSelectedDate(normalizeDate(date));
      setCurrentMonth(new Date(date.getFullYear(), date.getMonth(), 1));
      setSelectedView("Tag");
      return;
    }

    setSelectedDate(normalizeDate(date));
    setDayDialogRideId(rideId);
    setIsDayDialogOpen(true);
    void reloadDriversMayTakeRides();
  }

  // Aus dem Tagesplan: der Tag öffnet sich mit dieser Fahrt aufgeklappt
  function openRideInDayDialog(rideId: number) {
    setExpandedRideIds([rideId]);
    setCollapsedDriverRideIds([rideId]);
    openDayDialog(selectedDate, rideId);
  }

  function closeDayDialog() {
    rideFormOpenings.current += 1;
    setRidePendingDelete(null);
    setExpandedRideIds([]);
    setCollapsedDriverRideIds([]);
    setIsDayDialogOpen(false);
  }

  // Fahrt-Dialog aus der aktuellen Kalenderauswahl öffnen
  function openRideDialogForSelection() {
    if (isRideCrudRestricted) {
      return;
    }

    const initialVehicleId =
      visibleFahrzeuge.length === 1 ? visibleFahrzeuge[0].id : null;
    rideFormOpenings.current += 1;
    setRideNotice(null);
    setIsDayDialogOpen(false);
    openRideDialog(toDateInputValue(selectedDate), initialVehicleId);
  }

  // Fahrer-Ansicht: Karten auf-/zuklappen
  function toggleRideExpanded(rideId: number) {
    setExpandedRideIds((current) =>
      current.includes(rideId)
        ? current.filter((id) => id !== rideId)
        : [...current, rideId],
    );
  }

  function toggleDriverRideCollapsed(rideId: number) {
    setCollapsedDriverRideIds((current) =>
      current.includes(rideId)
        ? current.filter((id) => id !== rideId)
        : [...current, rideId],
    );
  }

  // Fahrt bearbeiten oder löschen. Formular und Rückfrage starten mit dem aktuellen Stand der Fahrt. Bis er
  // geladen ist, bleibt der Tagesdialog offen; eine überholte Antwort wird verworfen.
  async function loadLatest(ride: CalendarRide): Promise<CalendarRide | null> {
    const opening = ++rideFormOpenings.current;
    const isOutdated = () => opening !== rideFormOpenings.current;
    try {
      const current = await loadCurrentRide(ride);
      return isOutdated() ? null : current;
    } catch (error) {
      if (isOutdated()) {
        return null;
      }
      throw error;
    }
  }

  async function openEditRideDialog(ride: CalendarRide) {
    if (isRideCrudRestricted) {
      return;
    }

    const current = await loadLatest(ride);
    if (!current) {
      return;
    }

    setRideNotice(null);
    forgetRefusal(`form ${ride.id}`);
    setIsDayDialogOpen(false);
    loadRideIntoDialog(current);
  }

  // Who asks to delete no longer waits for the ride that "Bearbeiten" is loading.
  async function requestDeleteRide(ride: CalendarRide) {
    if (isRideCrudRestricted) {
      return;
    }

    const current = await loadLatest(ride);
    if (current) {
      setRidePendingDelete(current);
    }
  }

  function cancelDeleteRide() {
    setRidePendingDelete(null);
  }

  // Eine Fahrt als Kalenderdatei (F11). Lehnt der Server ab, hat sich die Fahrt inzwischen geändert.
  async function exportRide(ride: CalendarRide) {
    try {
      await downloadRideCalendar(ride.id);
      forgetRefusal(`file ${ride.id}`);
    } catch (error) {
      if (error instanceof NotFoundError) {
        forgetDeletedRide(ride, "single");
      }
      await reloadFahrten().catch(() => undefined);
      throw error;
    }
  }

  // Eigene Fahrten ab heute als Kalenderdatei (F11)
  async function exportOwnRides() {
    if (isExportingOwnRides) {
      return;
    }

    setIsExportingOwnRides(true);
    setRideNotice(null);
    try {
      setRideNotice(
        await downloadOwnRidesCalendar()
          ? "Die Kalenderdatei mit deinen Fahrten ab heute ist heruntergeladen. Öffne sie, um die Termine in deinen Kalender zu übernehmen."
          : "Du bist ab heute für keine Fahrt eingetragen.",
      );
    } catch (error) {
      setRideNotice(normalizeErrorMessage(error));
    } finally {
      setIsExportingOwnRides(false);
    }
  }

  // Seitennavigation
  function closeSideMenu() {
    setIsSideMenuOpen(false);
  }

  // Ein angeklickter Tag kann am Rand des Monats liegen und zum Nachbarmonat gehören: der Monat, zu dem es
  // zurückgeht, ist der des gewählten Tages.
  function changeView(view: CalendarView) {
    if (view !== selectedView) {
      setCurrentMonth(new Date(selectedDate.getFullYear(), selectedDate.getMonth(), 1));
      setSelectedView(view);
    }
  }

  // Kalendernavigation: Monat, Woche oder Tag verschieben
  function shiftPeriod(amount: number) {
    if (selectedView === "Monat") {
      const month = addMonths(currentMonth, amount);
      setCurrentMonth(month);
      // Der gewählte Tag kann am Rand liegen und zum Nachbarmonat gehören: Er kommt in den gezeigten Monat.
      setSelectedDate((current) => addMonths(current, (month.getFullYear() - current.getFullYear()) * 12 + month.getMonth() - current.getMonth()));
      return;
    }

    if (selectedView === "Woche") {
      setSelectedDate((current) => {
        const nextDate = addDays(current, amount * 7);
        setCurrentMonth(
          new Date(nextDate.getFullYear(), nextDate.getMonth(), 1),
        );
        return nextDate;
      });
      return;
    }

    setSelectedDate((current) => {
      const nextDate = addDays(current, amount);
      setCurrentMonth(new Date(nextDate.getFullYear(), nextDate.getMonth(), 1));
      return nextDate;
    });
  }

  // Bereitet alle Kalenderdaten für Monats-, Wochen- und Tagesansicht auf
  const {
    ridesByDay,
    activeCalendarDays,
    monthHeading,
    dialogHeading,
    selectedDayRides,
    hasDriverDayView,
  } = useDashboardCalendarModel({
    calendarRides: canViewRides ? calendarRides : occupiedTimes,
    selectedFilter,
    ownDriverId,
    currentMonth,
    selectedDate,
    selectedView,
  });

  const isLoadingCalendar = isLoadingRides || isLoadingOccupancy;
  // Ein Tag, dessen Fahrten noch fehlen, ist nicht frei
  const ridesNotice = isLoadingRides
    ? "Die Fahrten werden geladen …"
    : ridesError
      ? "Die Fahrten konnten nicht geladen werden."
      : null;

  // Tagesplan: alle Angaben zu den Fahrten des Tages, ohne sie zu öffnen. Gäste sehen nur die Belegung.
  const hasDayPlan = selectedView === "Tag" && canViewRides && ridesError === null;
  const dayPlan = useMemo(
    () => (hasDayPlan ? buildDayPlan(selectedDayRides, fahrzeugListe, blockedPeriods, selectedDate) : []),
    [blockedPeriods, fahrzeugListe, hasDayPlan, selectedDate, selectedDayRides],
  );
  const dayPlanEmptyText = ridesNotice
    ?? (selectedFilter === "Alle Fahrten"
      ? "An diesem Tag ist keine Fahrt geplant."
      : `Unter „${selectedFilter}“ gibt es an diesem Tag keine Fahrt.`);
  // Sonst stünde der Druckdialog nach einem Ladefehler beim nächsten Tag von selbst wieder da
  if (isPrintOpen && !hasDayPlan) {
    setIsPrintOpen(false);
  }
  const getDayBlocks = (day: Date) => getBlocksOfDay(blockedPeriods, visibleFahrzeuge, day);

  // Aktuelles Fahrzeug für den Fahrt-Dialog
  const selectedRideVehicle = useMemo(
    () =>
      activeRideForm == null
        ? null
        : (visibleFahrzeuge.find(
            (vehicle) => vehicle.id === activeRideForm.fahrzeugId,
          ) ?? null),
    [activeRideForm, visibleFahrzeuge],
  );

  // Filter korrigieren, wenn Rolle keine bestimmte Ansicht nutzen darf
  useEffect(() => {
    if (!canViewRides && selectedFilter !== "Alle Fahrten") {
      setSelectedFilter("Alle Fahrten");
      return;
    }

    if (!hasOwnRides && selectedFilter === "Meine Fahrten") {
      setSelectedFilter("Alle Fahrten");
    }
  }, [canViewRides, hasOwnRides, selectedFilter]);

  // Wer disponiert und fährt, beginnt nach einem Tag ohne Fahrten wieder mit der Dispoansicht. Beim Laden ist ein Tag
  // kurz leer, die gewählte Ansicht bleibt.
  useEffect(() => {
    if (!hasDriverDayView && !isLoadingRides && dayRole === "fahrer") {
      setDayRole("dispo");
    }
  }, [dayRole, hasDriverDayView, isLoadingRides]);

  return (
    <main className="min-h-screen overflow-x-hidden bg-slate-100 text-slate-900">
      <DashboardHeader
        visibleTopFilters={visibleTopFilters}
        selectedFilter={selectedFilter}
        setSelectedFilter={setSelectedFilter}
        canManageInitiatives={canManageInitiatives}
        selectedInitiativeId={selectedInitiativeId}
        setSelectedInitiativeId={(initiativeId) => {
          setRideNotice(null);
          setRefusals([]);
          setSelectedInitiativeId(initiativeId);
        }}
        initiativeListe={initiativeListe}
        openSideMenu={() => setIsSideMenuOpen(true)}
        openProfile={isGast ? undefined : () => navigate("/profil")}
      />

      {/* Narrow margins on phones, so that a day of the month stays at least 44 px wide. */}
      <div className="p-1 sm:p-4 lg:p-6">
        <DashboardNotificationBanner />
        <section className="rounded-2xl border border-slate-200 bg-white p-2 shadow-sm sm:rounded-3xl sm:p-6 lg:p-8">
          <DashboardToolbar
            monthHeading={monthHeading}
            calendarViews={calendarViews}
            selectedView={selectedView}
            setSelectedView={changeView}
            shiftPeriod={shiftPeriod}
            isRideCrudRestricted={isRideCrudRestricted}
            openRideDialogForSelection={openRideDialogForSelection}
            openRentalRequest={
              isGast
                ? () => {
                    setRideNotice(null);
                    setIsRentalRequestOpen(true);
                  }
                : undefined
            }
            exportOwnRides={hasFahrerRole ? () => void exportOwnRides() : undefined}
            isExportingOwnRides={isExportingOwnRides}
          />
          <div role="status">
            {rideNotice ? (
              <CalendarNotice ref={rideNoticeRef} message={rideNotice} onClose={() => setRideNotice(null)} />
            ) : null}
          </div>
          {/* Only the new one is told, not all of them once more. */}
          <div ref={refusalsRef} role="status" aria-atomic="false">
            {refusals.map(({ action, text }) => (
              <CalendarNotice key={action} message={text} onClose={() => forgetRefusal(action)} />
            ))}
          </div>
          {ridesError ? (
            <p
              role="alert"
              className="mt-4 rounded-2xl border border-rose-200 bg-rose-50 px-4 py-3 text-sm font-semibold text-rose-700"
            >
              {ridesError}
            </p>
          ) : null}
          {hasFahrerError && hasFahrerRole ? (
            <p
              role="alert"
              className="mt-4 rounded-2xl border border-rose-200 bg-rose-50 px-4 py-3 text-sm font-semibold text-rose-700"
            >
              Die Angaben zu den Fahrern konnten nicht geladen werden. Deshalb
              fehlen im Kalender Namen und Abwesenheiten. Bitte die Seite neu
              laden.
            </p>
          ) : null}
          {blockedPeriodsError ? (
            <p
              role="alert"
              className="mt-4 rounded-2xl border border-rose-200 bg-rose-50 px-4 py-3 text-sm font-semibold text-rose-700"
            >
              {blockedPeriodsError}
            </p>
          ) : null}
          {hasOccupancyError ? (
            <p
              role="alert"
              className="mt-4 rounded-2xl border border-rose-200 bg-rose-50 px-4 py-3 text-sm font-semibold text-rose-700"
            >
              Die Belegung konnte nicht geladen werden. Bitte die Seite neu
              laden.
            </p>
          ) : null}
          <div className="relative" aria-busy={isLoadingCalendar}>
            <CalendarLoadingNotice isLoading={isLoadingCalendar} />
            {selectedView === "Tag" ? (
              <div className={hasDayPlan ? "xl:grid xl:grid-cols-[minmax(0,4fr)_minmax(0,5fr)] xl:items-start xl:gap-6" : undefined}>
                <DayTimelineCalendar
                  selectedDate={selectedDate}
                  selectedDayRides={selectedDayRides}
                  absencesOfDay={absencesOfDay}
                  dayBlocks={getDayBlocks(selectedDate)}
                  openDayDialog={openDayDialog}
                  isBesidePlan={hasDayPlan}
                />
                {hasDayPlan ? (
                  <DayPlan
                    plan={dayPlan}
                    emptyText={dayPlanEmptyText}
                    openRide={openRideInDayDialog}
                    openPrint={() => setIsPrintOpen(true)}
                  />
                ) : null}
              </div>
            ) : (
              <MonthWeekCalendar
                activeCalendarDays={activeCalendarDays}
                selectedView={selectedView}
                selectedDate={selectedDate}
                ridesByDay={ridesByDay}
                getDayBlocks={getDayBlocks}
                absences={namedAbsences}
                isIncomplete={isLoadingCalendar || ridesError !== null || hasOccupancyError}
                openDayDialog={openDayDialog}
              />
            )}
          </div>

          {(hasAbsenceError || hasFahrerError) && !isFahrer ? (
            <AbsencesNotLoaded className="mt-4">Im Kalender fehlen sie deshalb.</AbsencesNotLoaded>
          ) : null}

          {canViewRides ? (
            <StatusLegend isFahrer={isFahrer} />
          ) : (
            <VehicleLegend vehicles={fahrzeugListe} />
          )}
        </section>
      </div>

      <ProtectedSideMenu
        isOpen={isSideMenuOpen}
        onClose={closeSideMenu}
      />

      {!isGast && isDayDialogOpen ? (
        <DayDialog
          dialogHeading={dialogHeading}
          selectedDayRides={selectedDayRides}
          ridesNotice={ridesNotice}
          initialRideId={dayDialogRideId}
          hasDriverDayView={hasDriverDayView}
          // Never the other view for a driver, not even at first: its buttons change rides, which the server refuses.
          dayRole={isFahrer ? "fahrer" : dayRole}
          setDayRole={setDayRole}
          isFahrer={isFahrer}
          isRideCrudRestricted={isRideCrudRestricted}
          ridePendingDelete={ridePendingDelete}
          expandedRideIds={expandedRideIds}
          collapsedDriverRideIds={collapsedDriverRideIds}
          ownDriverId={ownDriverId}
          fahrzeugListe={fahrzeugListe}
          absences={absences}
          absencesOfDay={absencesOfDay}
          hasAbsenceError={hasAbsenceError}
          blockedPeriods={blockedPeriods}
          dayBlocks={getDayBlocks(selectedDate)}
          closeDayDialog={closeDayDialog}
          openRideDialogForSelection={openRideDialogForSelection}
          openEditRideDialog={openEditRideDialog}
          requestDeleteRide={requestDeleteRide}
          cancelDeleteRide={cancelDeleteRide}
          confirmDeleteRide={confirmDeleteRide}
          exportRide={exportRide}
          toggleRideExpanded={toggleRideExpanded}
          toggleDriverRideCollapsed={toggleDriverRideCollapsed}
          toggleDriverSelfAssignment={toggleDriverSelfAssignment}
          onRefusedAfterClosing={(action, ride, text, isDone) => addRefusal({ action, ride, text, isDone })}
          canToggleDriverAssignment={canToggleDriverAssignment}
          isAssignedByDisposition={isOwnInitiative && !driversMayTakeRides}
          canManagePassengerChecks={canManagePassengerChecks}
          togglePassengerCompleted={togglePassengerCompleted}
        />
      ) : null}
      {hasDayPlan && isPrintOpen ? (
        <DayPlanPrintDialog
          day={selectedDate}
          dayRides={getRidesOfDay(calendarRides, selectedDate)}
          vehicles={fahrzeugListe}
          blockedPeriods={blockedPeriods}
          isPlanner={canManageDataCrud}
          initiativeName={
            (canManageInitiatives
              ? initiativeListe.find((initiative) => initiative.id === selectedInitiativeId)?.name
              : currentUser?.initiative?.name) ?? ""
          }
          loadedAt={ridesLoadedAt}
          reloadRides={reloadFahrten}
          reloadBlockedPeriods={reloadBlockedPeriods}
          onClose={() => setIsPrintOpen(false)}
        />
      ) : null}
      {isRentalRequestOpen ? (
        <RentalRequestDialog
          initialDate={selectedDate}
          onClose={() => setIsRentalRequestOpen(false)}
          onSent={() => {
            setIsRentalRequestOpen(false);
            setRideNotice(
              "Deine Mietanfrage ist eingegangen. Du bekommst eine E-Mail, sobald darüber entschieden ist. Den Stand siehst du in der Navigation unter „Meine Mietanfragen“.",
            );
          }}
        />
      ) : null}
      <RideDialog
        isOpen={isRideDialogOpen}
        isRideCrudRestricted={isRideCrudRestricted}
        rideInEditId={rideInEditId}
        dialogHeading={dialogHeading}
        rideType={rideType}
        setRideType={setRideType}
        activeRideForm={activeRideForm}
        rideSaveError={rideSaveError}
        rideOverlapWarning={rideOverlapWarning}
        rideChangeNotice={rideChangeNotice}
        closeRideDialog={closeRideDialog}
        visibleFahrzeuge={visibleFahrzeuge}
        vehiclesState={vehiclesState}
        blockedPeriods={blockedPeriods}
        fahrerListe={fahrerListe}
        hasDriverError={hasFahrerError}
        absences={absences}
        hasAbsenceError={hasAbsenceError}
        knownGuests={knownGuests}
        hasGuestsError={hasGuestsError}
        targetAddresses={targetAddresses}
        rentalName={rentalName}
        setRentalName={setRentalName}
        rentalDateFrom={rentalDateFrom}
        setRentalDateFrom={setRentalDateFrom}
        rentalDateTo={rentalDateTo}
        setRentalDateTo={setRentalDateTo}
        rentalTimeFrom={rentalTimeFrom}
        setRentalTimeFrom={setRentalTimeFrom}
        rentalTimeTo={rentalTimeTo}
        setRentalTimeTo={setRentalTimeTo}
        rentalVehicleId={rentalVehicleId}
        rentalRemarks={rentalRemarks}
        setRentalRemarks={setRentalRemarks}
        remarksPlaceholder={remarksPlaceholder}
        selectedRideVehicle={selectedRideVehicle}
        defaultRideDurationMinutes={defaultRideDurationMinutes}
        updateRideField={updateRideField}
        updatePassengerField={updatePassengerField}
        autofillPassengerFromKnownGuest={autofillPassengerFromKnownGuest}
        updatePassengerSaveAsGuest={updatePassengerSaveAsGuest}
        setFollowingDay={setFollowingDay}
        updateRideSeries={updateRideSeries}
        autofillFahrer={autofillFahrer}
        autofillFahrzeug={autofillFahrzeug}
        addPassengerField={addPassengerField}
        removePassengerField={removePassengerField}
        movePassenger={movePassenger}
        saveRide={saveRide}
        loadCurrentState={loadCurrentState}
      />
    </main>
  );
}

export default DashboardPage;
