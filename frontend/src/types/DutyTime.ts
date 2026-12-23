/** When a driver usually drives, week after week (F04). Rides outside of it are possible all the same. */
export type DutyTime = {
  id: number
  // 1 is Monday and 7 is Sunday.
  wochentag: number
  // "08:00:00"
  von: string
  bis: string
}

/** The same time for one or several days, "08:00". */
export type DutyTimeInput = {
  wochentage: number[]
  von: string
  bis: string
}
