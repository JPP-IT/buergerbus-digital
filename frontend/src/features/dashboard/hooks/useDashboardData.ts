import {
  useCallback,
  useEffect,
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

type UseDashboardDataParams = {
  selectedInitiativeId: number | null;
  canManageInitiatives: boolean;
  canManagePassengers: boolean;
  canViewRides: boolean;
  canViewDrivers: boolean;
};

type UseDashboardDataResult = {
  calendarRides: CalendarRide[];
  setCalendarRides: Dispatch<SetStateAction<CalendarRide[]>>;
  fahrerListe: FahrerListItem[];
  hasFahrerError: boolean;
  fahrzeugListe: Fahrzeug[];
  initiativeListe: Initiative[];
  knownGuests: Fahrgast[];
  isDashboardHydrated: boolean;
  ridesError: string | null;
  reloadFahrten: () => Promise<void>;
};

function mapRidesToCalendarRides(
  rides: BackendFahrtDto[],
  fahrerListe: FahrerListItem[],
) {
  return rides.map((dto) => mapBackendRideToCalendarRide(dto, fahrerListe));
}

export function useDashboardData({
  selectedInitiativeId,
  canManageInitiatives,
  canManagePassengers,
  canViewRides,
  canViewDrivers,
}: UseDashboardDataParams): UseDashboardDataResult {
  const [calendarRides, setCalendarRides] = useState<CalendarRide[]>([]);
  const [knownGuests, setKnownGuests] = useState<Fahrgast[]>([]);
  const [fahrerListe, setFahrerListe] = useState<FahrerListItem[]>([]);
  const [hasFahrerError, setHasFahrerError] = useState(false);
  const [fahrzeugListe, setFahrzeugListe] = useState<Fahrzeug[]>([]);
  const [initiativeListe, setInitiativeListe] = useState<Initiative[]>([]);
  const [isDashboardHydrated, setIsDashboardHydrated] = useState(false);
  const [ridesError, setRidesError] = useState<string | null>(null);

  const fahrerListeRef = useRef<FahrerListItem[]>([]);
  const fahrerLoadPromiseRef = useRef<Promise<FahrerListItem[]> | null>(null);
  // Several ticks in a row load the rides several times: an older answer that arrives last is dropped, otherwise
  // it would take back the newer tick on the screen. So are the rides of an initiative chosen before.
  const reloadCount = useRef(0);
  const shownReload = useRef(0);
  const shownInitiativeId = useRef(selectedInitiativeId);
  const runningReloads = useRef(0);

  useEffect(() => {
    fahrerListeRef.current = fahrerListe;
  }, [fahrerListe]);

  useEffect(() => {
    shownInitiativeId.current = selectedInitiativeId;
  }, [selectedInitiativeId]);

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

  useEffect(() => {
    let isCancelled = false;

    async function hydrateRides() {
      try {
        setIsDashboardHydrated(false);
        setCalendarRides([]);
        setRidesError(null);

        if (!canViewRides || (canManageInitiatives && selectedInitiativeId == null)) {
          setIsDashboardHydrated(true);
          return;
        }

        if (fahrerLoadPromiseRef.current) {
          await fahrerLoadPromiseRef.current.catch(() => undefined);
        }

        const data = await getFahrten(selectedInitiativeId);

        if (!isCancelled) {
          setCalendarRides(
            mapRidesToCalendarRides(data, fahrerListeRef.current),
          );
          setIsDashboardHydrated(true);
        }
      } catch (error) {
        if (!isCancelled) {
          setCalendarRides([]);
          // An empty calendar would look as if nothing were planned.
          setRidesError(
            error instanceof Error
              ? error.message
              : "Die Fahrten konnten nicht geladen werden.",
          );
          setIsDashboardHydrated(true);
        }
      }
    }

    void hydrateRides();

    return () => {
      isCancelled = true;
    };
  }, [canManageInitiatives, canViewRides, selectedInitiativeId]);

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

  useEffect(() => {
    let isCancelled = false;

    async function loadKnownGuests() {
      if (!canManagePassengers) {
        setKnownGuests([]);
        return;
      }

      try {
        setKnownGuests([]);
        if (canManageInitiatives && selectedInitiativeId == null) {
          return;
        }

        const guests = await getFahrgaeste(selectedInitiativeId);

        if (!isCancelled) {
          setKnownGuests(guests.filter((guest) => guest.aktiv));
        }
      } catch {
        if (!isCancelled) {
          setKnownGuests([]);
        }
      }
    }

    void loadKnownGuests();

    return () => {
      isCancelled = true;
    };
  }, [canManageInitiatives, canManagePassengers, selectedInitiativeId]);

  useEffect(() => {
    let isCancelled = false;

    async function loadFahrzeuge() {
      try {
        const data = await getFahrzeuge();

        if (!isCancelled) {
          setFahrzeugListe(data);
        }
      } catch {
        if (!isCancelled) {
          setFahrzeugListe([]);
        }
      }
    }

    void loadFahrzeuge();

    return () => {
      isCancelled = true;
    };
  }, []);

  const reloadFahrten = useCallback(async () => {
    const reload = ++reloadCount.current;
    if (fahrerLoadPromiseRef.current) {
      await fahrerLoadPromiseRef.current.catch(() => undefined);
    }

    const isOutdated = () =>
      reload < shownReload.current || selectedInitiativeId !== shownInitiativeId.current;
    runningReloads.current += 1;
    // The failure of an outdated reload says nothing about what is on the screen.
    const data = await getFahrten(selectedInitiativeId).catch((error: unknown) => {
      if (isOutdated()) return null;
      throw error;
    }).finally(() => {
      runningReloads.current -= 1;
    });
    if (data === null || isOutdated()) {
      return;
    }

    shownReload.current = reload;
    setCalendarRides(mapRidesToCalendarRides(data, fahrerListeRef.current));
    setRidesError(null);
  }, [selectedInitiativeId]);

  // A single ride as the server has just answered it is newer than a reload still on its way. That one is dropped,
  // and asked for again because of the other rides.
  const changeCalendarRides = useCallback((change: SetStateAction<CalendarRide[]>) => {
    // Saved before another initiative was selected.
    if (selectedInitiativeId !== shownInitiativeId.current) {
      return;
    }

    setCalendarRides(change);
    if (runningReloads.current > 0) {
      shownReload.current = reloadCount.current + 1;
      void reloadFahrten().catch(() => undefined);
    }
  }, [reloadFahrten, selectedInitiativeId]);

  return {
    calendarRides,
    setCalendarRides: changeCalendarRides,
    fahrerListe,
    hasFahrerError,
    fahrzeugListe,
    initiativeListe,
    knownGuests,
    isDashboardHydrated,
    ridesError,
    reloadFahrten,
  };
}
