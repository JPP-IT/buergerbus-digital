/** A time in which a vehicle is not available, as wall-clock time in Europe/Berlin. A whole day ends at 00:00 of the next one. */
export type BlockedPeriod = {
  id: number
  fahrzeugId: number
  von: string
  bis: string
  // Only for the disposition and the administration.
  grund: string | null
}

export type BlockedPeriodInput = {
  von: string
  bis: string
  grund: string
}
