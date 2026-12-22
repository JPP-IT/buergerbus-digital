import { Users } from "lucide-react";

import { PassengerRow } from "./PassengerRow";
import { getDepartureTime } from "../../utils/rideFormUtils";

import type { FollowingDayTarget, RideFormState } from "../../types/rideFormTypes";
import type { RideType } from "../../../../types/DashboardRide";
import type { Fahrgast } from "../../../../types/Fahrgast";
import type { Fahrzeug } from "../../../../types/Fahrzeug";
import type { Zieladresse } from "../../../../types/Zieladresse";

type PassengerForm = RideFormState["passengers"][number];

type UpdatePassengerField = (
  passengerId: number,
  field: keyof Omit<PassengerForm, "id" | "sourceGuestId" | "saveAsGuest">,
  value: string | boolean,
) => void;

type PassengerListProps = {
  rideType: RideType;
  activeRideForm: RideFormState | null;
  knownGuests: Fahrgast[];
  targetAddresses: Zieladresse[];

  selectedRideVehicle: Fahrzeug | null;

  updatePassengerField: UpdatePassengerField;
  autofillPassengerFromKnownGuest: (
    passengerId: number,
    selectedGuestId: number,
  ) => void;
  updatePassengerSaveAsGuest: (passengerId: number, value: boolean) => void;
  // The ride ends on the following day: every time of a passenger then offers the choice of its day.
  rideEndsOnFollowingDay: boolean;
  setFollowingDay: (target: FollowingDayTarget, onFollowingDay: boolean) => void;

  addPassengerField: () => void;
  removePassengerField: (passengerId: number) => void;
};

export function PassengerList({
  rideType,
  activeRideForm,
  knownGuests,
  targetAddresses,
  selectedRideVehicle,
  updatePassengerField,
  autofillPassengerFromKnownGuest,
  updatePassengerSaveAsGuest,
  rideEndsOnFollowingDay,
  setFollowingDay,
  addPassengerField,
  removePassengerField,
}: PassengerListProps) {
  const passengers = activeRideForm?.passengers ?? [];
  const departureTime = activeRideForm ? getDepartureTime(activeRideForm) : "";

  return (
    <div className="mt-6 rounded-2xl border border-slate-200 bg-slate-50/50 p-3">
      <div className="mb-3 flex flex-wrap items-center justify-between gap-3">
        <p className="inline-flex items-center gap-2 text-sm font-semibold text-slate-700">
          <Users className="h-4 w-4 text-[#0053a0]" aria-hidden="true" />
          Fahrgäste
        </p>
      </div>
      <p className="mb-3 text-sm text-slate-600">
        Ohne Ausstieg oder Termin bleibt der Sitz bis zur Rückfahrt bzw. bis
        zum Fahrtende belegt. Uhrzeiten vor der Abfahrt gelten als Folgetag.
      </p>

      <div className="space-y-3">
        {passengers.map((passenger, passengerIndex) => (
          <PassengerRow
            key={passenger.id}
            passenger={passenger}
            passengerIndex={passengerIndex}
            rideType={rideType}
            departureTime={departureTime}
            knownGuests={knownGuests}
            targetAddresses={targetAddresses}
            updatePassengerField={updatePassengerField}
            autofillPassengerFromKnownGuest={autofillPassengerFromKnownGuest}
            updatePassengerSaveAsGuest={updatePassengerSaveAsGuest}
            rideEndsOnFollowingDay={rideEndsOnFollowingDay}
            setFollowingDay={setFollowingDay}
            removePassengerField={removePassengerField}
          />
        ))}

        {passengers.length === 0 ? (
          <div className="rounded-xl border border-dashed border-slate-300 bg-slate-50 px-4 py-3 text-sm text-slate-500">
            Noch keine Fahrgäste hinzugefügt.
          </div>
        ) : null}
      </div>

      <div className="mt-3 flex justify-start">
        <button
          type="button"
          onClick={addPassengerField}
          disabled={selectedRideVehicle == null}
          className="rounded-xl bg-[#0053a0]/12 px-3 py-1.5 text-sm font-semibold text-[#0053a0] transition hover:bg-[#0053a0]/20 disabled:cursor-not-allowed disabled:opacity-50"
        >
          + Fahrgast hinzufügen
        </button>
      </div>
    </div>
  );
}
