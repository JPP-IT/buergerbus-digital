import { toTelHref } from './phoneLink.ts'

function assertEqual(actual: unknown, expected: unknown, label: string) {
  if (actual !== expected) {
    throw new Error(`${label}: expected ${String(expected)}, received ${String(actual)}`)
  }
}

// F15: the phone number of a passenger is a link that calls it.
assertEqual(toTelHref('0170 1234567'), 'tel:01701234567', 'spaces go')
assertEqual(toTelHref('(06151) 12 34-56'), 'tel:06151123456', 'brackets and dashes go')
assertEqual(toTelHref('06151/123456'), 'tel:06151123456', 'a slash goes')
assertEqual(toTelHref(' +49 170 1234567 '), 'tel:+491701234567', 'the plus at the start stays')
assertEqual(toTelHref('0170+123'), 'tel:0170123', 'a plus inside goes')
assertEqual(toTelHref('Tel. 0170 1234567 (mobil)'), 'tel:01701234567', 'words go')
assertEqual(toTelHref('12'), null, 'two digits are no number')
assertEqual(toTelHref(''), null, 'empty')
assertEqual(toTelHref(null), null, 'missing')
assertEqual(toTelHref('-'), null, 'a dash only')
