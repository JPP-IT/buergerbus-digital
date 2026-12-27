import { useEffect, useMemo, useRef } from "react";

import type { CalendarRide } from "../../../types/DashboardRide";
import type { BlockOfDay } from "../../vehicles/blockedPeriods";
import { BlockedVehiclesOfDay } from "../../vehicles/components/BlockedVehiclesOfDay";
import { isSameDay } from "../utils/dateUtils";
import { formatHourLabel } from "../utils/calendarViewUtils";
import { buildDayTimelineRideLayout } from "../utils/rideTimelineLayout";
import { getRideTimelineRange } from "../utils/rideTimelineUtils";
import { countOf } from "../../../utils/count";
import type { NamedAbsence } from "../utils/driverAbsences";
import { AbsencesOfDay } from "./CalendarAbsences";
import {
  continuesFromDayBefore,
  getDayTimelineRideDisplayTime,
  getDayTimelineRideTitle,
  getRideCalendarTitle,
  getRideColor,
} from "../utils/rideDisplayUtils";

type DayTimelineCalendarProps = {
  selectedDate: Date;
  selectedDayRides: CalendarRide[];
  absencesOfDay: NamedAbsence[];
  dayBlocks: BlockOfDay[];
  openDayDialog: (date: Date, rideId?: number) => void;
  // The plan of the day follows: beside the timeline on a wide screen, otherwise below it, where a lower timeline
  // lets the plan begin sooner.
  isBesidePlan?: boolean;
};

const weekdayFormatter = new Intl.DateTimeFormat("de-DE", {
  weekday: "long",
});

const dayHeaderDateFormatter = new Intl.DateTimeFormat("de-DE", {
  day: "numeric",
  month: "long",
  year: "numeric",
});

// All heights in px at the usual size of the letters. They grow with the letters.
const DAY_TIMELINE_HOUR_HEIGHT = 48;
const DAY_TIMELINE_VERTICAL_PADDING = 18;
// Room for time and title, and for a finger.
const DAY_TIMELINE_MIN_RIDE_HEIGHT = 44;
const DAY_TIMELINE_TOTAL_HEIGHT =
  DAY_TIMELINE_HOUR_HEIGHT * 24 + DAY_TIMELINE_VERTICAL_PADDING * 2;
const inRem = (pixels: number) => `${pixels / 16}rem`;
const dayTimelineHourMarkers = Array.from({ length: 25 }, (_, index) => index);
// Without rides the day opens in the morning.
const DAY_TIMELINE_DEFAULT_START_MINUTES = 7 * 60;

