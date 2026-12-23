import type { BlockedPeriod } from "../../../../types/BlockedPeriod";
import type { Fahrzeug } from "../../../../types/Fahrzeug";
import { describeAvailability, type Period } from "../../../vehicles/blockedPeriods";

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
