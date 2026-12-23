import type { MouseEvent } from "react";
import { ArrowDown, ArrowUp, GripVertical, Trash2, Undo2 } from "lucide-react";

import { TargetAddressInput } from "../../../targetAddresses/components/TargetAddressInput";
import { FiveMinuteTimeField } from "../FiveMinuteTimeField";
import { isPassengerTimeOnFollowingDay } from "../../utils/rideFormUtils";
import { isTimeValue } from "../../utils/rideTimes";
import { NO_AUTOFILL } from "../../../../utils/autofill";

import type { FollowingDayTarget, RideFormState } from "../../types/rideFormTypes";
import type { PassengerTimeField, RideType } from "../../../../types/DashboardRide";
import type { Fahrgast } from "../../../../types/Fahrgast";
import type { Zieladresse } from "../../../../types/Zieladresse";

type PassengerForm = RideFormState["passengers"][number];

type UpdatePassengerField = (
  passengerId: number,
  field: keyof Omit<PassengerForm, "id" | "sourceGuestId" | "saveAsGuest">,
  value: string | boolean,
) => void;

// Moving a passenger within the ride (F07).
export type PassengerSorting = {
  isFirst: boolean;
  isLast: boolean;
  isDragged: boolean;
  isDropTarget: boolean;
  move: (direction: "up" | "down", event: MouseEvent) => void;
  startDragging: () => void;
  dragOver?: () => void;
  stopDragging: () => void;
};

type PassengerRowProps = {
  passenger: PassengerForm;
  passengerIndex: number;
  rideType: RideType;
  // Abfahrt of the ride: a time before it may be on the following day.
  departureTime: string;
  rideEndsOnFollowingDay: boolean;
  setFollowingDay: (target: FollowingDayTarget, onFollowingDay: boolean) => void;
  knownGuests: Fahrgast[];
  targetAddresses: Zieladresse[];
  updatePassengerField: UpdatePassengerField;
  autofillPassengerFromKnownGuest: (
    passengerId: number,
    selectedGuestId: number,
  ) => void;
  updatePassengerSaveAsGuest: (passengerId: number, value: boolean) => void;
  removePassengerField: (passengerId: number) => void;
  // Null for the only passenger of a ride.
  sorting: PassengerSorting | null;
};

const timeFieldClassName = "w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-slate-700 outline-none";
const textFieldClassName = "w-full rounded-xl border border-slate-300 bg-white px-4 py-2.5 text-slate-700 outline-none transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15";

