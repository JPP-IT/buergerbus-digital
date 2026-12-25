/** "1 Fahrt", "3 Fahrten", "0 Fahrten". */
export function countOf(count: number, one: string, many: string) {
  return `${count} ${count === 1 ? one : many}`
}
