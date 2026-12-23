import { useId, type ReactNode } from "react";
import { Ban, Check, Printer, Route, Undo2 } from "lucide-react";

import { rideStatusMetadata } from "../../../config/rideStatusConfig";
import { describeDayPlan, type DayPlanPassenger, type DayPlanRide, type DayPlanStop } from "../utils/dayPlan";
import { toTelHref } from "../utils/phoneLink";

type DayPlanProps = {
  plan: DayPlanRide[];
  // Said instead of the list when there is no ride.
  emptyText: string;
  openRide: (rideId: number) => void;
  openPrint: () => void;
};

function Fact({ label, className = "", children }: { label: string; className?: string; children: ReactNode }) {
  return (
    <div className={`min-w-0 break-words ${className}`}>
      <dt className="inline font-semibold text-slate-700">{label}:</dt> <dd className="inline">{children}</dd>
    </div>
  );
}

function Stop({ label, stop }: { label: string; stop: DayPlanStop }) {
  return (
    <div className="min-w-0">
      <div className="text-xs font-semibold text-slate-500">{label}</div>
      {stop.time ? <div className="break-words font-semibold text-slate-800">{stop.time}</div> : null}
      <div className="break-words text-slate-700">{stop.address || "Keine Adresse"}</div>
    </div>
  );
}

function Phones({ phones }: { phones: DayPlanPassenger["phones"] }) {
  return phones.map(({ label, number }) => {
    const href = toTelHref(number);
    return (
      <span key={label} className="inline-flex min-w-0 flex-wrap items-center gap-x-1">
        <span className="text-slate-600">{label}:</span>
        {href ? (
          <a href={href} className="inline-flex min-h-11 items-center break-all font-medium text-[#0053a0] underline underline-offset-4 hover:text-[#003d73]">
            {number}
          </a>
        ) : (
          <span className="break-all font-medium text-slate-800">{number}</span>
        )}
      </span>
    );
  });
}

function PassengerRow({ passenger, position }: { passenger: DayPlanPassenger; position: number }) {
  const { returnTrip } = passenger;
  return (
    <li className="min-w-0 border-t border-slate-200 py-3 text-sm">
      <div className="flex flex-wrap items-center gap-x-3 gap-y-1">
        <span className="min-w-0 break-words text-base font-semibold text-slate-800">
          {position}. {passenger.name}
        </span>
        {passenger.isDone ? (
          <span className="inline-flex items-center gap-1 text-xs font-semibold text-emerald-800">
            <Check className="h-4 w-4" aria-hidden="true" />
            Abgehakt
          </span>
        ) : null}
        {passenger.needs.map((need) => (
          <span key={need} className="min-w-0 break-words rounded-lg bg-amber-100 px-2 py-0.5 text-xs font-semibold text-amber-900">
            {need}
          </span>
        ))}
      </div>
      <div className="mt-2 grid gap-3 sm:grid-cols-2">
        <Stop label="Einstieg" stop={passenger.pickup} />
        <Stop label="Ausstieg" stop={passenger.destination} />
      </div>
      {returnTrip ? (
        <div className="mt-3 rounded-xl border border-amber-200 bg-amber-50 px-3 py-2 text-amber-950">
          <div className="inline-flex items-center gap-1 text-xs font-semibold">
            <Undo2 className="h-3.5 w-3.5" aria-hidden="true" />
            Rückfahrt
          </div>
          {returnTrip.time ? <div className="break-words font-semibold">{returnTrip.time}</div> : null}
          <div className="break-words">
            {returnTrip.from || "-"} → {returnTrip.to || "-"}
          </div>
        </div>
      ) : null}
      {passenger.phones.length > 0 ? (
        <div className="mt-1 flex flex-wrap items-center gap-x-4">
          <Phones phones={passenger.phones} />
        </div>
      ) : null}
      {passenger.notes ? (
        <p className="mt-1 whitespace-pre-line break-words text-slate-700">
          <span className="font-semibold">Hinweise:</span> {passenger.notes}
        </p>
      ) : null}
    </li>
  );
}

