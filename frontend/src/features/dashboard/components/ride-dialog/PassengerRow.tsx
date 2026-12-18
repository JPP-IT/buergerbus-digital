import { Trash2, Undo2 } from "lucide-react";

import { FiveMinuteTimeField } from "../FiveMinuteTimeField";
import { isPassengerTimeOnFollowingDay } from "../../utils/rideFormUtils";
import { isTimeValue } from "../../utils/rideTimes";

import type { FollowingDayTarget, RideFormState } from "../../types/rideFormTypes";
import type { PassengerTimeField, RideType } from "../../../../types/DashboardRide";
import type { Fahrgast } from "../../../../types/Fahrgast";

type PassengerForm = RideFormState["passengers"][number];

type UpdatePassengerField = (
  passengerId: number,
  field: keyof Omit<PassengerForm, "id" | "sourceGuestId" | "saveAsGuest">,
  value: string | boolean,
) => void;

type PassengerRowProps = {
  passenger: PassengerForm;
  passengerIndex: number;
  rideType: RideType;
  // Abfahrt of the ride: a time before it may be on the following day.
  departureTime: string;
  rideEndsOnFollowingDay: boolean;
  setFollowingDay: (target: FollowingDayTarget, onFollowingDay: boolean) => void;
  knownGuests: Fahrgast[];
  updatePassengerField: UpdatePassengerField;
  autofillPassengerFromKnownGuest: (
    passengerId: number,
    selectedGuestId: number,
  ) => void;
  updatePassengerSaveAsGuest: (passengerId: number, value: boolean) => void;
  removePassengerField: (passengerId: number) => void;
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
  updatePassengerField,
  autofillPassengerFromKnownGuest,
  updatePassengerSaveAsGuest,
  removePassengerField,
}: PassengerRowProps) {
  const passengerName = passenger.name ?? "";
  const passengerSearchQuery = passengerName.trim().toLowerCase();
  const selectedKnownGuest = passenger.sourceGuestId != null
    ? knownGuests.find((guest) => guest.id === passenger.sourceGuestId) ?? null
    : null;
  const resolvedLandline = (passenger.festnetznummer ?? "").trim()
    || (selectedKnownGuest?.festnetznummer ?? "").trim();
  const resolvedMobile = (passenger.handynummer ?? "").trim()
    || (selectedKnownGuest?.handynummer ?? "").trim();
  const resolvedNotes = (passenger.hinweise ?? "").trim()
    || (selectedKnownGuest?.hinweise ?? "").trim();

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

  return (
    <div className="rounded-xl border border-slate-200 bg-white p-3">
      <div className="mb-2 flex items-center justify-between gap-2">
        <div className="text-xs font-semibold uppercase tracking-wide text-slate-500">
          Fahrgast {passengerIndex + 1}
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
            {selectedKnownGuest ? (
              <dl className="mt-2 grid gap-2 text-xs sm:grid-cols-3">
                <div>
                  <dt className="font-semibold">Festnetznummer</dt>
                  <dd>{resolvedLandline || "-"}</dd>
                </div>
                <div>
                  <dt className="font-semibold">Handynummer</dt>
                  <dd>{resolvedMobile || "-"}</dd>
                </div>
                <div>
                  <dt className="font-semibold">Hinweise</dt>
                  <dd className="break-words">{resolvedNotes || "-"}</dd>
                </div>
              </dl>
            ) : null}
          </div>
        )}

        <input
          type="text"
          value={passenger.phone ?? ""}
          onChange={(event) =>
            updatePassengerField(passenger.id, "phone", event.target.value)
          }
          placeholder="Telefonnummer"
          className="rounded-xl border border-slate-300 bg-white px-4 py-2.5 text-slate-700 outline-none transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15"
        />

        <input
          type="text"
          value={resolvedLandline}
          onChange={(event) =>
            updatePassengerField(passenger.id, "festnetznummer", event.target.value)
          }
          placeholder="Festnetznummer"
          className="rounded-xl border border-slate-300 bg-white px-4 py-2.5 text-slate-700 outline-none transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15"
        />

        <input
          type="text"
          value={resolvedMobile}
          onChange={(event) =>
            updatePassengerField(passenger.id, "handynummer", event.target.value)
          }
          placeholder="Handynummer"
          className="rounded-xl border border-slate-300 bg-white px-4 py-2.5 text-slate-700 outline-none transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15"
        />

        <input
          type="text"
          value={passenger.pickupAddress ?? ""}
          onChange={(event) =>
            updatePassengerField(passenger.id, "pickupAddress", event.target.value)
          }
          placeholder="Abholadresse"
          className="w-full rounded-xl border border-slate-300 bg-white px-4 py-2.5 text-slate-700 outline-none transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15"
        />

        {rideType === "theme" ? null : (
          <input
            type="text"
            value={passenger.destinationAddress ?? ""}
            onChange={(event) =>
              updatePassengerField(passenger.id, "destinationAddress", event.target.value)
            }
            placeholder="Zieladresse"
            className="w-full rounded-xl border border-slate-300 bg-white px-4 py-2.5 text-slate-700 outline-none transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15"
          />
        )}

        <textarea
          value={resolvedNotes}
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
              <label className="min-w-0 text-sm font-semibold text-slate-700">
                Abholort Rückfahrt
                <input
                  type="text"
                  value={passenger.returnPickupAddress ?? ""}
                  onChange={(event) =>
                    updatePassengerField(passenger.id, "returnPickupAddress", event.target.value)
                  }
                  placeholder="z. B. Arztpraxis"
                  className={`mt-2 font-normal ${textFieldClassName}`}
                />
              </label>
              <label className="min-w-0 text-sm font-semibold text-slate-700">
                Ziel Rückfahrt
                <input
                  type="text"
                  value={passenger.returnDestinationAddress ?? ""}
                  onChange={(event) =>
                    updatePassengerField(passenger.id, "returnDestinationAddress", event.target.value)
                  }
                  placeholder="z. B. Wohnadresse"
                  className={`mt-2 font-normal ${textFieldClassName}`}
                />
              </label>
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
