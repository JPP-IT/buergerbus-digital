import type { RideStatus } from '../types/DashboardRide'

// White text on each colour reaches a contrast of at least 4.5:1 (F20).
export const rideStatusMetadata = {
  open: { label: 'Offene Fahrten', color: 'bg-amber-700' },
  assigned: { label: 'Zugewiesen', color: 'bg-blue-600' },
  completed: { label: 'Abgeschlossen', color: 'bg-emerald-700' },
  theme: { label: 'Themenfahrt', color: 'bg-fuchsia-700' },
  rental: { label: 'Vermietung', color: 'bg-red-700' },
  saved: { label: 'Nur gespeichert', color: 'bg-sky-700' },
} satisfies Record<RideStatus, { label: string; color: string }>

export const rideStatusLegend = Object.entries(rideStatusMetadata).map(([key, value]) => ({
  key: key as RideStatus,
  label: value.label,
  color: value.color,
}))
