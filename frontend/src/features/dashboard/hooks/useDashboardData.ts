import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type Dispatch,
  type SetStateAction,
} from "react";
import { getFahrten } from "../../../services/fahrtApi";
import { getAllFahrer } from "../../../services/fahrerList";
import { getFahrgaeste } from "../../../services/fahrgastApi";
import { getFahrzeuge } from "../../../services/fahrzeugApi";
import { getInitiativen } from "../../../services/initiativeApi";
import {
  mapBackendRideToCalendarRide,
  type BackendFahrtDto,
} from "../../../services/dashboardState";
import type { FahrerListItem } from "../../../types/FahrerListItem";
import type { Fahrzeug } from "../../../types/Fahrzeug";
import type { Fahrgast } from "../../../types/Fahrgast";
import type { Initiative } from "../../../types/Initiative";
import type { CalendarRide } from "../../../types/DashboardRide";
import type { CalendarPeriod } from "../utils/calendarViewUtils";

type UseDashboardDataParams = {
  selectedInitiativeId: number | null;
  // The days on the screen. Only their rides are loaded.
  visiblePeriod: CalendarPeriod;
  canManageInitiatives: boolean;
  canManagePassengers: boolean;
  canViewRides: boolean;
  canViewDrivers: boolean;
};

// Without it, vehicles that are missing look like there are none.
export type VehiclesState = "loading" | "loaded" | "failed";

type UseDashboardDataResult = {
  calendarRides: CalendarRide[];
  setCalendarRides: Dispatch<SetStateAction<CalendarRide[]>>;
  fahrerListe: FahrerListItem[];
  hasFahrerError: boolean;
  fahrzeugListe: Fahrzeug[];
  vehiclesState: VehiclesState;
  initiativeListe: Initiative[];
  knownGuests: Fahrgast[];
  hasGuestsError: boolean;
  reloadGuests: () => Promise<void>;
  // The rides of the days on the screen are still on their way. Until then the calendar shows those it already has.
  isLoadingRides: boolean;
  // When the server answered with the rides on the screen.
  ridesLoadedAt: Date | null;
  ridesError: string | null;
  reloadFahrten: () => Promise<void>;
};

// What the calendar shows. Every change of it is a new object, also back to days that were shown before.
type RidesView = CalendarPeriod & { initiativeId: number | null };

type LoadedRides = { view: RidesView | null; rides: CalendarRide[]; at: Date | null };

const NO_RIDES: CalendarRide[] = [];

function mapRidesToCalendarRides(
  rides: BackendFahrtDto[],
  fahrerListe: FahrerListItem[],
) {
  return rides.map((dto) => mapBackendRideToCalendarRide(dto, fahrerListe));
}

