import { useCallback, useEffect, useRef, useState } from "react";
import { getInitiativeSettings } from "../../../services/initiativeApi";

// Whether drivers take open rides of this initiative themselves (F18). Yes until the server says otherwise: it checks
// every single ride and says why it refuses one, so a setting that could not be loaded takes nothing away.
export function useDriversMayTakeRides(initiativeId: number | null) {
  const [assigningInitiativeId, setAssigningInitiativeId] = useState<number | null>(null);
  // An older answer that arrives last is dropped, also that of another initiative.
  const newestLoad = useRef(0);

  // The disposition can switch it while the calendar is open. If that cannot be asked, what was known stays.
  const reload = useCallback(async () => {
    const load = ++newestLoad.current;
    if (initiativeId === null) return;
    const settings = await getInitiativeSettings(initiativeId).catch(() => null);
    if (settings && load === newestLoad.current) {
      setAssigningInitiativeId(settings.fahrerDuerfenUebernehmen ? null : initiativeId);
    }
  }, [initiativeId]);

  useEffect(() => {
    void reload();
  }, [reload]);

  return { driversMayTakeRides: initiativeId === null || assigningInitiativeId !== initiativeId, reloadDriversMayTakeRides: reload };
}
