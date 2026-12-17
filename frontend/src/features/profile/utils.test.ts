import { formatDateInput } from './utils.ts'

function assertEqual(actual: unknown, expected: unknown, label: string) {
  if (actual !== expected) {
    throw new Error(`${label}: expected ${String(expected)}, received ${String(actual)}`)
  }
}

// F15: a date of the profile, such as the G25, stays the same day when the profile is opened and saved
// again. Run with TZ=Europe/Berlin: as UTC, midnight there is the day before.
assertEqual(formatDateInput('2026-11-05T00:00:00'), '2026-11-05', 'midnight without a time zone keeps its day')
assertEqual(formatDateInput('2026-11-05'), '2026-11-05', 'a plain date stays')
assertEqual(formatDateInput('2027-03-28T00:00:00'), '2027-03-28', 'also on the day the clock changes')
assertEqual(formatDateInput(formatDateInput('2026-11-05T00:00:00')), '2026-11-05', 'saving twice keeps the day')
assertEqual(formatDateInput(''), '', 'no date stays empty')
assertEqual(formatDateInput(null), '', 'null stays empty')
assertEqual(formatDateInput('kein Datum'), '', 'no valid date gives an empty field')
