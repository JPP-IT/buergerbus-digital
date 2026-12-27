import { useEffect, useState } from "react";
import { getInitiativeSettings } from "../../../services/initiativeApi";

// Whether drivers take open rides of this initiative themselves (F18). Yes until the server says otherwise: it checks
// every single ride and says why it refuses one, so a setting that could not be loaded takes nothing away.
export function useDriversMayTakeRides(initiativeId: number | null) {
  const [assigningInitiativeId, setAssigningInitiativeId] = useState<number | null>(null);

  useEffect(() => {
    if (initiativeId === null) return;
    let isCurrent = true;
    getInitiativeSettings(initiativeId)
      .then((settings) => {
        if (isCurrent) setAssigningInitiativeId(settings.fahrerDuerfenUebernehmen ? null : initiativeId);
      })
      .catch(() => undefined);
    return () => {
      isCurrent = false;
    };
  }, [initiativeId]);

  return initiativeId === null || assigningInitiativeId !== initiativeId;
}