export function PassengerRow({
  passenger,
  passengerIndex,
  rideType,
  departureTime,
  rideEndsOnFollowingDay,
  setFollowingDay,
  knownGuests,
  targetAddresses,
  updatePassengerField,
  autofillPassengerFromKnownGuest,
  updatePassengerSaveAsGuest,
  removePassengerField,
  sorting,
}: PassengerRowProps) {
  const passengerName = passenger.name ?? "";
  const passengerSearchQuery = passengerName.trim().toLowerCase();

  const matchingGuests =
    passengerSearchQuery.length > 0
      ? knownGuests
          .filter((guest) => guest.aktiv)
          .filter((guest) => {
            const searchable =
              `${guest.vorname ?? ""} ${guest.nachname ?? ""} ${guest.adresse ?? ""} ${guest.telefonnummer ?? ""} ${guest.festnetznummer ?? ""} ${guest.handynummer ?? ""} ${guest.hinweise ?? ""}`.toLowerCase();

            return searchable.includes(passengerSearchQuery);
          })
          .slice(0, 6)
      : [];

  // The day of a time can be chosen once the ride runs into the following day; the box is ticked for a time
  // after midnight.
  function renderFollowingDayChoice(field: PassengerTimeField, ariaLabel: string) {
    const onFollowingDay = isPassengerTimeOnFollowingDay(passenger, field, departureTime);
    const offersChoice = isTimeValue(passenger[field]) &&
      (onFollowingDay || passenger.followingDay?.[field] !== undefined || rideEndsOnFollowingDay);
    if (!offersChoice) return null;

    return (
      <label
        className={`mt-1 flex min-h-11 cursor-pointer items-center gap-2 text-xs font-semibold ${
          onFollowingDay ? "text-amber-700" : "text-slate-600"
        }`}
      >
        <input
          type="checkbox"
          checked={onFollowingDay}
          aria-label={`${ariaLabel} Fahrgast ${passengerIndex + 1} am Folgetag`}
          onChange={(event) =>
            setFollowingDay({ passengerId: passenger.id, field }, event.target.checked)
          }
          className="h-4 w-4 accent-amber-600"
        />
        Folgetag (nach Mitternacht)
      </label>
    );
  }

  function renderTimeField(field: PassengerTimeField, legend: string, ariaLabel: string) {
    return (
      <fieldset className="min-w-0">
        <legend className="text-sm font-semibold text-slate-700">{legend}</legend>
        <FiveMinuteTimeField
          value={passenger[field] ?? ""}
          label={`${ariaLabel} Fahrgast ${passengerIndex + 1}`}
          onChange={(nextValue) =>
            updatePassengerField(passenger.id, field, nextValue)
          }
          fieldClassName={timeFieldClassName}
        />
        {renderFollowingDayChoice(field, ariaLabel)}
      </fieldset>
    );
  }

  function renderReturnAddress(
    field: "returnPickupAddress" | "returnDestinationAddress",
    label: string,
    placeholder: string,
  ) {
    return (
      <div className="min-w-0 text-sm text-slate-700">
        <TargetAddressInput
          label={label}
          labelClassName="block font-semibold"
          targetAddresses={targetAddresses}
          value={passenger[field] ?? ""}
          onChange={(value) => updatePassengerField(passenger.id, field, value)}
          placeholder={placeholder}
          className={`mt-2 font-normal ${textFieldClassName}`}
        />
      </div>
    );
  }

  // At the end of the list the button stays, so that the focus does not move on to the other direction.
  function renderMoveButton(direction: "up" | "down", isAtEnd: boolean) {
    const Arrow = direction === "up" ? ArrowUp : ArrowDown;
    const label = `Fahrgast ${passengerIndex + 1} ${direction === "up" ? "nach oben" : "nach unten"}`;
    return (
      <button
        type="button"
        onClick={(event) => {
          if (!isAtEnd) sorting?.move(direction, event);
        }}
        aria-disabled={isAtEnd || undefined}
        aria-label={label}
        title={label}
        data-move-passenger={passenger.id}
        data-direction={direction}
        className="inline-flex h-11 w-11 items-center justify-center rounded-lg border border-slate-300 bg-white text-[#0053a0] transition hover:bg-slate-100 aria-disabled:cursor-not-allowed aria-disabled:opacity-40 pointer-fine:h-8 pointer-fine:w-8"
      >
        <Arrow className="h-4 w-4" aria-hidden="true" />
      </button>
    );
  }

  return (
    <div
      data-testid="passenger-row"
      className={`rounded-xl border bg-white p-3 ${sorting?.isDropTarget ? "border-[#0053a0] ring-2 ring-[#0053a0]/30 dark:border-[#8ab4f8] dark:ring-[#8ab4f8]/40" : "border-slate-200"} ${sorting?.isDragged ? "opacity-60" : ""}`}
      onDragOver={sorting?.dragOver}
    >
      <div className="mb-2 flex flex-wrap items-center justify-between gap-2">
        <div className="flex items-center gap-2">
          {sorting ? (
            // For the mouse only: by touch and keyboard the buttons do the same.
            <span
              draggable
              data-testid="passenger-grip"
              title="Zum Verschieben ziehen"
              aria-hidden="true"
              onDragStart={(event) => {
                event.dataTransfer.effectAllowed = "move";
                // Firefox drags nothing without data. As text it could be dropped into a field of the form.
                event.dataTransfer.setData("application/x-fahrgast", "");
                const row = event.currentTarget.closest<HTMLElement>("[data-testid='passenger-row']");
                if (row) event.dataTransfer.setDragImage(row, 16, 16);
                sorting.startDragging();
              }}
              onDragEnd={sorting.stopDragging}
              className="hidden cursor-grab text-slate-500 pointer-fine:inline-flex"
            >
              <GripVertical className="h-5 w-5" />
            </span>
          ) : null}
          <div className="text-xs font-semibold uppercase tracking-wide text-slate-500">
            Fahrgast {passengerIndex + 1}
          </div>
          {sorting ? (
            <div className="flex gap-1">
              {renderMoveButton("up", sorting.isFirst)}
              {renderMoveButton("down", sorting.isLast)}
            </div>
          ) : null}
        </div>

        <button
          type="button"
          onClick={() => removePassengerField(passenger.id)}
          className="inline-flex items-center gap-1 rounded-lg border border-rose-200 bg-rose-50 px-2 py-1 text-xs font-semibold text-rose-700 transition hover:bg-rose-100"
        >
          <Trash2 className="h-3.5 w-3.5" aria-hidden="true" />
          Entfernen
        </button>
      </div>

      <div className="grid gap-2 sm:grid-cols-2">
        <div className="relative sm:col-span-2">
          <input
            type="text"
            autoComplete={NO_AUTOFILL}
            value={passengerName}
            onChange={(event) =>
              updatePassengerField(passenger.id, "name", event.target.value)
            }
            placeholder="Name des Fahrgasts (z. B. Max)"
            className="w-full rounded-xl border border-slate-300 bg-white px-4 py-2.5 text-slate-700 outline-none transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15"
          />

          {matchingGuests.length > 0 ? (
            <div className="mt-1 max-h-44 overflow-y-auto rounded-xl border border-slate-200 bg-white shadow-sm">
              {matchingGuests.map((guest) => (
                <button
                  key={guest.id}
                  type="button"
                  onClick={() =>
                    autofillPassengerFromKnownGuest(passenger.id, guest.id)
                  }
                  className="flex w-full flex-col items-start border-b border-slate-100 px-3 py-2 text-left text-sm text-slate-700 transition hover:bg-slate-50 last:border-b-0"
                >
                  <span className="font-semibold text-slate-800">
                    {`${guest.vorname ?? ""} ${guest.nachname ?? ""}`.trim()}
                  </span>

                  <span className="text-xs text-slate-500">
                    {guest.adresse ?? ""}
                  </span>
                  {(guest.festnetznummer || guest.handynummer) ? (
                    <span className="text-xs text-slate-500">
                      {[guest.festnetznummer, guest.handynummer].filter(Boolean).join(" · ")}
                    </span>
                  ) : null}
                </button>
              ))}
            </div>
          ) : null}
        </div>

        {passenger.sourceGuestId == null ? (
          <label className="sm:col-span-2 flex items-center gap-3 rounded-xl border border-slate-300 bg-white px-4 py-2.5 text-slate-600">
            <input
              type="checkbox"
              checked={Boolean(passenger.saveAsGuest)}
              onChange={(event) =>
                updatePassengerSaveAsGuest(passenger.id, event.target.checked)
              }
              className="h-4 w-4 rounded border-slate-300"
            />
            Als Stammgast speichern
          </label>
        ) : (
          <div className="sm:col-span-2 rounded-xl border border-emerald-200 bg-emerald-50 px-4 py-2.5 text-sm text-emerald-800">
            <p className="font-medium text-emerald-700">Stammgast ausgewählt</p>
            <p className="mt-1">
              Nummern und Hinweise kommen aus den Fahrgastinfos. Was du hier änderst, gilt nur für diese Fahrt.
            </p>
          </div>
        )}

        <input
          type="text"
          value={passenger.phone ?? ""}
          onChange={(event) =>
            updatePassengerField(passenger.id, "phone", event.target.value)
          }
          placeholder="Telefonnummer"
          autoComplete={NO_AUTOFILL}
          className="rounded-xl border border-slate-300 bg-white px-4 py-2.5 text-slate-700 outline-none transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15"
        />

        <input
          type="text"
          value={passenger.festnetznummer ?? ""}
          onChange={(event) =>
            updatePassengerField(passenger.id, "festnetznummer", event.target.value)
          }
          placeholder="Festnetznummer"
          autoComplete={NO_AUTOFILL}
          className="rounded-xl border border-slate-300 bg-white px-4 py-2.5 text-slate-700 outline-none transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15"
        />

        <input
          type="text"
          value={passenger.handynummer ?? ""}
          onChange={(event) =>
            updatePassengerField(passenger.id, "handynummer", event.target.value)
          }
          placeholder="Handynummer"
          autoComplete={NO_AUTOFILL}
          className="rounded-xl border border-slate-300 bg-white px-4 py-2.5 text-slate-700 outline-none transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15"
        />

        <input
          type="text"
          value={passenger.pickupAddress ?? ""}
          onChange={(event) =>
            updatePassengerField(passenger.id, "pickupAddress", event.target.value)
          }
          placeholder="Abholadresse"
          autoComplete={NO_AUTOFILL}
          className="w-full rounded-xl border border-slate-300 bg-white px-4 py-2.5 text-slate-700 outline-none transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15"
        />

        {rideType === "theme" ? null : (
          <TargetAddressInput
            targetAddresses={targetAddresses}
            value={passenger.destinationAddress ?? ""}
            onChange={(value) =>
              updatePassengerField(passenger.id, "destinationAddress", value)
            }
            placeholder="Zieladresse"
            className={textFieldClassName}
          />
        )}

        <textarea
          value={passenger.hinweise ?? ""}
          maxLength={1000}
          onChange={(event) =>
            updatePassengerField(passenger.id, "hinweise", event.target.value)
          }
          placeholder="Hinweise"
          rows={2}
          className="sm:col-span-2 w-full rounded-xl border border-slate-300 bg-white px-4 py-2.5 text-slate-700 outline-none transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15"
        />

        <div className="grid gap-2 sm:col-span-2 sm:grid-cols-3">
          {renderTimeField("time", "Abholung", "Abholung")}
          {renderTimeField("appointmentTime", "Termin/Ankunft (optional)", "Termin oder Ankunft")}
          {renderTimeField("endTime", "Ausstieg (optional)", "Ausstieg")}
        </div>

        <div className="sm:col-span-2 rounded-xl border border-slate-200 bg-slate-50/60 p-3">
          <label className="flex items-center gap-3 text-sm font-semibold text-slate-700">
            <input
              type="checkbox"
              checked={Boolean(passenger.hasReturnTrip)}
              onChange={(event) =>
                updatePassengerField(passenger.id, "hasReturnTrip", event.target.checked)
              }
              className="h-4 w-4 rounded border-slate-300"
            />
            <Undo2 className="h-4 w-4 text-[#0053a0]" aria-hidden="true" />
            Rückfahrt in dieser Fahrt
          </label>

          {passenger.hasReturnTrip ? (
            <div className="mt-3 grid gap-2 sm:grid-cols-2">
              {renderReturnAddress("returnPickupAddress", "Abholort Rückfahrt", "z. B. Arztpraxis")}
              {renderReturnAddress("returnDestinationAddress", "Ziel Rückfahrt", "z. B. Wohnadresse")}
              {renderTimeField("returnTime", "Abholung Rückfahrt", "Abholung Rückfahrt")}
              {renderTimeField("returnEndTime", "Ankunft Rückfahrt (optional)", "Ankunft Rückfahrt")}
            </div>
          ) : null}
        </div>

        <label className="flex items-center gap-3 rounded-xl border border-slate-300 bg-white px-4 py-2.5 text-sm text-slate-700">
          <input
            type="checkbox"
            checked={Boolean(passenger.hatBegleitperson)}
            onChange={(event) =>
              updatePassengerField(passenger.id, "hatBegleitperson", event.target.checked)
            }
            className="h-4 w-4 rounded border-slate-300"
          />
          Begleitperson fährt mit (1 zusätzlicher Sitzplatz)
        </label>

        <label className="min-w-0 text-sm font-semibold text-slate-700">
          Hilfsmittel (optional)
          <input
            type="text"
            maxLength={200}
            value={passenger.hilfsmittel ?? ""}
            onChange={(event) =>
              updatePassengerField(passenger.id, "hilfsmittel", event.target.value)
            }
            placeholder="z. B. Rollator"
            className="mt-2 w-full rounded-xl border border-slate-300 bg-white px-4 py-2.5 font-normal outline-none transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15"
          />
        </label>
      </div>
    </div>
  );
}
