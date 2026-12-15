import { Repeat, Route } from "lucide-react";

import { describeSeriesRule } from "../utils/rideSeries";

import type { CalendarRide } from "../../../types/DashboardRide";

// The tour of the vehicle and the series a ride belongs to (F09).
export function RidePlanBadges({ ride }: { ride: CalendarRide }) {
  if (!ride.tour && !ride.series) {
    return null;
  }

  return (
    <>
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
