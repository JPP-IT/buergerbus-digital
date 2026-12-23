import { Ban, Repeat, Route } from "lucide-react";

import { describeSeriesRule } from "../utils/rideSeries";

import type { CalendarRide } from "../../../types/DashboardRide";

// The tour of the vehicle and the series a ride belongs to (F09), and whether its vehicle is blocked meanwhile (F19).
export function RidePlanBadges({ ride, isVehicleBlocked }: { ride: CalendarRide; isVehicleBlocked: boolean }) {
  return (
    <>
      {isVehicleBlocked ? (
        <span className="inline-flex max-w-full items-center gap-1 rounded-xl border border-amber-300 bg-amber-50 px-3 py-1 text-sm font-semibold leading-tight text-amber-900 break-words">
          <Ban className="h-3.5 w-3.5 shrink-0" aria-hidden="true" />
          Fahrzeug gesperrt
        </span>
      ) : null}
      {ride.tour ? (
        <span className="inline-flex max-w-full items-center gap-1 rounded-xl border border-slate-300 bg-white px-3 py-1 text-sm font-semibold leading-tight text-slate-700 break-words">
          <Route className="h-3.5 w-3.5 shrink-0" aria-hidden="true" />
          Tour {ride.tour}
        </span>
      ) : null}
      {ride.series ? (
        <span
          title={describeSeriesRule(ride.series.rule)}
          className="inline-flex max-w-full items-center gap-1 rounded-xl border border-[#0053a0]/30 bg-[#0053a0]/8 px-3 py-1 text-sm font-semibold leading-tight text-[#0053a0] break-words"
        >
          <Repeat className="h-3.5 w-3.5 shrink-0" aria-hidden="true" />
          {ride.series.changedOnItsOwn ? "Serie, einzeln geändert" : "Serie"}
        </span>
      ) : null}
    </>
  );
}
