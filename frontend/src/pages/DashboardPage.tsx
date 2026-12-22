import { DayTimelineCalendar } from "../features/dashboard/components/DayTimelineCalendar";
import { MonthWeekCalendar } from "../features/dashboard/components/MonthWeekCalendar";
import { DashboardToolbar } from "../features/dashboard/components/DashboardToolbar";
import { DashboardHeader } from "../features/dashboard/components/DashboardHeader";
import { DayDialog } from "../features/dashboard/components/DayDialog";
import { RideDialog } from "../features/dashboard/components/RideDialog";
import { RentalRequestDialog } from "../features/rentals/components/RentalRequestDialog";
import { useDashboardCalendarModel } from "../features/dashboard/hooks/useDashboardCalendarModel";

import { useEffect, useMemo, useRef, useState } from "react";
import { useNavigate } from "react-router-dom";
import { useAuth } from "../context/AuthContext";
import { useInitiative } from "../context/InitiativeContext";
import { useDashboardData } from "../features/dashboard/hooks/useDashboardData";
import { useVehicleOccupancy } from "../features/dashboard/hooks/useVehicleOccupancy";
import { useDriverAbsences } from "../features/dashboard/hooks/useDriverAbsences";
import { findAbsencesOnDay, nameAbsences } from "../features/dashboard/utils/driverAbsences";
import { AbsencesNotLoaded } from "../features/dashboard/components/DriverAbsenceNotice";
import { useRideDialogState } from "../features/dashboard/hooks/useRideDialogState";
import { useRoleVisibility } from "../hooks/useRoleVisibility";
import { saveDashboardState } from "../services/dashboardState";
import { useCurrentDriverIdentity } from "../features/dashboard/hooks/useCurrentDriverIdentity";
import { useDashboardRideActions } from "../features/dashboard/hooks/useDashboardRideActions";
import {
  normalizeDate,
  addDays,
  addMonths,
  toDateInputValue,
} from "../features/dashboard/utils/dateUtils";
import { StatusLegend } from "../features/dashboard/components/StatusLegend";
import { VehicleLegend } from "../features/dashboard/components/VehicleLegend";
import ProtectedSideMenu from "../components/ProtectedSideMenu";
import { DashboardNotificationBanner } from "../features/dashboard/components/DashboardNotificationBanner";

