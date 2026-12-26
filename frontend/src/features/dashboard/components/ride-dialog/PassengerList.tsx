import { useEffect, useRef, useState, type MouseEvent } from "react";
import { Users } from "lucide-react";

import { PassengerRow } from "./PassengerRow";
import { movePassenger as inNewOrder } from "../../utils/rideEditing";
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
  hasGuestsError: boolean;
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
  movePassenger: (passengerId: number, toIndex: number) => void;
};

const ORDER_NOTES = {
  pickup: "Nach dem Speichern stehen die Fahrgäste nach Abholzeit. Verschiebst du jemanden, gilt die Reihenfolge, die du hier siehst.",
  fixed: "Jemand hat die Reihenfolge von Hand geändert. Ändert sich eine Abholzeit oder kommt jemand dazu, stehen die Fahrgäste nach dem Speichern wieder nach Abholzeit.",
  changed: "Die neue Reihenfolge gilt nach dem Speichern, bis sich eine Abholzeit ändert oder jemand dazukommt.",
};

// Longer than the time between the two clicks of a double click.
const DOUBLE_CLICK_MS = 400;

const orderOf = (passengers: PassengerForm[]) => passengers.map(({ id }) => id).join();

export function PassengerList({
  rideType,
  activeRideForm,
  knownGuests,
  hasGuestsError,
  targetAddresses,
  selectedRideVehicle,
  updatePassengerField,
  autofillPassengerFromKnownGuest,
  updatePassengerSaveAsGuest,
  rideEndsOnFollowingDay,
  setFollowingDay,
  addPassengerField,
  removePassengerField,
  movePassenger,
}: PassengerListProps) {
  const passengers = activeRideForm?.passengers ?? [];
  const isSortable = passengers.length > 1;
  // Which passenger is dragged with the mouse, and over whom. The buttons do the same by touch and keyboard.
  const [draggedId, setDraggedId] = useState<number | null>(null);
  const [dropId, setDropId] = useState<number | null>(null);
  // What a screen reader says about the last move. It is only true as long as nothing else changes the order.
  const [moved, setMoved] = useState({ message: "", order: "" });

  // The browser drops the focus when the row changes its place, so the button that was pressed gets it back.
  const listRef = useRef<HTMLDivElement>(null);
  const pressedRef = useRef<{ passengerId: number; direction: "up" | "down"; byPointer: boolean } | null>(null);
  const clickedAtRef = useRef(-Infinity);
  useEffect(() => {
    const pressed = pressedRef.current;
    if (!pressed) return;

    pressedRef.current = null;
    const button = listRef.current?.querySelector<HTMLButtonElement>(
      `[data-move-passenger="${pressed.passengerId}"][data-direction="${pressed.direction}"]`,
    );
    button?.focus({ preventScroll: true });
    // If the form scrolled at once, the second click of a double click would hit something else.
    const timer = window.setTimeout(() => button?.scrollIntoView({ block: "nearest" }), pressed.byPointer ? DOUBLE_CLICK_MS : 0);
    return () => window.clearTimeout(timer);
  }, [activeRideForm?.passengers]);

  function moveTo(passengerId: number, toIndex: number) {
    const fromIndex = passengers.findIndex(({ id }) => id === passengerId);
    const name = passengers[fromIndex]?.name?.trim() || `Fahrgast ${fromIndex + 1}`;
    movePassenger(passengerId, toIndex);
    setMoved({
      message: `${name} steht jetzt an Stelle ${toIndex + 1} von ${passengers.length}.`,
      order: orderOf(inNewOrder(passengers, passengerId, toIndex)),
    });
  }

  function pressMove(passengerId: number, toIndex: number, direction: "up" | "down", event: MouseEvent) {
    // A click by keyboard has no count.
    const byPointer = event.detail > 0;
    if (byPointer) clickedAtRef.current = event.timeStamp;
    pressedRef.current = { passengerId, direction, byPointer };
    moveTo(passengerId, toIndex);
  }

  function drop() {
    if (draggedId !== null && dropId !== null && draggedId !== dropId) {
      moveTo(draggedId, passengers.findIndex(({ id }) => id === dropId));
    }
    setDraggedId(null);
    setDropId(null);
  }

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
      {hasGuestsError ? (
        <p role="alert" className="mb-3 text-sm font-semibold text-rose-700">
          Die Stammgäste konnten nicht geladen werden. Bitte die Seite neu laden.
        </p>
      ) : null}
      {isSortable && activeRideForm ? (
        <p className="mb-3 text-sm text-slate-600">{ORDER_NOTES[activeRideForm.passengerOrder]}</p>
      ) : null}
      <p role="status" className="sr-only">{moved.order === orderOf(passengers) ? moved.message : ""}</p>

      <div
        className="space-y-3"
        ref={listRef}
        onClickCapture={(event) => {
          // After a move another passenger is under the mouse: the second click of a double click is not meant for it.
          if (event.detail > 0 && event.timeStamp - clickedAtRef.current < DOUBLE_CLICK_MS) {
            event.preventDefault();
            event.stopPropagation();
          }
        }}
        // Also between two rows: what is marked counts.
        onDragOver={(event) => {
          if (draggedId !== null) event.preventDefault();
        }}
        onDrop={(event) => {
          if (draggedId === null) return;
          event.preventDefault();
          drop();
        }}
        onDragLeave={(event) => {
          if (!event.currentTarget.contains(event.relatedTarget as Node | null)) setDropId(null);
        }}
      >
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
            sorting={isSortable ? {
              isFirst: passengerIndex === 0,
              isLast: passengerIndex === passengers.length - 1,
              isDragged: passenger.id === draggedId,
              isDropTarget: draggedId !== null && passenger.id === dropId && passenger.id !== draggedId,
              move: (direction, event) =>
                pressMove(passenger.id, passengerIndex + (direction === "up" ? -1 : 1), direction, event),
              startDragging: () => setDraggedId(passenger.id),
              // Something else can be dragged over the form too, such as selected text.
              dragOver: draggedId === null ? undefined : () => setDropId(passenger.id),
              stopDragging: () => {
                setDraggedId(null);
                setDropId(null);
              },
            } : null}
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
