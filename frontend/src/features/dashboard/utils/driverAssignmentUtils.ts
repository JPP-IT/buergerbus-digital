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
