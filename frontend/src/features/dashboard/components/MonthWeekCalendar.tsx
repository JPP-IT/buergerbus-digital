import { Ban } from "lucide-react";

import type { CalendarRide } from "../../../types/DashboardRide";
import type { BlockOfDay } from "../../vehicles/blockedPeriods";
import type { CalendarDay } from "../utils/calendarViewUtils";
import { formatCalendarDayLabel } from "../utils/calendarViewUtils";
import { isSameDay, toDateKey } from "../utils/dateUtils";
import { describeAbsentDrivers, findAbsencesOnDay, type NamedAbsence } from "../utils/driverAbsences";
import {
  getRideCalendarDisplayTime,
  getRideCalendarTitle,
  getRideColor,
  getRideDriver,
  getTripTimeRange,
  formatTripTimeRange,
} from "../utils/rideDisplayUtils";
import { AbsenceSign, AbsentDriverNames } from "./CalendarAbsences";

type CalendarView = "Monat" | "Woche" | "Tag";

type MonthWeekCalendarProps = {
  activeCalendarDays: CalendarDay[];
  selectedView: CalendarView;
  selectedDate: Date;
  ridesByDay: Map<string, CalendarRide[]>;
  // The rides are still on their way or could not be loaded: a day without any may well have some.
  isIncomplete: boolean;
  // The vehicles that are not available on a day (F19).
  getDayBlocks: (day: Date) => BlockOfDay[];
  // Who is absent and when (F04).
  absences: NamedAbsence[];
  openDayDialog: (date: Date) => void;
};

// A day of the month has room for three rides, a day of the week for eight. The line for the rest takes the place of
// a ride, so in the week it never stands for a single one.
function countVisibleRides(count: number, isWeek: boolean) {
  if (!isWeek) return 3;
  return count > 8 ? 7 : 8;
}

const weekDays = ["Mo", "Di", "Mi", "Do", "Fr", "Sa", "So"];

const weekdayShortFormatter = new Intl.DateTimeFormat("de-DE", {
  weekday: "short",
  day: "2-digit",
  month: "2-digit",
});

function dayCellClassName(day: CalendarDay, isSelected: boolean) {
  return day.isCurrentMonth
    ? isSelected
      ? "border-[#0053a0] bg-[#0053a0]/10 shadow-[inset_0_0_0_1px_rgba(0,83,160,0.35)]"
      : "border-slate-200 bg-white hover:border-[#0053a0]/40 hover:bg-[#0053a0]/5"
    : "border-slate-200 bg-slate-50 text-slate-300";
}

function describeRide(ride: CalendarRide, day: Date) {
  const driver = getRideDriver(ride);
  return `${formatTripTimeRange(ride, day)} ${ride.title}${driver ? `, Fahrer: ${driver}` : ""}`;
}

// What a screen reader announces for a day: the full date, the number of rides and, where the
// calendar shows titles, time, title and driver of each ride, then the absent drivers and the blocked vehicles. The visible
// short forms beside it are hidden from it, so that nothing is read twice. In the month the name leaves out the visible
// times (WCAG 2.5.3).
function DayName({ day, rides, blocks, absences, withRides, isIncomplete }: { day: Date; rides: CalendarRide[]; blocks: BlockOfDay[]; absences: NamedAbsence[]; withRides: boolean; isIncomplete: boolean }) {
  return (
    <span className="sr-only">
      {formatCalendarDayLabel(
        day,
        isIncomplete ? null : rides.length,
        withRides ? rides.map((ride) => describeRide(ride, day)) : [],
        blocks.map((block) => `${block.vehicle.bezeichnung} (${block.time})`),
        describeAbsentDrivers(absences, day),
      )}
    </span>
  );
}

// The start of the ride in a readable size; the whole range only where a day is wide enough for it.
function RideTimePill({ ride, day, title }: { ride: CalendarRide; day: Date; title: string }) {
  return (
    <span
      className={`block truncate rounded-full px-1.5 py-0.5 text-center text-xs font-semibold leading-tight text-white ${getRideColor(ride)}`}
      title={title}
    >
      <span className="xl:hidden">{getRideCalendarDisplayTime(ride, day) || "Ohne Zeit"}</span>
      <span className="hidden xl:inline">{formatTripTimeRange(ride, day).replace(/ Uhr$/, "")}</span>
    </span>
  );
}

