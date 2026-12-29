import type { CalendarRideDraft } from "../../../types/DashboardRide";
import { addDays, startOfWeek, toDateKey } from "./dateUtils.ts";

export type CalendarView = "Monat" | "Woche" | "Tag";

/** The first and the last day as "YYYY-MM-DD", both included. */
export type CalendarPeriod = { from: string; to: string };

export type CalendarDay = {
  date: Date;
  isCurrentMonth: boolean;
};

const monthFormatter = new Intl.DateTimeFormat("de-DE", {
  month: "long",
  year: "numeric",
});

const dayDialogFormatter = new Intl.DateTimeFormat("de-DE", {
  weekday: "long",
  day: "numeric",
  month: "long",
  year: "numeric",
});

export function buildMonthDays(currentMonth: Date): CalendarDay[] {
  const firstDayOfMonth = new Date(
    currentMonth.getFullYear(),
    currentMonth.getMonth(),
    1,
  );
  const lastDayOfMonth = new Date(
    currentMonth.getFullYear(),
    currentMonth.getMonth() + 1,
    0,
  );
  const days: CalendarDay[] = [];

  // Whole weeks, but none that has only days of the next month.
  for (let week = startOfWeek(firstDayOfMonth); week <= lastDayOfMonth; week = addDays(week, 7)) {
    for (let index = 0; index < 7; index += 1) {
      const date = addDays(week, index);

      days.push({
        date,
        isCurrentMonth: date.getMonth() === currentMonth.getMonth(),
      });
    }
  }

  return days;
}

export function buildWeekDays(selectedDate: Date): CalendarDay[] {
  const weekStart = startOfWeek(selectedDate);
  const days: CalendarDay[] = [];

  for (let index = 0; index < 7; index += 1) {
    const date = addDays(weekStart, index);

    days.push({
      date,
      isCurrentMonth: true,
    });
  }

  return days;
}

/** The days a view shows. The month has the days of its neighbours that fill its first and last weeks. */
export function buildCalendarDays(view: CalendarView, currentMonth: Date, selectedDate: Date): CalendarDay[] {
  if (view === "Monat") return buildMonthDays(currentMonth);
  if (view === "Woche") return buildWeekDays(selectedDate);
  return [{ date: selectedDate, isCurrentMonth: true }];
}

/** What a view needs from the server: exactly the days it shows. */
export function getVisiblePeriod(view: CalendarView, currentMonth: Date, selectedDate: Date): CalendarPeriod {
  const days = buildCalendarDays(view, currentMonth, selectedDate);
  return { from: toDateKey(days[0].date), to: toDateKey(days[days.length - 1].date) };
}

export function formatMonthHeading(date: Date) {
  const heading = monthFormatter.format(date);
  return heading.charAt(0).toUpperCase() + heading.slice(1);
}

export function formatDialogHeading(date: Date) {
  const heading = dayDialogFormatter.format(date);
  return heading.charAt(0).toUpperCase() + heading.slice(1);
}

// A ride in a message that stands on its own. Several rides of a day can have the same title.
export function nameRide({ title, date, time }: Pick<CalendarRideDraft, "title" | "date" | "time">) {
  // A rental has its last time in there as well.
  const start = time.split("-")[0];
  return `${title} am ${formatDialogHeading(date)}${start ? `, ${start} Uhr` : ""}`;
}

// The name of a day in the calendar for a screen reader. The week also names each ride, as "09:00 – 10:00 Uhr
// Arztfahrt", because the label takes the place of what the day shows (F15). Without a count (null) it is not known
// yet how many rides there are. Absent drivers come after them (F04), blocked vehicles last, as "Gesperrt: Bürgerbus 1
// (ganztägig)" (F19).
export function formatCalendarDayLabel(
  date: Date,
  rideCount: number | null,
  rideNames: string[] = [],
  blockedVehicles: string[] = [],
  absentDrivers = "",
) {
  const rides = rideCount === null
    ? "noch nicht geladen"
    : rideCount === 0 ? "keine Fahrten" : rideCount === 1 ? "1 Fahrt" : `${rideCount} Fahrten`;
  const names = rideNames.length > 0 ? `: ${rideNames.join("; ")}` : "";
  const absent = absentDrivers ? `, abwesend: ${absentDrivers}` : "";
  const blocked = blockedVehicles.length > 0 ? `. Gesperrt: ${blockedVehicles.join("; ")}` : "";
  return `${dayDialogFormatter.format(date)}, ${rides}${names}${absent}${blocked}`;
}

export function formatHourLabel(hour: number) {
  return `${String(hour).padStart(2, "0")}:00`;
}
