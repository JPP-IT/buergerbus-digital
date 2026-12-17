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
assertEqual(toTelHref('06151 123456 / 0170 1234567'), null, 'two numbers with a slash are no link')
assertEqual(toTelHref('0170 1234567 oder 0171 7654321'), null, 'two numbers with a word are no link')
assertEqual(toTelHref('06257 82345 / 82346'), null, 'a second number after the slash is no link')
assertEqual(toTelHref('06257 82345/82346'), null, 'also without spaces around the slash')
assertEqual(toTelHref('06151 / 123456'), 'tel:06151123456', 'a slash with spaces after the area code goes')
assertEqual(toTelHref('+49 6151 / 123456'), 'tel:+496151123456', 'a slash after the country and area code goes')
assertEqual(toTelHref('(06151) / 12 34 56'), 'tel:06151123456', 'a slash after the area code in brackets goes')
assertEqual(toTelHref('0 61 51 / 12 34 56'), 'tel:06151123456', 'an area code in pairs of digits before the slash goes')
assertEqual(toTelHref('01 70 / 123 45 67'), 'tel:01701234567', 'a mobile code in pairs of digits too')
assertEqual(toTelHref('+49 61 51 / 12 34 56'), 'tel:+496151123456', 'also after the country code')
assertEqual(toTelHref('06257/82345 / 82346'), null, 'a second number after the second slash is no link')
assertEqual(toTelHref('8 23 45 / 8 23 46'), null, 'two local numbers in pairs of digits are no link')
assertEqual(toTelHref('82345 / 82346'), null, 'two local numbers are no link')
assertEqual(toTelHref('+352 12 34 56 / 12 34 57'), null, 'two numbers after a country code are no link')
assertEqual(toTelHref('+435522/12345'), 'tel:+43552212345', 'a country code written together with the area code goes')
assertEqual(toTelHref('+43 1 / 1234567'), 'tel:+4311234567', 'a short area code after another country code goes')
assertEqual(toTelHref('+49 (0)170 1234567'), 'tel:+491701234567', 'the zero in brackets goes')
assertEqual(toTelHref('Tel. +49 170 1234567'), 'tel:+491701234567', 'the plus after a word stays')
assertEqual(toTelHref('(+49) 170 1234567'), 'tel:+491701234567', 'the plus in brackets stays')
assertEqual(toTelHref('Handy: +49 (0)170 1234567'), 'tel:+491701234567', 'the zero in brackets goes after a word too')
assertEqual(toTelHref('12'), null, 'two digits are no number')
assertEqual(toTelHref(''), null, 'empty')
assertEqual(toTelHref(null), null, 'missing')
assertEqual(toTelHref('-'), null, 'a dash only')
