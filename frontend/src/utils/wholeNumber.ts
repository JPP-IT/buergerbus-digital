// Plain digits, or with a dot or a space between the thousands. In German the dot separates the thousands, while
// Number('123.000') is 123.
export const WHOLE_NUMBER = String.raw`(?:\d+|\d{1,3}(?<gap>[.\s])\d{3}(?:\k<gap>\d{3})*)`

const ONLY_WHOLE_NUMBER = new RegExp(`^${WHOLE_NUMBER}$`)

/** A whole number as people type it, "1095" or "1.095". Null for everything that could also mean another number. */
export function parseWholeNumber(text: string) {
  const number = text.trim()
  return ONLY_WHOLE_NUMBER.test(number) ? Number(number.replace(/\D/g, '')) : null
}
