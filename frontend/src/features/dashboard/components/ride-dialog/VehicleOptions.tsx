import type { BlockedPeriod } from "../../../../types/BlockedPeriod";
import type { Fahrzeug } from "../../../../types/Fahrzeug";
import { describeAvailability, type Period } from "../../../vehicles/blockedPeriods";
import type { VehiclesState } from "../../hooks/useDashboardData";

type VehicleOptionsProps = { vehicles: Fahrzeug[]; blockedPeriods: BlockedPeriod[]; period: Period | null };

// A vehicle that is blocked at the time of the ride says so, but can still be chosen (F19).
export function VehicleOptions({ vehicles, blockedPeriods, period }: VehicleOptionsProps) {
  return vehicles.map((vehicle) => {
    const availability = describeAvailability(blockedPeriods, vehicle.id, period);
    return (
      <option key={vehicle.id} value={vehicle.id}>
        {vehicle.kennzeichen} – {vehicle.bezeichnung} – {vehicle.kapazitaet} Plätze{availability ? ` – ${availability}` : ""}
      </option>
    );
  });
}

// Why the list is empty: only a loaded one says that there is no vehicle.
export function VehicleCountHint({ count, state }: { count: number; state: VehiclesState }) {
  if (state === "failed") {
    return (
      <p role="alert" className="mt-2 text-sm font-semibold text-rose-700">
        Die Fahrzeuge konnten nicht geladen werden. Bitte die Seite neu laden.
      </p>
    );
  }
  if (state === "loading") return <p className="mt-2 text-sm text-slate-600">Die Fahrzeuge werden geladen …</p>;
  if (count === 0) return <p className="mt-2 text-sm text-amber-700">Kein Fahrzeug verfügbar.</p>;
  if (count === 1) return <p className="mt-2 text-sm text-emerald-700">Ein Fahrzeug wurde automatisch vorausgewählt.</p>;
  return null;
}
