import { Repeat } from "lucide-react";

import {
  describeSeriesRule,
  formatGermanDate,
  getSeriesDates,
  isoWeekdayOf,
  toSeriesRuleDto,
  validateSeriesRule,
  WEEKDAY_LABELS,
  type SeriesRepeat,
} from "../../utils/rideSeries";
import { isDateValue } from "../../utils/rideTimes";

import type { RideFormState, RideSeriesChange } from "../../types/rideFormTypes";

type RideSeriesSectionProps = {
  activeRideForm: RideFormState | null;
  isNewRide: boolean;
  updateRideSeries: (change: RideSeriesChange) => void;
};

const inputClassName =
  "rounded-xl border border-slate-300 bg-white px-3 py-2 text-slate-700 outline-none transition focus:border-[#0053a0] focus:ring-4 focus:ring-[#0053a0]/15";

const repeatOptions: Array<{ value: SeriesRepeat; label: string; unit: string }> = [
  { value: "none", label: "Keine (einzelne Fahrt)", unit: "" },
  { value: "daily", label: "Täglich", unit: "Tage" },
  { value: "weekly", label: "Wöchentlich", unit: "Wochen" },
  { value: "monthly", label: "Monatlich", unit: "Monate" },
];

// How often the ride of a new form repeats, with the dates that gives. A ride of a series offers the choice
// between this date alone and this date with the following ones.
export function RideSeriesSection({ activeRideForm, isNewRide, updateRideSeries }: RideSeriesSectionProps) {
  if (!activeRideForm) {
    return null;
  }

  if (!isNewRide) {
    return activeRideForm.loadedRide?.series ? (
      <SeriesScopeChoice activeRideForm={activeRideForm} updateRideSeries={updateRideSeries} />
    ) : null;
  }

  const { series, date } = activeRideForm;
  const rule = toSeriesRuleDto(series);
  const ruleError = rule && isDateValue(date) ? validateSeriesRule(rule, date) : null;
  const dates = rule && isDateValue(date) && !ruleError ? getSeriesDates(rule, date) : [];
  const unit = repeatOptions.find((option) => option.value === series.repeat)?.unit ?? "";
  const defaultWeekday = isDateValue(date) ? isoWeekdayOf(date) : null;

  function toggleWeekday(weekday: number) {
    // Without a choice the series repeats on the weekday of the date, so that day counts as chosen.
    const chosen = series.weekdays.length > 0 ? series.weekdays : defaultWeekday ? [defaultWeekday] : [];
    const weekdays = chosen.includes(weekday) ? chosen.filter((day) => day !== weekday) : [...chosen, weekday];
    updateRideSeries({ series: { weekdays } });
  }

  return (
    <div className="mt-6 rounded-2xl border border-slate-200 bg-slate-50/50 p-3">
      <label
        htmlFor="ride-repeat"
        className="inline-flex items-center gap-2 text-sm font-semibold text-slate-700"
      >
        <Repeat className="h-4 w-4 text-[#0053a0]" aria-hidden="true" />
        Wiederholung
      </label>
      <select
        id="ride-repeat"
        value={series.repeat}
        onChange={(event) => updateRideSeries({ series: { repeat: event.target.value as SeriesRepeat } })}
        className={`mt-2 w-full ${inputClassName}`}
      >
        {repeatOptions.map((option) => (
          <option key={option.value} value={option.value}>
            {option.label}
          </option>
        ))}
      </select>

      {series.repeat !== "none" ? (
        <div className="mt-3 space-y-3">
          <label className="flex flex-wrap items-center gap-2 text-sm text-slate-700">
            Alle
            <input
              type="number"
              min={1}
              max={99}
              value={series.interval}
              onChange={(event) => updateRideSeries({ series: { interval: event.target.value } })}
              className={`w-20 ${inputClassName}`}
              aria-label="Abstand der Wiederholung"
            />
            {unit}
          </label>

          {series.repeat === "weekly" ? (
            <fieldset>
              <legend className="text-sm text-slate-700">An diesen Tagen</legend>
              <div className="mt-2 flex flex-wrap gap-2">
                {WEEKDAY_LABELS.map((label, index) => {
                  const weekday = index + 1;
                  const isChosen = series.weekdays.length > 0 ? series.weekdays.includes(weekday) : weekday === defaultWeekday;
                  return (
                    <button
                      key={label}
                      type="button"
                      aria-pressed={isChosen}
                      onClick={() => toggleWeekday(weekday)}
                      className={`min-h-10 min-w-11 rounded-xl border px-3 py-1 text-sm font-semibold transition ${
                        isChosen
                          ? "border-[#0053a0] bg-[#0053a0] text-white"
                          : "border-slate-300 bg-white text-slate-600 hover:bg-slate-100"
                      }`}
                    >
                      {label}
                    </button>
                  );
                })}
              </div>
            </fieldset>
          ) : null}

          {series.repeat === "monthly" ? (
            <p className="text-xs text-slate-500">
              Immer am selben Tag des Monats. Hat ein Monat diesen Tag nicht, gilt sein letzter Tag.
            </p>
          ) : null}

          <fieldset className="flex flex-col gap-2 text-sm text-slate-700 sm:flex-row sm:flex-wrap sm:items-center sm:gap-4">
            <legend className="sr-only">Ende der Serie</legend>
            <label className="inline-flex items-center gap-2">
              <input
                type="radio"
                name="series-end"
                checked={series.endMode === "count"}
                onChange={() => updateRideSeries({ series: { endMode: "count" } })}
                className="h-4 w-4 accent-[#0053a0]"
              />
              Anzahl Termine
              <input
                type="number"
                min={2}
                max={366}
                value={series.count}
                disabled={series.endMode !== "count"}
                onChange={(event) => updateRideSeries({ series: { count: event.target.value } })}
                className={`w-24 ${inputClassName} disabled:bg-slate-100`}
                aria-label="Anzahl Termine"
              />
            </label>
            <label className="inline-flex flex-wrap items-center gap-2">
              <input
                type="radio"
                name="series-end"
                checked={series.endMode === "until"}
                onChange={() => updateRideSeries({ series: { endMode: "until" } })}
                className="h-4 w-4 accent-[#0053a0]"
              />
              bis einschließlich
              <input
                type="date"
                value={series.until}
                min={date || undefined}
                disabled={series.endMode !== "until"}
                onChange={(event) => updateRideSeries({ series: { until: event.target.value } })}
                className={`${inputClassName} disabled:bg-slate-100`}
                aria-label="Letzter möglicher Tag der Serie"
              />
            </label>
          </fieldset>

          {ruleError ? (
            <p className="text-sm font-medium text-red-700">{ruleError}</p>
          ) : dates.length > 0 ? (
            <p className="text-sm text-slate-600">
              <span className="font-semibold text-slate-700">{dates.length} Termine:</span>{" "}
              {dates.length <= 6
                ? dates.map(formatGermanDate).join(", ")
                : `${dates.slice(0, 4).map(formatGermanDate).join(", ")} … bis ${formatGermanDate(dates[dates.length - 1])}`}
              {dates[0] !== date ? ". Das gewählte Datum passt nicht zur Regel und wird nicht angelegt." : null}
            </p>
          ) : null}
          <p className="text-xs text-slate-500">
            Jeder Termin wird eine eigene Fahrt und lässt sich später einzeln ändern oder löschen. Die Regel selbst
            lässt sich nicht nachträglich ändern.
          </p>
        </div>
      ) : null}
    </div>
  );
}

