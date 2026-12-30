import type { Dispatch, SetStateAction } from "react";
import { Bus } from "lucide-react";

import { FiveMinuteTimeField } from "../FiveMinuteTimeField";

import { BlockedVehicleHint } from "../../../vehicles/components/BlockedVehicleHint";
import { toPeriod } from "../../../vehicles/blockedPeriods";
import { VehicleCountHint, VehicleOptions } from "./VehicleOptions";

import type { BlockedPeriod } from "../../../../types/BlockedPeriod";
import type { Fahrzeug } from "../../../../types/Fahrzeug";
import type { VehiclesState } from "../../hooks/useDashboardData";
import { NO_AUTOFILL } from "../../../../utils/autofill";

type RentalRideFormProps = {
  rentalName: string;
  setRentalName: Dispatch<SetStateAction<string>>;

  rentalVehicleId: number | null;
  visibleFahrzeuge: Fahrzeug[];
  vehiclesState: VehiclesState;
  blockedPeriods: BlockedPeriod[];
  autofillFahrzeug: (selectedFahrzeugId: number) => void;

  rentalDateFrom: string;
  setRentalDateFrom: (value: string) => void;

  rentalDateTo: string;
  setRentalDateTo: (value: string) => void;

  rentalTimeFrom: string;
  setRentalTimeFrom: Dispatch<SetStateAction<string>>;

  rentalTimeTo: string;
  setRentalTimeTo: Dispatch<SetStateAction<string>>;
};

export function RentalRideForm({
  rentalName,
  setRentalName,
  rentalVehicleId,
  visibleFahrzeuge,
  vehiclesState,
  blockedPeriods,
  autofillFahrzeug,
  rentalDateFrom,
  setRentalDateFrom,
  rentalDateTo,
  setRentalDateTo,
  rentalTimeFrom,
  setRentalTimeFrom,
  rentalTimeTo,
  setRentalTimeTo,
}: RentalRideFormProps) {
  const period = toPeriod(rentalDateFrom, rentalTimeFrom, rentalDateTo, rentalTimeTo);

  return (
    <div className="mt-6 rounded-2xl border border-[#0053a0]/25 bg-[#0053a0]/8 p-4">
      <label className="block text-sm font-semibold text-slate-700">
        Name
        <input
          type="text"
          autoComplete={NO_AUTOFILL}
          value={rentalName}
          onChange={(event) => setRentalName(event.target.value)}
          placeholder="Name der Vermietung"
          className="mt-2 w-full text-base font-normal rounded-xl border border-slate-300 bg-white px-4 py-3 text-slate-700 outline-none transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-4 focus:ring-[#0053a0]/15"
        />
      </label>

      <div className="mt-4">
        <label
          htmlFor="rental-vehicle"
          className="inline-flex items-center gap-2 text-sm font-semibold text-slate-700"
        >
          <Bus className="h-4 w-4 text-[#0053a0]" aria-hidden="true" />
          Fahrzeug
        </label>

        <select
          id="rental-vehicle"
          value={rentalVehicleId ?? ""}
          onChange={(event) => autofillFahrzeug(Number(event.target.value))}
          className="mt-2 h-12.5 w-full rounded-xl border border-slate-300 bg-white px-4 py-3 text-slate-700 outline-none transition focus:border-[#0053a0] focus:ring-4 focus:ring-[#0053a0]/15"
        >
          <option value="">Fahrzeug auswählen</option>

          <VehicleOptions vehicles={visibleFahrzeuge} blockedPeriods={blockedPeriods} period={period} />
        </select>
        <BlockedVehicleHint blocks={blockedPeriods} vehicleId={rentalVehicleId} period={period} />

        <VehicleCountHint count={visibleFahrzeuge.length} state={vehiclesState} />
      </div>

      <div className="mt-4 grid grid-cols-1 gap-3 sm:grid-cols-2">
        <label className="text-sm font-semibold text-slate-700">
          Datum von
          <input
            type="date"
            value={rentalDateFrom}
            onChange={(event) => setRentalDateFrom(event.target.value)}
            className="mt-2 w-full rounded-xl border border-slate-300 bg-white px-4 py-3 text-slate-700 outline-none"
          />
        </label>

        <label className="text-sm font-semibold text-slate-700">
          Datum bis
          <input
            type="date"
            value={rentalDateTo}
            onChange={(event) => setRentalDateTo(event.target.value)}
            className="mt-2 w-full rounded-xl border border-slate-300 bg-white px-4 py-3 text-slate-700 outline-none"
          />
        </label>

        <fieldset className="min-w-0">
          <legend className="text-sm font-semibold text-slate-700">Uhrzeit von</legend>
          <FiveMinuteTimeField
            value={rentalTimeFrom}
            label="Uhrzeit von"
            onChange={setRentalTimeFrom}
          />
        </fieldset>

        <fieldset className="min-w-0">
          <legend className="text-sm font-semibold text-slate-700">Uhrzeit bis</legend>
          <FiveMinuteTimeField
            value={rentalTimeTo}
            label="Uhrzeit bis"
            onChange={setRentalTimeTo}
          />
        </fieldset>
      </div>
    </div>
  );
}