export function useDashboardData({
  selectedInitiativeId,
  visiblePeriod: { from, to },
  canManageInitiatives,
  canManagePassengers,
  canViewRides,
  canViewDrivers,
}: UseDashboardDataParams): UseDashboardDataResult {
  const [loaded, setLoaded] = useState<LoadedRides>({ view: null, rides: NO_RIDES, at: null });
  const [failure, setFailure] = useState<{ view: RidesView; message: string } | null>(null);
  const [knownGuests, setKnownGuests] = useState<Fahrgast[]>([]);
  const [hasGuestsError, setHasGuestsError] = useState(false);
  const [fahrerListe, setFahrerListe] = useState<FahrerListItem[]>([]);
  const [hasFahrerError, setHasFahrerError] = useState(false);
  const [fahrzeugListe, setFahrzeugListe] = useState<Fahrzeug[]>([]);
  const [vehiclesState, setVehiclesState] = useState<VehiclesState>("loading");
  const [initiativeListe, setInitiativeListe] = useState<Initiative[]>([]);

  const canLoadRides = canViewRides && !(canManageInitiatives && selectedInitiativeId == null);
  const view = useMemo<RidesView | null>(
    () => (canLoadRides ? { initiativeId: selectedInitiativeId, from, to } : null),
    [canLoadRides, selectedInitiativeId, from, to],
  );

  const fahrerListeRef = useRef<FahrerListItem[]>([]);
  const fahrerLoadPromiseRef = useRef<Promise<FahrerListItem[]> | null>(null);
  // Several ticks in a row load the rides several times: an older answer that arrives last is dropped, otherwise
  // it would take back the newer tick on the screen. So are the rides of days or an initiative chosen before.
  const reloadCount = useRef(0);
  const shownReload = useRef(0);
  const shownView = useRef(view);
  const runningReloads = useRef(0);
  const guestsView = useMemo(
    () => (canManagePassengers && !(canManageInitiatives && selectedInitiativeId == null) ? { initiativeId: selectedInitiativeId } : null),
    [canManageInitiatives, canManagePassengers, selectedInitiativeId],
  );
  const shownGuestsView = useRef(guestsView);
  const guestLoads = useRef(0);

  useEffect(() => {
    fahrerListeRef.current = fahrerListe;
  }, [fahrerListe]);

  useEffect(() => {
    let isCancelled = false;

    async function loadFahrer() {
      setHasFahrerError(false);
      if (!canViewDrivers || (canManageInitiatives && selectedInitiativeId == null)) {
        setFahrerListe([]);
        return;
      }
      setFahrerListe([]);
      const loadPromise = getAllFahrer(selectedInitiativeId);
      fahrerLoadPromiseRef.current = loadPromise;

      try {
        const data = await loadPromise;

        if (!isCancelled) {
          fahrerListeRef.current = data;
          setFahrerListe(data);
        }
      } catch {
        if (!isCancelled) {
          fahrerListeRef.current = [];
          setFahrerListe([]);
          setHasFahrerError(true);
        }
      } finally {
        if (!isCancelled) {
          fahrerLoadPromiseRef.current = null;
        }
      }
    }

    void loadFahrer();

    return () => {
      isCancelled = true;
    };
  }, [canManageInitiatives, canViewDrivers, selectedInitiativeId]);

  // Loads the rides of what is on the screen now, not of what was there when the action began: saving a ride can
  // take the calendar to another month.
  const reloadFahrten = useCallback(async () => {
    const shown = shownView.current;
    if (!shown) {
      return;
    }

    const reload = ++reloadCount.current;
    const isOutdated = () => reload < shownReload.current || shown !== shownView.current;

    runningReloads.current += 1;
    try {
      // The names of the drivers belong to the rides, so both have to be there. They load at the same time.
      const [data] = await Promise.all([
        getFahrten(shown, shown.initiativeId),
        fahrerLoadPromiseRef.current?.catch(() => undefined),
      ]);
      if (isOutdated()) {
        return;
      }

      shownReload.current = reload;
      setLoaded({ view: shown, rides: mapRidesToCalendarRides(data, fahrerListeRef.current), at: new Date() });
    } catch (error) {
      // The failure of an outdated reload says nothing about what is on the screen.
      if (isOutdated()) {
        return;
      }

      setFailure({
        view: shown,
        message: error instanceof Error ? error.message : "Die Fahrten konnten nicht geladen werden.",
      });
      throw error;
    } finally {
      runningReloads.current -= 1;
    }
  }, []);

  // After the effect that loads the drivers, because the rides are shown together with their names.
  useEffect(() => {
    shownView.current = view;
    void reloadFahrten().catch(() => undefined);
  }, [reloadFahrten, view]);

  useEffect(() => {
    if (!canManageInitiatives) {
      return;
    }

    let isCancelled = false;

    async function loadInitiatives() {
      try {
        const data = await getInitiativen();

        if (!isCancelled) {
          setInitiativeListe(data);
        }
      } catch {
        if (!isCancelled) {
          setInitiativeListe([]);
        }
      }
    }

    void loadInitiatives();

    return () => {
      isCancelled = true;
    };
  }, [canManageInitiatives]);

  // Those of the initiative on the screen now, as with the rides. Meanwhile the ones known so far can be chosen.
  const reloadGuests = useCallback(async () => {
    const load = ++guestLoads.current;
    const shown = shownGuestsView.current;
    if (!shown) {
      return;
    }

    const guests = await getFahrgaeste(shown.initiativeId).catch(() => null);
    if (load !== guestLoads.current) {
      return;
    }

    setHasGuestsError(guests === null);
    if (guests) {
      setKnownGuests(guests.filter((guest) => guest.aktiv));
    }
  }, []);

  useEffect(() => {
    shownGuestsView.current = guestsView;
    setKnownGuests([]);
    setHasGuestsError(false);
    void reloadGuests();
  }, [guestsView, reloadGuests]);

  useEffect(() => {
    let isCancelled = false;

    async function loadFahrzeuge() {
      try {
        const data = await getFahrzeuge();

        if (!isCancelled) {
          setFahrzeugListe(data);
          setVehiclesState("loaded");
        }
      } catch {
        if (!isCancelled) {
          setFahrzeugListe([]);
          setVehiclesState("failed");
        }
      }
    }

    void loadFahrzeuge();

    return () => {
      isCancelled = true;
    };
  }, []);

  // A single ride as the server has just answered it is newer than a reload still on its way. That one is dropped,
  // and asked for again because of the other rides.
  const changeCalendarRides = useCallback((change: SetStateAction<CalendarRide[]>) => {
    // Saved before another initiative was selected.
    if (selectedInitiativeId !== shownView.current?.initiativeId) {
      return;
    }

    setLoaded((current) => ({ ...current, rides: typeof change === "function" ? change(current.rides) : change }));
    if (runningReloads.current > 0) {
      shownReload.current = reloadCount.current + 1;
      void reloadFahrten().catch(() => undefined);
    }
  }, [reloadFahrten, selectedInitiativeId]);

  const isLoaded = view !== null && loaded.view === view;
  // A failed reload of days that are on the screen leaves them there, the action that asked for it says so.
  const ridesError = !isLoaded && failure !== null && failure.view === view ? failure.message : null;
  // Rides of the days before stay while the next ones load, never those of another initiative. After an error none
  // are left: next to days without any, they would look like the whole plan.
  const isSameInitiative = view !== null && loaded.view?.initiativeId === view.initiativeId;

  return {
    calendarRides: isSameInitiative && ridesError === null ? loaded.rides : NO_RIDES,
    setCalendarRides: changeCalendarRides,
    fahrerListe,
    hasFahrerError,
    fahrzeugListe,
    vehiclesState,
    initiativeListe,
    knownGuests,
    hasGuestsError,
    reloadGuests,
    isLoadingRides: view !== null && !isLoaded && ridesError === null,
    ridesLoadedAt: isLoaded ? loaded.at : null,
    ridesError,
    reloadFahrten,
  };
}
