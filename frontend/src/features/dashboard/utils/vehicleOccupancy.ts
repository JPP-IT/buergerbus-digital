import type { CalendarRide } from '../../../types/DashboardRide'
import type { Fahrzeug } from '../../../types/Fahrzeug'
import type { FahrzeugBelegung } from '../../../types/FahrzeugBelegung'
import { addDays, normalizeDate } from './dateUtils.ts'

const vehicleColors = [
  'bg-blue-600',
  'bg-emerald-700',
  'bg-fuchsia-700',
  'bg-amber-700',
  'bg-rose-600',
  'bg-slate-600',
]

// Not in the list, for example because the vehicle now belongs to another initiative.
const unknownVehicleColor = 'bg-slate-900'

export function getVehicleColor(vehicles: Fahrzeug[], vehicleId: number) {
  const index = vehicles.findIndex((vehicle) => vehicle.id === vehicleId)
  return index < 0 ? unknownVehicleColor : vehicleColors[index % vehicleColors.length]
}

// Splits the time into days, so a vehicle that comes back the next day is taken on both.
function splitByDay({ von, bis }: FahrzeugBelegung) {
  const start = new Date(von)
  const end = new Date(bis)
  const days: Array<{ date: Date; time: string; endTime: string }> = []

  for (let date = normalizeDate(start); date < end; date = addDays(date, 1)) {
    days.push({
      date,
      time: date < start ? von.slice(11, 16) : '00:00',
      endTime: addDays(date, 1) > end ? bis.slice(11, 16) : '24:00',
    })
  }

  return days
}

/** Calendar entries for guests: the name of the vehicle instead of everything about the ride. */
export function mapOccupancyToCalendar(occupancy: FahrzeugBelegung[], vehicles: Fahrzeug[]): CalendarRide[] {
  return occupancy
    .flatMap((entry) => splitByDay(entry).map((day) => ({ ...day, vehicleId: entry.fahrzeugId })))
    .map(({ date, time, endTime, vehicleId }, index) => ({
      id: index,
      date,
      type: 'standard',
      status: 'assigned',
      title: vehicles.find((vehicle) => vehicle.id === vehicleId)?.bezeichnung ?? 'Fahrzeug',
      time,
      endTime,
      fahrerId: null,
      fahrzeugId: vehicleId,
      driverName: '',
      createdByName: '',
      version: '',
      changedAt: null,
      changedByName: null,
      passengers: [],
      remarks: '',
      passengerCount: null,
      hasDriver: false,
      isOverview: true,
      vehicleColor: getVehicleColor(vehicles, vehicleId),
    }))
}