// A ride in a column of the week, always in two lines, so that a day with many rides stays short: when it starts and
// what it is, below that who drives. What does not fit is in the title and in the day. Only "Ohne Fahrer" is never cut
// off, it takes a third line instead, and so does a driver who is not active any more. A rental and a vehicle in use,
// as guests see it, have no driver: there it says how long they take.
function WeekRide({ ride, day }: { ride: CalendarRide; day: Date }) {
  const driver = getRideDriver(ride);
  const { end } = getTripTimeRange(ride, day);
  return (
    <span
      className="flex min-w-0 gap-1.5 rounded-lg bg-slate-100 p-1 text-sm leading-tight text-slate-700"
      title={`${getRideCalendarTitle(ride)}${driver ? `, Fahrer: ${driver}` : ""}`}
    >
      <span className={`w-1.5 shrink-0 rounded-full ${getRideColor(ride)}`} />
      <span className="min-w-0 flex-1">
        <span className="block truncate" data-may-truncate>
          <span className="font-semibold">{getRideCalendarDisplayTime(ride, day) || "Ohne Zeit"}</span> {ride.title}
        </span>
        {driver && !ride.hasDriver ? (
          <span className="block font-semibold text-amber-800">{ride.hasInactiveDriver ? "Fahrer nicht mehr aktiv" : "Ohne Fahrer"}</span>
        ) : null}
        {driver && ride.hasDriver ? (
          <span className="block truncate" data-may-truncate>{ride.driverName || "Mit Fahrer"}</span>
        ) : null}
        {!driver && end ? <span className="block">bis {end}</span> : null}
      </span>
    </span>
  );
}

// How many rides a day has no room for. It says so if some of them still need a driver.
function HiddenRides({ rides, className, more = "" }: { rides: CalendarRide[]; className: string; more?: string }) {
  if (rides.length === 0) return null;
  const open = rides.filter((ride) => ride.status === "open").length;
  return (
    <span className={`block font-semibold text-slate-600 ${className}`}>
      <span className="whitespace-nowrap">+{rides.length}{more}{open > 0 ? "," : ""}</span>
      {open > 0 ? <> <span className="whitespace-nowrap text-amber-800">{open} offen</span></> : null}
    </span>
  );
}

// The name of a vehicle that is not available, in full, because names often differ only at their end. The week also
// has room for the time. In a narrow column of the month it uses the padding of the day, and the sign needs a wide one.
function BlockedVehicleMark({ block, withTime }: { block: BlockOfDay; withTime: boolean }) {
  return (
    <span
      className={`block rounded-md border border-amber-300 bg-amber-50 px-1 py-0.5 text-xs font-semibold leading-tight text-amber-900 ${withTime ? "" : "sm:-mx-2 xl:mx-0"}`}
      title={`${block.vehicle.bezeichnung} gesperrt: ${block.time}${block.reason ? `, ${block.reason}` : ""}`}
    >
      <span className="flex min-w-0 items-center gap-1">
        <Ban className="hidden h-3 w-3 shrink-0 xl:block" />
        <span className="min-w-0 hyphens-auto break-words">{block.vehicle.bezeichnung}</span>
      </span>
      {withTime ? <span className="mt-0.5 block">gesperrt {block.time}</span> : null}
    </span>
  );
}

function RideDriver({ ride }: { ride: CalendarRide }) {
  const driver = getRideDriver(ride);
  if (!driver) return null;
  return (
    <span className="block text-slate-600">
      Fahrer: <span className={ride.hasDriver ? undefined : "font-semibold text-amber-800"}>{driver}</span>
    </span>
  );
}

