import type { UserProfile } from '../../types/UserProfile'
import { mergeEntry } from '../../utils/mergeFields.ts'
import { findG25Errors, formatDateInput, profileFields, toProfileForm } from './utils.ts'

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

// F13: every field that the form saves is compared when somebody else has saved the profile meanwhile. Nobody can
// change the e-mail address here.
const profile = {
  id: 3, username: 'fahrer.test', email: 'fahrer@example.invalid', aktiv: true, roles: ['fahrer'], accountStatus: 'active', version: 'Stand 1',
  letzteG25: '2026-11-05T00:00:00', bemerkung: null,
} satisfies UserProfile
const opened = toProfileForm(profile)
assertEqual(profileFields.flatMap(({ keys }) => keys).concat('email').sort().join(), Object.keys(opened).sort().join(), 'no field is left out')

// F13: a date of the G25 has to be one, of the years that the server takes.
const errorsOf = (changes: Partial<typeof opened>, saved = opened, incomplete = '') =>
  Object.keys(findG25Errors({ ...opened, ...changes }, saved, (field) => field === incomplete)).join()
assertEqual(errorsOf({ nextG25: '2020-01-01' }), '', 'the first day')
assertEqual(errorsOf({ nextG25: '2100-12-31' }), '', 'the last day')
assertEqual(errorsOf({ nextG25: '2019-12-31' }), 'nextG25', 'the day before the first one')
assertEqual(errorsOf({ nextG25: '20200-01-01' }), 'nextG25', 'a digit too many')
assertEqual(errorsOf({ lastG25: '0027-03-15', nextG25: '0027-03-15' }), 'lastG25,nextG25', 'a year of two digits')
assertEqual(errorsOf({ lastG25: '0027-03-15' }, { ...opened, lastG25: '0027-03-15' }), '', 'a former date stays')
assertEqual(errorsOf({ lastG25: '' }), '', 'a date can be left out')
assertEqual(errorsOf({ lastG25: '' }, opened, 'lastG25'), 'lastG25', 'only half of a date is not left out')

const merged = mergeEntry(profileFields, opened, { ...opened, lastG25: '2026-12-01', remarks: 'Von mir' }, toProfileForm({ ...profile, letzteG25: '2026-11-30T00:00:00', ort: 'Neustadt' }))
assertEqual(merged.changedByBoth.join(), 'Letzte G25: 30.11.2026', 'a date is named as people read it')
assertEqual(merged.takenOver.join(), 'Ort', 'only what somebody else has changed is new')
assertEqual([merged.form.lastG25, merged.form.city, merged.form.remarks].join(), '2026-12-01,Neustadt,Von mir', 'the own entries stay')
