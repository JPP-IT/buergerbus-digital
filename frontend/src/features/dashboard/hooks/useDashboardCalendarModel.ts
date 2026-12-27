import { useMemo } from "react";

import type { CalendarRide } from "../../../types/DashboardRide";
import { addDays, normalizeDate, toDateKey } from "../utils/dateUtils";
import {
  buildCalendarDays,
  formatDialogHeading,
  formatMonthHeading,
  type CalendarView,
} from "../utils/calendarViewUtils";
import { normalizeName } from "../utils/nameUtils";
import { compareRidesOnDay, getLastDay } from "../utils/rideDisplayUtils";

type UseDashboardCalendarModelParams = {
  calendarRides: CalendarRide[];
  selectedFilter: string;
  currentDriverNames: string[];
  currentMonth: Date;
  selectedDate: Date;
  selectedView: CalendarView;
};

export function isShownByFilter(ride: CalendarRide, selectedFilter: string, currentDriverNames: string[]) {
  if (selectedFilter === "Offene Fahrten") {
    return ride.status === "open";
  }

  return selectedFilter !== "Meine Fahrten" || currentDriverNames.includes(normalizeName(ride.driverName));
}

export function useDashboardCalendarModel({
  calendarRides,
  selectedFilter,
  currentDriverNames,
  currentMonth,
  selectedDate,
  selectedView,
}: UseDashboardCalendarModelParams) {
  const filteredCalendarRides = useMemo(
    () => calendarRides.filter((ride) => isShownByFilter(ride, selectedFilter, currentDriverNames)),
    [calendarRides, currentDriverNames, selectedFilter],
  );

  const ridesByDay = useMemo(() => {
    return filteredCalendarRides.reduce<Map<string, CalendarRide[]>>(
      (acc, ride) => {
        const addToDay = (date: Date) => {
          const key = toDateKey(date);
          const list = acc.get(key) ?? [];
          acc.set(key, [...list, ride].sort((left, right) => compareRidesOnDay(left, right, date)));
        };

        if (ride.type === "rental" && ride.dateBis) {
          let current = normalizeDate(new Date(ride.date));
          const end = normalizeDate(getLastDay(ride));

          while (current.getTime() <= end.getTime()) {
            addToDay(current);
            current = addDays(current, 1);
          }

          return acc;
        }

        addToDay(ride.date);

        return acc;
      },
      new Map(),
    );
  }, [filteredCalendarRides]);

  const activeCalendarDays = useMemo(
    () => buildCalendarDays(selectedView, currentMonth, selectedDate),
    [currentMonth, selectedDate, selectedView],
  );

  // Week and day follow the selected day, which can lie in one of the neighbouring months the month also shows.
  const headingDate = selectedView === "Monat" ? currentMonth : selectedDate;
  const monthHeading = useMemo(
    () => formatMonthHeading(headingDate),
    [headingDate],
  );
  const dialogHeading = useMemo(
    () => formatDialogHeading(selectedDate),
    [selectedDate],
  );
  const selectedDayRides = useMemo(
    () => ridesByDay.get(toDateKey(selectedDate)) ?? [],
    [ridesByDay, selectedDate],
  );
  const hasDriverDayView = useMemo(
    () => selectedDayRides.some((ride) => ride.type !== "rental"),
    [selectedDayRides],
  );

  return {
    filteredCalendarRides,
    ridesByDay,
    activeCalendarDays,
    monthHeading,
    dialogHeading,
    selectedDayRides,
    hasDriverDayView,
  };
}