function RideCard({ ride, openRide }: { ride: DayPlanRide; openRide: (rideId: number) => void }) {
  const headingId = useId();
  const status = rideStatusMetadata[ride.status];
  return (
    <li>
      <article aria-labelledby={headingId} className="min-w-0 rounded-2xl border border-slate-200 bg-white p-3 sm:p-4">
        <div className="flex flex-wrap items-start justify-between gap-x-4 gap-y-2">
          <div className="min-w-0 flex-1 basis-48">
            <div className="flex flex-wrap items-baseline gap-x-2">
              <span className="text-base font-bold text-[#0053a0]">{ride.timeRange}</span>
              {ride.timeNote ? <span className="min-w-0 break-words text-xs text-slate-600">{ride.timeNote}</span> : null}
            </div>
            <h3 id={headingId} className="break-words text-lg font-semibold leading-snug text-slate-800">
              {ride.title}
            </h3>
          </div>
          <div className="flex flex-wrap items-center gap-2">
            {ride.isVehicleBlocked ? (
              <span className="inline-flex items-center gap-1 rounded-lg border border-amber-300 bg-amber-50 px-2 py-1 text-xs font-semibold text-amber-900">
                <Ban className="h-3.5 w-3.5 shrink-0" aria-hidden="true" />
                Fahrzeug gesperrt
              </span>
            ) : null}
            {ride.tour ? (
              <span className="inline-flex items-center gap-1 break-words rounded-lg border border-slate-300 px-2 py-1 text-xs font-semibold text-slate-700">
                <Route className="h-3.5 w-3.5 shrink-0" aria-hidden="true" />
                Tour {ride.tour}
              </span>
            ) : null}
            <span className={`rounded-lg px-2 py-1 text-xs font-semibold text-white ${status.color}`}>{status.label}</span>
            <button
              type="button"
              onClick={() => openRide(ride.id)}
              aria-label={`Fahrt öffnen: ${ride.title}, ${ride.timeRange}`}
              className="min-h-11 rounded-xl border border-slate-300 bg-white px-3 py-2 text-sm font-semibold text-slate-700 transition hover:bg-slate-50"
            >
              Öffnen
            </button>
          </div>
        </div>

        <dl className="mt-2 grid gap-x-4 gap-y-1 text-sm text-slate-600 sm:grid-cols-[3fr_2fr]">
          {ride.driver ? (
            <Fact label="Fahrer">
              <span className={ride.isWithoutDriver ? "font-semibold text-amber-800" : undefined}>{ride.driver}</span>
            </Fact>
          ) : null}
          <Fact label="Fahrtart">{ride.typeLabel}</Fact>
          <Fact label="Fahrzeug">{ride.vehicle}</Fact>
          {!ride.isRental ? <Fact label="Fahrgäste">{ride.passengerCount}</Fact> : null}
          {ride.seats ? (
            <Fact label="Plätze" className="sm:col-span-2">
              {ride.seats}
            </Fact>
          ) : null}
          {ride.remarks ? (
            <Fact label="Bemerkungen" className="whitespace-pre-line sm:col-span-2">
              {ride.remarks}
            </Fact>
          ) : null}
        </dl>

        {ride.passengers.length > 0 ? (
          <ol className="mt-3" aria-label={`Fahrgäste: ${ride.title}`}>
            {ride.passengers.map((passenger, index) => (
              <PassengerRow key={passenger.id} passenger={passenger} position={index + 1} />
            ))}
          </ol>
        ) : null}
      </article>
    </li>
  );
}

/** Everything about the rides of a day that somebody planning or driving needs, without opening one of them (F10). */
export function DayPlan({ plan, emptyText, openRide, openPrint }: DayPlanProps) {
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="mt-4 min-w-0 sm:mt-5">
      <div className="mb-3 flex flex-wrap items-center justify-between gap-x-4 gap-y-2">
        <div className="min-w-0">
          <h2 id={headingId} className="text-xl font-bold text-slate-800">
            Tagesplan
          </h2>
          {plan.length > 0 ? <p className="text-sm text-slate-600">{describeDayPlan(plan)}</p> : null}
        </div>
        <button
          type="button"
          onClick={openPrint}
          className="inline-flex min-h-11 items-center gap-2 rounded-xl border border-slate-300 bg-white px-4 py-2 text-sm font-semibold text-slate-700 transition hover:bg-slate-50"
        >
          <Printer className="h-4 w-4" aria-hidden="true" />
          Drucken
        </button>
      </div>
      {plan.length > 0 ? (
        <ol className="space-y-3">
          {plan.map((ride) => (
            <RideCard key={ride.id} ride={ride} openRide={openRide} />
          ))}
        </ol>
      ) : (
        <p className="rounded-2xl border border-slate-200 bg-slate-50 px-4 py-3 text-sm text-slate-600">{emptyText}</p>
      )}
    </section>
  );
}
