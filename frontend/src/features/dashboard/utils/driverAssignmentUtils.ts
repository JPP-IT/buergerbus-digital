import type { CalendarRide } from "../../../types/DashboardRide";

// Also of a ride that is over. Two drivers can have the same name, so the entry of the driver decides.
export function isDriverOfRide(ride: CalendarRide, ownDriverId: number | null) {
  return ownDriverId !== null && ride.fahrerId === ownDriverId;
}

export function isRideAssignedToDriver(
  ride: CalendarRide,
  ownDriverId: number | null,
) {
  return (
    (ride.status === "assigned" || ride.status === "theme") &&
    isDriverOfRide(ride, ownDriverId)
  );
}

export function canDriverSelfRegisterForRide(ride: CalendarRide) {
  return (
    !ride.hasDriver &&
    !ride.hasInactiveDriver &&
    ride.status !== "completed" &&
    ride.status !== "saved" &&
    (ride.type === "theme" || ride.status === "open")
  );
}

export function canToggleDriverAssignmentForRide(
  ride: CalendarRide,
  ownDriverId: number | null,
) {
  return (
    canDriverSelfRegisterForRide(ride) ||
    isRideAssignedToDriver(ride, ownDriverId)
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

// What a driver is told after "Anmelden" or "Abmelden". In the filter "Offene Fahrten" the ride leaves the
// list at once and the next one takes its place, so without a message nothing seems to have happened (F15).
export function describeSelfAssignment(
  ride: Pick<CalendarRide, "date" | "time" | "title">,
  assigned: boolean,
) {
  const day = selfAssignmentDayFormatter.format(ride.date);
  const time = /^\d{2}:\d{2}/.test(ride.time) ? ` um ${ride.time.slice(0, 5)} Uhr` : "";
  return assigned
    ? `Du fährst am ${day}${time}: ${ride.title}.`
    : `Du bist am ${day}${time} abgemeldet: ${ride.title}.`;
}
