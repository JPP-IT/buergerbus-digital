// A tel: link for a phone number as it was entered, so that a driver can call with one tap (F15).
// The field is free text: only a single number becomes a link, two numbers or a number with further
// digits stay plain text. The zero in "+49 (0)" is not dialled.
export function toTelHref(phone: string | null | undefined): string | null {
  // A word before the number, such as "Tel.", is left out, and the plus of "(+49)" counts as the first character.
  const text = (phone ?? '').replace(/^[^\d+]+/, '').trim().replace(/^((?:\+|00)\d{1,3}[\s)./-]*)\(0\)/, '$1')
  const numbers = text.split(/[^\d\s()+./-]+/).filter((part) => /\d/.test(part))
  if (numbers.length !== 1) return null
  // A slash after the area code belongs to the number, as in "06151 / 123456" or "0 61 51 / 12 34 56": an area
  // code starts with a zero or follows the country code and has at most five more digits. After a whole number,
  // as in "06257 82345 / 82346" or "8 23 45 / 8 23 46", it adds a second one, and that is no link either.
  const beforeSlash = numbers[0].slice(0, Math.max(0, numbers[0].lastIndexOf('/')))
  const areaCode = beforeSlash.replace(/^(?:\+|00)\s*(?:4[139]|\d{1,3}(?!\d))?/, '0').replace(/\D/g, '')
  if (beforeSlash && !/^0\d{0,5}$/.test(areaCode)) return null
  const number = numbers[0].trim().replace(/(?!^\+)\D/g, '')
  const digits = number.replace(/\D/g, '').length
  return digits >= 3 && digits <= 15 ? `tel:${number}` : null
}
