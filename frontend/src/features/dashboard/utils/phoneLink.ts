// A tel: link for a phone number as it was entered, so that a driver can call with one tap (F15).
// Spaces, slashes, dashes and brackets go; a plus counts only at the start. Without at least three
// digits the number is no number, and there is no link.
export function toTelHref(phone: string | null | undefined): string | null {
  const kept = (phone ?? '').trim().replace(/[^\d+]/g, '')
  const number = kept.startsWith('+')
    ? `+${kept.slice(1).replace(/\+/g, '')}`
    : kept.replace(/\+/g, '')
  return (number.match(/\d/g)?.length ?? 0) >= 3 ? `tel:${number}` : null
}
