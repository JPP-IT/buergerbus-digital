import type { RideOccupancy } from '../../../types/DashboardRide'

function formatTime(timestamp: string, rideDate: string) {
  const date = timestamp.slice(0, 10)
  const time = timestamp.slice(11, 16)
  return date === rideDate ? time : `${date.slice(8, 10)}.${date.slice(5, 7)}. ${time}`
}

type RideOccupancyOverviewProps = {
  occupancy: RideOccupancy
}

export function RideOccupancyOverview({ occupancy }: RideOccupancyOverviewProps) {
  const rideDate = occupancy.abschnitte[0]?.startzeit.slice(0, 10)
  if (!rideDate) return null

  return (
    <section className="mt-3 rounded-xl border border-slate-200 bg-slate-50 p-3 text-sm text-slate-800">
      <h4 className="font-semibold">Plätze je Fahrtabschnitt</h4>
      <ul className="mt-2 space-y-1">
        {occupancy.abschnitte.map(({ startzeit, endzeit, belegt, frei }) => {
          const overbooked = belegt - occupancy.kapazitaet
          return (
            <li
              key={startzeit}
              className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1 rounded-lg bg-white px-3 py-2"
            >
              <span>{formatTime(startzeit, rideDate)} – {formatTime(endzeit, rideDate)} Uhr</span>
              <span className={overbooked > 0 ? 'font-semibold text-red-700' : 'font-semibold'}>
                {belegt} belegt · {frei} frei
                {overbooked > 0 ? ` · ${overbooked} überbucht` : ''}
              </span>
            </li>
          )
        })}
      </ul>
    </section>
  )
}