function SeriesScopeChoice({ activeRideForm, updateRideSeries }: Omit<RideSeriesSectionProps, "isNewRide"> & { activeRideForm: RideFormState }) {
  const series = activeRideForm.loadedRide!.series!;
  const isFollowing = activeRideForm.seriesScope === "following";

  return (
    <div className="mt-6 rounded-2xl border border-[#0053a0]/25 bg-[#0053a0]/5 p-3">
      <p className="inline-flex items-center gap-2 text-sm font-semibold text-slate-700">
        <Repeat className="h-4 w-4 text-[#0053a0]" aria-hidden="true" />
        Termin einer Serie ({describeSeriesRule(series.rule)})
      </p>
      {series.changedOnItsOwn ? (
        <p className="mt-1 text-xs text-slate-500">Dieser Termin wurde schon einzeln geändert.</p>
      ) : null}

      <fieldset className="mt-2 flex flex-col gap-1 text-sm text-slate-700">
        <legend className="sr-only">Was die Änderung betrifft</legend>
        <label className="inline-flex min-h-10 items-center gap-2">
          <input
            type="radio"
            name="series-scope"
            checked={!isFollowing}
            onChange={() => updateRideSeries({ seriesScope: "single" })}
            className="h-4 w-4 accent-[#0053a0]"
          />
          Nur diesen Termin ändern
        </label>
        <label className="inline-flex min-h-10 items-center gap-2">
          <input
            type="radio"
            name="series-scope"
            checked={isFollowing}
            onChange={() => updateRideSeries({ seriesScope: "following" })}
            className="h-4 w-4 accent-[#0053a0]"
          />
          Diesen und alle folgenden Termine ändern
        </label>
      </fieldset>

      {isFollowing ? (
        <div className="mt-1 space-y-1">
          <label className="inline-flex min-h-10 items-center gap-2 text-sm text-slate-700">
            <input
              type="checkbox"
              checked={activeRideForm.includeChangedDates}
              onChange={(event) => updateRideSeries({ includeChangedDates: event.target.checked })}
              className="h-4 w-4 accent-[#0053a0]"
            />
            Auch einzeln geänderte Termine anpassen
          </label>
          <p className="text-xs text-slate-500">
            Übernommen wird nur, was hier geändert wird. Abgeschlossene Termine und Termine mit abgehakten
            Fahrgästen bleiben, wie sie sind. Das Datum lässt sich nur für einen einzelnen Termin ändern.
          </p>
        </div>
      ) : null}
    </div>
  );
}
