import { useEffect, useRef } from 'react'
import { ui } from '../../../design/ui'
import type { DutyTimeInput } from '../../../types/DutyTime'
import { Required, TimeField } from '../../rentals/components/PeriodFields'
import { weekdays } from '../utils'

export function DutyTimeFormFields({ form, onChange }: { form: DutyTimeInput; onChange: (changes: Partial<DutyTimeInput>) => void }) {
  const firstField = useRef<HTMLButtonElement>(null)

  // The form takes the place of the button that opened it.
  useEffect(() => { firstField.current?.focus() }, [])

  function toggle(day: number) {
    onChange({ wochentage: form.wochentage.includes(day) ? form.wochentage.filter((chosen) => chosen !== day) : [...form.wochentage, day].sort() })
  }

  return (
    <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
      <fieldset className="min-w-0 sm:col-span-2">
        <legend className={ui.label}>Wochentage <Required /></legend>
        <div className="mt-1 flex flex-wrap gap-2">
          {weekdays.map((name, index) => {
            const isChosen = form.wochentage.includes(index + 1)
            return (
              <button
                key={name}
                ref={index === 0 ? firstField : undefined}
                type="button"
                aria-pressed={isChosen}
                onClick={() => toggle(index + 1)}
                className={`min-h-11 rounded-xl border px-3 py-2 text-sm font-semibold transition focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[#0053a0] ${
                  isChosen ? 'border-[#0053a0] bg-[#0053a0] text-white' : 'border-slate-300 bg-white text-slate-700 hover:bg-slate-50'
                }`}
              >
                {name}
              </button>
            )
          })}
        </div>
      </fieldset>
      <TimeField label="Uhrzeit von" value={form.von} onChange={(von) => onChange({ von })} />
      <TimeField label="Uhrzeit bis" value={form.bis} onChange={(bis) => onChange({ bis })} />
    </div>
  )
}
