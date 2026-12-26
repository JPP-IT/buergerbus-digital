import type { CalendarRide } from "../../../types/DashboardRide";
import { normalizeName } from "./nameUtils.ts";

export function isRideAssignedToDriver(
  ride: CalendarRide,
  driverIdentity: string,
) {
  return (
    Boolean(driverIdentity.trim()) &&
    (ride.status === "assigned" || ride.status === "theme") &&
    normalizeName(ride.driverName) === normalizeName(driverIdentity)
  );
}

export function canDriverSelfRegisterForRide(ride: CalendarRide) {
  return (
    !ride.hasDriver &&
    ride.status !== "completed" &&
    ride.status !== "saved" &&
    (ride.type === "theme" || ride.status === "open")
  );
}

export function canToggleDriverAssignmentForRide(
  ride: CalendarRide,
  driverIdentity: string,
) {
  return (
    canDriverSelfRegisterForRide(ride) ||
    isRideAssignedToDriver(ride, driverIdentity)
  );
}

// Drivers get all details only for their own rides. The status does not matter: the last check mark
// completes the ride, and it has to be possible to take it back.
export function canManagePassengerChecksForRide(
  ride: CalendarRide,
  canManageAsStaff: boolean,
) {
  return ride.status !== "saved" && (canManageAsStaff || !ride.isOverview);
}

const selfAssignmentDayFormatter = new Intl.DateTimeFormat("de-DE", {
  weekday: "long",
  day: "2-digit",
  month: "2-digit",
});

function momentOf(ride: Pick<CalendarRide, "date" | "time">) {
  const time = /^\d{2}:\d{2}/.test(ride.time) ? ` um ${ride.time.slice(0, 5)} Uhr` : "";
  return `am ${selfAssignmentDayFormatter.format(ride.date)}${time}`;
}

// What a driver is told after "Anmelden" or "Abmelden". In the filter "Offene Fahrten" the ride leaves the
// list at once and the next one takes its place, so without a message nothing seems to have happened (F15).
export function describeSelfAssignment(
  ride: Pick<CalendarRide, "date" | "time" | "title">,
  assigned: boolean,
) {
  return assigned
    ? `Du fährst ${momentOf(ride)}: ${ride.title}.`
    : `Du bist ${momentOf(ride)} abgemeldet: ${ride.title}.`;
}

// Above the question whether to take a ride in spite of an overlap (F18). Most rides have the same title.
export function describeOpenSelfAssignment(ride: Pick<CalendarRide, "date" | "time" | "title">) {
  return `Du bist ${momentOf(ride)} noch nicht angemeldet: ${ride.title}.`;
}

// Above the calendar, if the day was closed before the answer came. An overlap is a question that nobody saw.
export function describeMissedAnswer(ride: Pick<CalendarRide, "date" | "time" | "title">, message: string, isOverlap: boolean) {
  return isOverlap
    ? `${describeOpenSelfAssignment(ride)} ${message} Öffne den Tag noch einmal, wenn du die Fahrt trotzdem übernehmen möchtest.`
    : `${ride.title} ${momentOf(ride)}: ${message}`;
}
