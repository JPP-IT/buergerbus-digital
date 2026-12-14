import type { Fahrzeug } from '../../../types/Fahrzeug'
import { getVehicleColor } from '../utils/vehicleOccupancy'

export function VehicleLegend({ vehicles }: { vehicles: Fahrzeug[] }) {
  return (
    <div className="mt-5 flex flex-wrap gap-x-6 gap-y-2 border-t border-slate-200 pt-5">
      {vehicles
        .filter((vehicle) => vehicle.aktiv)
        .map((vehicle) => (
          <div key={vehicle.id} className="inline-flex items-center gap-2 text-sm text-slate-500">
            <span className={`h-3 w-3 shrink-0 rounded-full ${getVehicleColor(vehicles, vehicle.id)}`} />
            {vehicle.bezeichnung} ({vehicle.kennzeichen})
          </div>
        ))}
    </div>
  )
}
