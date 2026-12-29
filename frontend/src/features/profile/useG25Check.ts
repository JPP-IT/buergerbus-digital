import { useState } from 'react'
import { flushSync } from 'react-dom'
import type { ProfileFormData } from './types'
import { findG25Errors, g25Fields, type G25Errors, type G25Field } from './utils'

/** Says at the field what is wrong with a date of the G25. The name of each field is its id, too. */
export function useG25Check() {
  const [errors, setErrors] = useState<G25Errors>({})

  function check(form: ProfileFormData, saved: ProfileFormData) {
    const found = findG25Errors(form, saved, (field) =>
      (document.getElementById(field) as HTMLInputElement | null)?.validity.badInput === true)
    // Drawn first, so that a screen reader reads it with the field.
    flushSync(() => setErrors(found))
    const wrong = g25Fields.find((field) => found[field])
    if (!wrong) return true
    document.getElementById(wrong)?.focus()
    document.getElementById(`${wrong}-error`)?.scrollIntoView({ block: 'nearest' })
    return false
  }

  const clear = (field: G25Field) => setErrors((current) => ({ ...current, [field]: undefined }))

  return { errors, check, clear, clearAll: () => setErrors({}) }
}