import type { CalendarRide } from "../types/DashboardRide";
type DayRole = "dispo" | "fahrer";
type CalendarView = "Monat" | "Woche" | "Tag";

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
  const visibleTopFilters = !canViewRides
    ? []
    : isDisponent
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
  const [isRentalRequestOpen, setIsRentalRequestOpen] = useState(false);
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
  const [rideNotice, setRideNotice] = useState<string | null>(null);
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

  // Aktive Initiative für Admins / initiativeübergreifende Ansicht
  const { activeInitiativeId: selectedInitiativeId, setActiveInitiativeId: setSelectedInitiativeId } = useInitiative();

  // Lädt Fahrten, Fahrer, Fahrzeuge, Fahrgäste und Initiativen
  const {
    calendarRides,
    setCalendarRides,
    fahrerListe,
    hasFahrerError,
    fahrzeugListe,
    initiativeListe,
    knownGuests,
    isDashboardHydrated,
    ridesError,
    reloadFahrten,
  } = useDashboardData({
    selectedInitiativeId,
    canManageInitiatives,
    canManagePassengers,
    canViewRides,
    canViewDrivers,
  });

  // Gäste sehen statt der Fahrten nur, wann welches Fahrzeug belegt ist
  const { occupiedTimes, hasOccupancyError } = useVehicleOccupancy(
    !canViewRides,
    fahrzeugListe,
  );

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

  // Abwesende Fahrer werden im Kalender, im Tagesplan und in der Fahrerauswahl gekennzeichnet
  const { absences, hasAbsenceError } = useDriverAbsences(
    canViewDrivers && (!canManageInitiatives || selectedInitiativeId != null),
    selectedInitiativeId,
    isDayDialogOpen || isRideDialogOpen,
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

  // Aktueller Benutzer als Fahrer/Ersteller, inklusive normalisierter Namen für Filter
  const {
    currentDriverNames,
    currentDriverDisplayName,
    currentDriverIdentity,
    currentCreatorDisplayName,
  } = useCurrentDriverIdentity(currentUser);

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

    currentDriverIdentity,
    currentCreatorDisplayName,

    fahrerListe,
    reloadFahrten,

    canManageAsStaff: isAdmin || isDisponent,
    canSelfRegisterAsDriver: hasFahrerRole,
    setRideNotice,
  });

  // Admins bekommen automatisch eine Initiative vorausgewählt, falls noch keine gesetzt ist
  useEffect(() => {
    if (!canManageInitiatives) {
      return;
    }

    if (selectedInitiativeId == null && initiativeListe.length > 0) {
      setSelectedInitiativeId(initiativeListe[0].id);
    }
  }, [canManageInitiatives, initiativeListe, selectedInitiativeId, setSelectedInitiativeId]);

  // Persistiert lokalen Dashboard-Zustand, sobald die Backend-Daten geladen sind
  useEffect(() => {
    if (!isDashboardHydrated) {
      return;
    }

    const completedPassengerKeys = calendarRides.flatMap((ride) =>
      ride.passengers
        .filter((passenger) => passenger.istAbgehakt)
        .map((passenger) => `${ride.id}:${passenger.id}`),
    );

    void saveDashboardState({
      rides: calendarRides,
      completedPassengerKeys,
      nextRideId,
    });
  }, [calendarRides, isDashboardHydrated, nextRideId]);

  // Tagesdialog öffnen/schließen. Gäste kommen stattdessen in die Tagesansicht.
  function openDayDialog(date: Date) {
    if (!canViewRides) {
      setSelectedDate(normalizeDate(date));
      setCurrentMonth(new Date(date.getFullYear(), date.getMonth(), 1));
      setSelectedView("Tag");
      return;
    }

    setSelectedDate(normalizeDate(date));
    setIsDayDialogOpen(true);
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
  // geladen ist, bleibt der Tagesplan offen; eine überholte Antwort wird verworfen.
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
    setSelectedDate(normalizeDate(ride.date));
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

  // Seitennavigation
  function closeSideMenu() {
    setIsSideMenuOpen(false);
  }

  // Kalendernavigation: Monat, Woche oder Tag verschieben
  function shiftPeriod(amount: number) {
    if (selectedView === "Monat") {
      setCurrentMonth((current) => addMonths(current, amount));
      setSelectedDate((current) => addMonths(current, amount));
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
    currentDriverNames,
    currentMonth,
    selectedDate,
    selectedView,
  });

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

    if (isDisponent && selectedFilter === "Meine Fahrten") {
      setSelectedFilter("Alle Fahrten");
    }
  }, [canViewRides, isDisponent, selectedFilter]);

  // Tagesdialog automatisch zwischen Dispo- und Fahreransicht synchronisieren
  useEffect(() => {
    if (!hasDriverDayView && dayRole === "fahrer") {
      setDayRole("dispo");
      return;
    }

    if (isFahrer && hasDriverDayView && dayRole !== "fahrer") {
      setDayRole("fahrer");
    }
  }, [dayRole, hasDriverDayView, isFahrer]);

  return (
    <main className="min-h-screen overflow-x-hidden bg-slate-100 text-slate-900">
      <DashboardHeader
        visibleTopFilters={visibleTopFilters}
        selectedFilter={selectedFilter}
        setSelectedFilter={setSelectedFilter}
        canManageInitiatives={canManageInitiatives}
        selectedInitiativeId={selectedInitiativeId}
        setSelectedInitiativeId={setSelectedInitiativeId}
        initiativeListe={initiativeListe}
        openSideMenu={() => setIsSideMenuOpen(true)}
        openProfile={() => navigate(isGast ? "/dashboard" : "/profil")}
      />

      {/* Narrow margins on phones, so that a day of the month stays at least 44 px wide. */}
      <div className="p-1 sm:p-4 lg:p-6">
        <DashboardNotificationBanner />
        <section className="rounded-2xl border border-slate-200 bg-white p-2 shadow-sm sm:rounded-3xl sm:p-6 lg:p-8">
          <DashboardToolbar
            monthHeading={monthHeading}
            calendarViews={calendarViews}
            selectedView={selectedView}
            setSelectedView={setSelectedView}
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
          />
          {rideNotice ? (
            <div
              ref={rideNoticeRef}
              role="status"
              className="mt-4 flex items-start justify-between gap-3 rounded-2xl border border-amber-300 bg-amber-50 px-4 py-3 text-sm font-medium text-amber-950"
            >
              <p className="min-w-0">{rideNotice}</p>
              <button
                type="button"
                onClick={() => setRideNotice(null)}
                className="-my-2 -mr-2 inline-flex min-h-11 min-w-11 shrink-0 items-center justify-center rounded-xl font-semibold text-amber-900 transition hover:bg-amber-100"
                aria-label="Hinweis schließen"
              >
                OK
              </button>
            </div>
          ) : null}
          {ridesError ? (
            <p
              role="alert"
              className="mt-4 rounded-2xl border border-rose-200 bg-rose-50 px-4 py-3 text-sm font-semibold text-rose-700"
            >
              {ridesError}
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
          {selectedView === "Tag" ? (
            <DayTimelineCalendar
              selectedDate={selectedDate}
              selectedDayRides={selectedDayRides}
              absencesOfDay={absencesOfDay}
              openDayDialog={openDayDialog}
            />
          ) : (
            <MonthWeekCalendar
              activeCalendarDays={activeCalendarDays}
              selectedView={selectedView}
              selectedDate={selectedDate}
              ridesByDay={ridesByDay}
              absences={namedAbsences}
              openDayDialog={openDayDialog}
            />
          )}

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
          hasDriverDayView={hasDriverDayView}
          dayRole={dayRole}
          setDayRole={setDayRole}
          isFahrer={isFahrer}
          isRideCrudRestricted={isRideCrudRestricted}
          ridePendingDelete={ridePendingDelete}
          expandedRideIds={expandedRideIds}
          collapsedDriverRideIds={collapsedDriverRideIds}
          currentDriverDisplayName={currentDriverDisplayName}
          fahrzeugListe={fahrzeugListe}
          absences={absences}
          absencesOfDay={absencesOfDay}
          hasAbsenceError={hasAbsenceError}
          closeDayDialog={closeDayDialog}
          openRideDialogForSelection={openRideDialogForSelection}
          openEditRideDialog={openEditRideDialog}
          requestDeleteRide={requestDeleteRide}
          cancelDeleteRide={cancelDeleteRide}
          confirmDeleteRide={confirmDeleteRide}
          toggleRideExpanded={toggleRideExpanded}
          toggleDriverRideCollapsed={toggleDriverRideCollapsed}
          toggleDriverSelfAssignment={toggleDriverSelfAssignment}
          canToggleDriverAssignment={canToggleDriverAssignment}
          canManagePassengerChecks={canManagePassengerChecks}
          togglePassengerCompleted={togglePassengerCompleted}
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
        fahrerListe={fahrerListe}
        absences={absences}
        hasAbsenceError={hasAbsenceError}
        knownGuests={knownGuests}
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
        saveRide={saveRide}
        loadCurrentState={loadCurrentState}
      />
    </main>
  );
}

export default DashboardPage;
