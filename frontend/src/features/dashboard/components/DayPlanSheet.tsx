import { createPortal } from "react-dom";

import { rideStatusMetadata } from "../../../config/rideStatusConfig";
import { formatDialogHeading } from "../utils/calendarViewUtils";
import { describeDayPlan, type DayPlanPassenger, type DayPlanRide, type DayPlanStop } from "../utils/dayPlan";

type DayPlanSheetProps = {
  day: Date;
  initiativeName: string;
  // Which rides somebody chose, such as "Meine Fahrten".
  selection: string;
  plan: DayPlanRide[];
  // When the server answered with these rides. A sheet of paper does not change any more.
  loadedAt: Date | null;
  draftCount: number;
};

const loadedAtFormatter = new Intl.DateTimeFormat("de-DE", {
  dateStyle: "medium",
  timeStyle: "short",
  timeZone: "Europe/Berlin",
});

function StopCell({ stop }: { stop: DayPlanStop }) {
  return (
    <td>
      {stop.time ? <strong>{stop.time}</strong> : null}
      <div>{stop.address || "Keine Adresse"}</div>
    </td>
  );
}

function PassengerLine({ passenger, position }: { passenger: DayPlanPassenger; position: number }) {
  const { returnTrip } = passenger;
  return (
    <tr>
      <td className="print-sheet__done">
        <span className="print-sheet__box">{passenger.isDone ? "✓" : ""}</span>
      </td>
      <td>
        <strong>
          {position}. {passenger.name}
        </strong>
        {passenger.needs.length > 0 ? <div>{passenger.needs.join(", ")}</div> : null}
        {passenger.phones.map(({ label, number }) => (
          <div key={label}>
            {label}: {number}
          </div>
        ))}
        {passenger.notes ? <div className="print-sheet__notes">Hinweise: {passenger.notes}</div> : null}
      </td>
      <StopCell stop={passenger.pickup} />
      <StopCell stop={passenger.destination} />
      <td>
        {returnTrip ? (
          <>
            {returnTrip.time ? <strong>{returnTrip.time}</strong> : null}
            <div>
              {returnTrip.from || "-"} → {returnTrip.to || "-"}
            </div>
          </>
        ) : (
          "keine"
        )}
      </td>
    </tr>
  );
}

function RideBlock({ ride }: { ride: DayPlanRide }) {
  const facts = [
    ride.timeNote,
    ride.typeLabel === ride.title ? "" : ride.typeLabel,
    ride.driver && `Fahrer: ${ride.driver}`,
    `Fahrzeug: ${ride.vehicle}`,
    ride.tour && `Tour: ${ride.tour}`,
    ride.isRental ? "" : `Fahrgäste: ${ride.passengerCount}`,
    ride.seats && `Plätze: ${ride.seats}`,
    ride.status === "completed" ? rideStatusMetadata.completed.label : "",
  ].filter(Boolean);
  return (
    <section className="print-sheet__ride">
      <div className="print-sheet__ride-head">
        <h2>
          {ride.timeRange} · {ride.title}
        </h2>
        {ride.isVehicleBlocked ? <p><strong>Fahrzeug gesperrt</strong></p> : null}
        <p>{facts.join(" · ")}</p>
        {ride.remarks ? <p className="print-sheet__notes">Bemerkungen: {ride.remarks}</p> : null}
      </div>
      {ride.passengers.length > 0 ? (
        <table>
          {/* The widths, because the first row of the table goes over all columns. */}
          <colgroup>
            <col className="print-sheet__done" />
            <col className="print-sheet__passenger" />
            <col span={3} />
          </colgroup>
          {/* It comes again on every page, where it says which ride the passengers belong to. */}
          <thead>
            <tr>
              <th scope="colgroup" colSpan={5}>
                Fahrgäste {ride.timeRange} · {ride.title}
              </th>
            </tr>
            <tr>
              <th scope="col" className="print-sheet__done">
                <span className="sr-only">Erledigt</span>
              </th>
              <th scope="col">Fahrgast</th>
              <th scope="col">Einstieg</th>
              <th scope="col">Ausstieg</th>
              <th scope="col">Rückfahrt</th>
            </tr>
          </thead>
          <tbody>
            {ride.passengers.map((passenger, index) => (
              <PassengerLine key={passenger.id} passenger={passenger} position={index + 1} />
            ))}
          </tbody>
        </table>
      ) : null}
    </section>
  );
}

/**
 * The plan of a day on paper (F10). It lies beside the application in the body and only shows when printing, where
 * it takes the place of everything else. Its look is in index.css, independent of the dark mode.
 */
export function DayPlanSheet({ day, initiativeName, selection, plan, loadedAt, draftCount }: DayPlanSheetProps) {
  const hasPersonalData = plan.some((ride) => !ride.isOverview);
  return createPortal(
    <div className="print-sheet">
      <header>
        <h1>Tagesplan {formatDialogHeading(day)}</h1>
        <p>
          {[initiativeName, selection, describeDayPlan(plan)].filter(Boolean).join(" · ")}
        </p>
        {loadedAt ? <p>Stand: {loadedAtFormatter.format(loadedAt)} Uhr</p> : null}
      </header>
      {plan.length > 0 ? plan.map((ride) => <RideBlock key={ride.id} ride={ride} />) : <p>Keine Fahrten.</p>}
      <footer>
        {draftCount > 0 ? (
          <p>{draftCount === 1 ? "1 Entwurf ist" : `${draftCount} Entwürfe sind`} nicht enthalten.</p>
        ) : null}
        {hasPersonalData ? (
          <p>Enthält personenbezogene Daten. Nur für diese Fahrten verwenden und danach sicher vernichten.</p>
        ) : null}
      </footer>
    </div>,
    document.body,
  );
}