// Below 1024 px a seven-column week leaves too little room for a title: the week is then a list
// of days, with time, title and driver of each ride readable (F15).
function WeekAgenda({
  activeCalendarDays,
  selectedDate,
  ridesByDay,
  isIncomplete,
  getDayBlocks,
  absences,
  openDayDialog,
}: Omit<MonthWeekCalendarProps, "selectedView">) {
  return (
    <ul className="mt-4 space-y-2 lg:hidden">
      {activeCalendarDays.map((day) => {
        const ridesForDay = ridesByDay.get(toDateKey(day.date)) ?? [];
        const blocks = getDayBlocks(day.date);
        const absencesOfDay = findAbsencesOnDay(absences, day.date);
        const isSelected = isSameDay(day.date, selectedDate);

        return (
          <li key={day.date.toISOString()}>
            <button
              type="button"
              onClick={() => openDayDialog(day.date)}
              className={`flex min-h-11 w-full min-w-0 flex-col gap-1.5 rounded-xl border px-3 py-2 text-left transition ${dayCellClassName(day, isSelected)}`}
            >
              <DayName day={day.date} rides={ridesForDay} blocks={blocks} absences={absencesOfDay} withRides isIncomplete={isIncomplete} />
              <span aria-hidden="true" className={`text-sm font-semibold ${isSelected ? "text-[#0053a0]" : "text-slate-700"}`}>
                {weekdayShortFormatter.format(day.date)}
              </span>
              {blocks.map((block) => (
                <span key={block.id} aria-hidden="true" className="flex min-w-0 items-start gap-1.5 rounded-lg border border-amber-300 bg-amber-50 px-2 py-1 text-sm text-amber-900">
                  <Ban className="mt-0.5 h-4 w-4 shrink-0" />
                  <span className="min-w-0 break-words">
                    <span className="font-semibold">{block.vehicle.bezeichnung} gesperrt:</span> {block.time}{block.reason ? `, ${block.reason}` : ""}
                  </span>
                </span>
              ))}
              {ridesForDay.length === 0 ? (
                <span aria-hidden="true" className="text-sm text-slate-500">{isIncomplete ? "–" : "Keine Fahrten"}</span>
              ) : (
                ridesForDay.map((ride) => (
                  <span key={ride.id} aria-hidden="true" className="flex min-w-0 items-start gap-2 text-sm text-slate-700">
                    <span
                      className={`mt-1.5 h-2.5 w-2.5 shrink-0 rounded-full ${getRideColor(ride)}`}
                      aria-hidden="true"
                    />
                    <span className="min-w-0 break-words">
                      <span className="font-semibold">{formatTripTimeRange(ride, day.date)}</span>{" "}
                      {ride.title}
                      <RideDriver ride={ride} />
                    </span>
                  </span>
                ))
              )}
              <AbsentDriverNames absences={absencesOfDay} day={day.date} />
            </button>
          </li>
        );
      })}
    </ul>
  );
}

