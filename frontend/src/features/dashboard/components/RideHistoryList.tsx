import type { RideHistoryEntry } from "../../../types/DashboardRide";
import { describeRideChange, describeWhenAndWho } from "../utils/rideHistory";

// Who changed what in a ride and when (F13), newest first.
export function RideHistoryList({ entries }: { entries: RideHistoryEntry[] }) {
  return (
    <ul className="space-y-2">
      {entries.map((entry, index) => (
        <li key={`${entry.zeitpunkt}-${index}`} className="break-words">
          <p className="font-semibold">
            {entry.art === "Angelegt" ? "Angelegt" : "Geändert"} {describeWhenAndWho(entry.zeitpunkt, entry.person)}
          </p>
          {entry.aenderungen.length > 0 ? (
            <ul className="mt-1 list-disc space-y-1 pl-5">
              {entry.aenderungen.map((change, changeIndex) => (
                <li key={changeIndex}>{describeRideChange(change)}</li>
              ))}
            </ul>
          ) : null}
        </li>
      ))}
    </ul>
  );
}