export function DayTimelineCalendar({
  selectedDate,
  selectedDayRides,
  absencesOfDay,
  dayBlocks,
  openDayDialog,
  isBesidePlan = false,
}: DayTimelineCalendarProps) {
  const dayHeaderLabel = weekdayFormatter.format(selectedDate);
  const dayHeaderDateLabel = dayHeaderDateFormatter.format(selectedDate);

  const dayTimelineRides = useMemo(() => {
    const scheduledRides = selectedDayRides
      .map((ride) => {
        const timelineRange = getRideTimelineRange(ride, selectedDate);

        if (!timelineRange) {
          return null;
        }

        return {
          ride,
          startMinutes: timelineRange.startMinutes,
          endMinutes: timelineRange.endMinutes,
        };
      })
      .filter(
        (
          entry,
        ): entry is {
          ride: CalendarRide;
          startMinutes: number;
          endMinutes: number;
        } => entry !== null,
      )
      .sort(
        (left, right) =>
          left.startMinutes - right.startMinutes ||
          left.ride.title.localeCompare(right.ride.title, "de-DE"),
      );

    return buildDayTimelineRideLayout(scheduledRides, (DAY_TIMELINE_MIN_RIDE_HEIGHT / DAY_TIMELINE_HOUR_HEIGHT) * 60);
  }, [selectedDate, selectedDayRides]);

  // The day opens shortly before its first ride instead of at midnight, which on a phone shows only the night.
  // A rental going on from the day before starts at midnight and does not count.
  // Only a new day or a new first ride scrolls, a reload of the rides keeps where the user scrolled to.
  const timelineScrollRef = useRef<HTMLDivElement>(null);
  const dayKey = selectedDate.toDateString();
  const firstStartMinutes = dayTimelineRides.reduce<number | null>(
    (first, entry) =>
      !continuesFromDayBefore(entry.ride, selectedDate) && (first === null || entry.startMinutes < first)
        ? entry.startMinutes
        : first,
    null,
  );
  // A bar carries its title in the middle. Of a rental that only ends on this day that may lie above the morning,
  // so the day then opens up to four hours before it.
  const firstEndMinutes = Math.min(...dayTimelineRides.map((entry) => entry.endMinutes));
  const startMinutes =
    firstStartMinutes !== null
      ? Math.max(0, firstStartMinutes - 30)
      : Math.min(DAY_TIMELINE_DEFAULT_START_MINUTES, Math.max(0, firstEndMinutes / 2 - 240));
  useEffect(() => {
    const scroller = timelineScrollRef.current;
    if (!scroller) return;
    const rem = parseFloat(getComputedStyle(document.documentElement).fontSize);
    scroller.scrollTop = ((startMinutes / 60) * DAY_TIMELINE_HOUR_HEIGHT * rem) / 16;
  }, [dayKey, startMinutes]);

  const dayTimelineUnscheduledRides = useMemo(() => {
    return selectedDayRides.filter(
      (ride) => getRideTimelineRange(ride, selectedDate) === null,
    );
  }, [selectedDate, selectedDayRides]);

  return (
    <div className="@container/day mt-4 min-w-0 sm:mt-5">
      <div className="mb-3 text-center text-sm font-semibold capitalize text-slate-600 sm:mb-4">
        {dayHeaderLabel}, {dayHeaderDateLabel}
      </div>
      <BlockedVehiclesOfDay blocks={dayBlocks} className="mb-3 sm:mb-4" />

      <AbsencesOfDay absences={absencesOfDay} className="mb-3 sm:mb-4" />

      <div className="overflow-hidden rounded-2xl border border-slate-200 bg-white">
        <div
          ref={timelineScrollRef}
          role="region"
          aria-label="Zeitleiste"
          className={`overflow-y-auto ${isBesidePlan ? "max-h-[45vh] xl:max-h-[70vh]" : "max-h-[70vh]"}`}
        >
          <div className="grid grid-cols-[3.5rem_1fr] sm:grid-cols-[4.5rem_1fr]">
            <div
              className="relative bg-white"
              style={{ height: inRem(DAY_TIMELINE_TOTAL_HEIGHT) }}
            >
              {dayTimelineHourMarkers.map((hour) => (
                <div
                  key={hour}
                  className="absolute right-2 -translate-y-1/2 text-sm font-semibold text-slate-600 sm:right-3 narrow:right-1 narrow:text-xs"
                  style={{
                    top: inRem(hour * DAY_TIMELINE_HOUR_HEIGHT + DAY_TIMELINE_VERTICAL_PADDING),
                  }}
                >
                  {formatHourLabel(hour)}
                </div>
              ))}
            </div>

            <div
              className="relative border-l border-slate-200 bg-slate-50/50 [--gap:0.5rem] narrow:[--gap:2px]"
              style={{ height: inRem(DAY_TIMELINE_TOTAL_HEIGHT) }}
            >
              {dayTimelineHourMarkers.map((hour) => (
                <div
                  key={hour}
                  className="absolute inset-x-0 border-t border-dashed border-slate-200"
                  style={{
                    top: inRem(hour * DAY_TIMELINE_HOUR_HEIGHT + DAY_TIMELINE_VERTICAL_PADDING),
                  }}
                />
              ))}

              {dayTimelineRides.map(
                ({ ride, startMinutes, endMinutes, column, columnCount }) => {
                  const top =
                    (startMinutes / 60) * DAY_TIMELINE_HOUR_HEIGHT +
                    DAY_TIMELINE_VERTICAL_PADDING;
                  const height = Math.max(
                    ((endMinutes - startMinutes) / 60) * DAY_TIMELINE_HOUR_HEIGHT,
                    DAY_TIMELINE_MIN_RIDE_HEIGHT,
                  );
                  const columnGapPercent = columnCount > 1 ? 1.5 : 0;
                  const widthPercent =
                    (100 - columnGapPercent * (columnCount - 1)) / columnCount;
                  const leftPercent =
                    column * (widthPercent + columnGapPercent);
                  const displayTime = getDayTimelineRideDisplayTime(
                    ride,
                    startMinutes,
                    endMinutes,
                  );
                  const timeRange = (displayTime || "---").replace(/ Uhr$/, "");
                  // Time and title fit into the shortest chip of 44 px at 14 px; from 48 px, an hour, the
                  // title reads at 16 px.
                  const roomy = height >= 48;
                  const showFullRentalPeriod =
                    ride.type === "rental" &&
                    !!ride.dateBis &&
                    !isSameDay(ride.date, ride.dateBis);

                  return (
                    <button
                      key={ride.id}
                      type="button"
                      onClick={() => openDayDialog(selectedDate, ride.id)}
                      className={`absolute overflow-hidden rounded-xl border border-black/5 py-px text-left text-white shadow-[0_10px_24px_rgba(15,23,42,0.14)] transition hover:brightness-95 sm:rounded-2xl sm:px-3 ${columnCount > 3 ? "px-0.5 narrow:px-0" : "px-2 narrow:px-1"} ${getRideColor(ride)}`}
                      style={{
                        top: inRem(top),
                        left: `calc(${leftPercent}% + var(--gap))`,
                        width: `calc(${widthPercent}% - var(--gap))`,
                        height: inRem(height),
                      }}
                      title={getDayTimelineRideTitle(
                        ride,
                        startMinutes,
                        endMinutes,
                      )}
                    >
                      <div className="@container space-y-0.5">
                        <span
                          className={`block rounded-full border border-white/30 bg-black/15 text-center font-semibold text-white ${
                            showFullRentalPeriod
                              ? "whitespace-normal break-words px-2 py-1 text-xs leading-tight"
                              : `truncate px-(--pad) py-0 leading-tight sm:[--pad:0.375rem] ${
                                  // Large letters shrink so that the time can be read, but not below 14 px.
                                  columnCount > 1
                                    ? "[--pad:0px] text-[length:max(14px,min(var(--text-xs),(100cqw-2px-2*var(--pad))/3.3))]"
                                    : "[--pad:0.375rem] text-[length:max(14px,min(var(--text-xs),(100cqw-2px-2*var(--pad))/8.2))]"
                                }`
                          }`}
                        >
                          {columnCount > 2 && !showFullRentalPeriod ? (
                            <>
                              <span className="@4xl/day:hidden">{(displayTime || "---").slice(0, 5)}</span>
                              <span className="hidden @4xl/day:inline">{displayTime || "---"}</span>
                            </>
                          ) : (
                            <>
                              {timeRange.slice(0, columnCount === 2 && !showFullRentalPeriod ? 5 : undefined)}
                              {columnCount === 2 && !showFullRentalPeriod ? (
                                <span className="@max-[20rem]/day:hidden">{timeRange.slice(5)}</span>
                              ) : null}
                              {displayTime?.endsWith(" Uhr") ? (
                                <span className={columnCount === 2 ? "hidden sm:inline" : "@max-[17rem]/day:hidden"}> Uhr</span>
                              ) : null}
                            </>
                          )}
                        </span>

                        <div className="min-w-0">
                          <div
                            className={`truncate font-semibold text-white ${roomy ? "text-sm leading-5" : "text-xs leading-tight"}`}
                            data-may-truncate
                          >
                            {ride.title}
                          </div>

                          {height >= 72 &&
                          ride.type !== "rental" &&
                          ride.passengerCount !== null ? (
                            <div className="mt-1 text-xs leading-tight text-white narrow:hyphens-auto narrow:break-words">
                              {!ride.isOverview && ride.occupancy && ride.occupancy.abschnitte.length > 0
                                ? `Mind. ${Math.max(0, ride.occupancy.kapazitaet - ride.occupancy.maximaleBelegung)} frei`
                                : countOf(ride.passengerCount, "Fahrgast", "Fahrgäste")}
                            </div>
                          ) : null}
                        </div>
                      </div>
                    </button>
                  );
                },
              )}
            </div>
          </div>
        </div>
      </div>

      {dayTimelineUnscheduledRides.length > 0 ? (
        <div className="mt-4 rounded-2xl border border-slate-200 bg-slate-50 p-4">
          <div className="text-sm font-semibold text-slate-700">
            Ohne Uhrzeit
          </div>

          <div className="mt-3 space-y-2">
            {dayTimelineUnscheduledRides.map((ride) => (
              <button
                key={ride.id}
                type="button"
                onClick={() => openDayDialog(selectedDate, ride.id)}
                className={`w-full rounded-xl border border-black/5 px-3 py-2 text-left text-sm font-semibold text-white shadow-sm transition hover:brightness-95 ${getRideColor(ride)}`}
                title={getRideCalendarTitle(ride)}
              >
                <span
                  className="block truncate rounded-full border border-white/30 bg-black/15 px-1.5 py-0.5 text-center text-xs font-semibold leading-tight text-white"
                >
                  Ohne Uhrzeit
                </span>

                <span className="mt-2 block min-w-0 truncate text-white" data-may-truncate>
                  {ride.title}
                </span>
              </button>
            ))}
          </div>
        </div>
      ) : null}
    </div>
  );
}