export function MonthWeekCalendar({
  activeCalendarDays,
  selectedView,
  selectedDate,
  ridesByDay,
  isIncomplete,
  getDayBlocks,
  absences,
  openDayDialog,
}: MonthWeekCalendarProps) {
  const isWeek = selectedView === "Woche";

  return (
    <>
      {isWeek ? (
        <WeekAgenda
          activeCalendarDays={activeCalendarDays}
          selectedDate={selectedDate}
          ridesByDay={ridesByDay}
          isIncomplete={isIncomplete}
          getDayBlocks={getDayBlocks}
          absences={absences}
          openDayDialog={openDayDialog}
        />
      ) : null}

      <div
        className={`mt-4 grid-cols-7 gap-0.5 text-center text-xs font-semibold text-slate-500 sm:mt-5 sm:gap-2 sm:text-sm ${isWeek ? "hidden lg:grid" : "grid"}`}
        aria-hidden="true"
      >
        {weekDays.map((day) => (
          <div key={day} className="py-1.5 sm:py-2">
            {day}
          </div>
        ))}
      </div>

      <div className={`grid-cols-7 gap-0.5 sm:gap-2 ${isWeek ? "hidden lg:grid" : "grid"}`}>
        {activeCalendarDays.map((day) => {
          const isSelected = isSameDay(day.date, selectedDate);
          const dayLabel = day.date.getDate().toString();
          const ridesForDay = ridesByDay.get(toDateKey(day.date)) ?? [];
          const absencesOfDay = findAbsencesOnDay(absences, day.date);
          const visibleRides = ridesForDay.slice(0, countVisibleRides(ridesForDay.length, isWeek));
          const hiddenRides = ridesForDay.slice(visibleRides.length);
          // The dots have no times, so those that still need a driver come first.
          const dots = [...ridesForDay].sort((left, right) => Number(right.status === "open") - Number(left.status === "open")).slice(0, 3);
          const hiddenDots = ridesForDay.length - dots.length;
          const blocks = getDayBlocks(day.date);
          const visibleBlocks = blocks.slice(0, isWeek ? undefined : 2);
          const hiddenBlocks = blocks.length - visibleBlocks.length;

          return (
            <button
              key={day.date.toISOString()}
              type="button"
              onClick={() => openDayDialog(day.date)}
              className={`flex min-w-0 flex-col gap-1 rounded-lg border px-1 py-1.5 text-left transition sm:rounded-xl sm:py-2 ${
                selectedView === "Monat"
                  ? "min-h-16 sm:min-h-22 sm:px-3 lg:min-h-24"
                  : "min-h-24 sm:min-h-32 sm:px-1.5"
              } ${dayCellClassName(day, isSelected)}`}
            >
              <DayName day={day.date} rides={ridesForDay} blocks={blocks} absences={absencesOfDay} withRides={isWeek} isIncomplete={isIncomplete} />
              {/* On a phone the signs take a second line if they do not fit beside the day. */}
              <span className="flex flex-wrap items-center justify-between gap-x-0.5">
                <span
                  aria-hidden="true"
                  className={`text-sm font-semibold ${
                    day.isCurrentMonth
                      ? isSelected
                        ? "text-[#0053a0]"
                        : "text-slate-700"
                      : "text-slate-500"
                  }`}
                >
                  {dayLabel}
                </span>
                <span className="flex flex-wrap items-center gap-0.5">
                  {isWeek ? null : <AbsenceSign absences={absencesOfDay} day={day.date} />}
                  {/* Phones: only the sign; the day itself names the vehicles. From 1280 px it stands at the name. */}
                  {blocks.length > 0 ? <Ban className="h-4 w-4 shrink-0 text-amber-800 xl:hidden" aria-hidden="true" /> : null}
                </span>
                {isWeek ? <AbsentDriverNames absences={absencesOfDay} day={day.date} /> : null}
              </span>

              {/* Phones: a dot per ride; the times would be too small to read. */}
              {ridesForDay.length > 0 ? (
                <span className="flex flex-wrap items-center gap-0.5 sm:hidden" aria-hidden="true">
                  {dots.map((ride) => (
                    <span key={ride.id} className={`h-2.5 w-2.5 rounded-full ${getRideColor(ride)}`} />
                  ))}
                  {hiddenDots > 0 ? (
                    <span className="text-xs font-semibold leading-none text-slate-600">+{hiddenDots}</span>
                  ) : null}
                </span>
              ) : null}

              <div className="hidden space-y-1 sm:block" aria-hidden="true">
                {visibleBlocks.map((block) => (
                  <BlockedVehicleMark key={block.id} block={block} withTime={isWeek} />
                ))}
                {hiddenBlocks > 0 ? (
                  <span className="block text-xs font-semibold text-amber-800">+{hiddenBlocks} gesperrt</span>
                ) : null}
                {visibleRides.map((ride) =>
                  isWeek
                    ? <WeekRide key={ride.id} ride={ride} day={day.date} />
                    : <RideTimePill key={ride.id} ride={ride} day={day.date} title={getRideCalendarTitle(ride)} />,
                )}
                <HiddenRides rides={hiddenRides} className={isWeek ? "px-1 text-sm" : "text-xs"} more={isWeek ? " weitere" : ""} />
              </div>
            </button>
          );
        })}
      </div>
    </>
  );
}
