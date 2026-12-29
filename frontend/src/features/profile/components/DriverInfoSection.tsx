import type { ProfileFormData } from '../types'
import { INPUT_LIMITS } from '../../../config/inputLimits'
import type { G25Errors } from '../utils'

type DriverInfoSectionProps = {
  formData: ProfileFormData
  g25Errors: G25Errors
  onInputChange: (field: keyof ProfileFormData, value: string) => void
}

export function DriverInfoSection({ formData, g25Errors, onInputChange }: DriverInfoSectionProps) {
  return (
    <>
      <div>
        <label htmlFor="driverLicense" className="block text-xs font-semibold text-slate-700">
          Führerscheinklasse
        </label>
        <input
          id="driverLicense"
          type="text"
          value={formData.driverLicense}
          maxLength={INPUT_LIMITS.shortText}
          onChange={(e) => onInputChange('driverLicense', e.target.value)}
          placeholder="z. B. B, BE, D1"
          className="mt-1 min-h-11 w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-base text-slate-700 outline-none sm:text-sm transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15"
        />
      </div>

      <div>
        <label htmlFor="lastG25" className="block text-xs font-semibold text-slate-700">
          Letzte G25
        </label>
        <input
          id="lastG25"
          type="date"
          value={formData.lastG25}
          onChange={(e) => onInputChange('lastG25', e.target.value)}
          aria-invalid={Boolean(g25Errors.lastG25)}
          aria-describedby={g25Errors.lastG25 ? 'lastG25-error' : undefined}
          className={`mt-1 min-h-11 w-full rounded-lg border bg-white px-3 py-2 text-base text-slate-700 outline-none sm:text-sm transition focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15 ${
            g25Errors.lastG25 ? 'border-red-400' : 'border-slate-300'
          }`}
        />
        {g25Errors.lastG25 ? <p id="lastG25-error" role="alert" className="mt-1 text-xs text-red-600">{g25Errors.lastG25}</p> : null}
      </div>

      <div>
        <label htmlFor="nextG25" className="block text-xs font-semibold text-slate-700">
          Nächste G25
        </label>
        <input
          id="nextG25"
          type="date"
          value={formData.nextG25}
          onChange={(e) => onInputChange('nextG25', e.target.value)}
          aria-invalid={Boolean(g25Errors.nextG25)}
          aria-describedby={g25Errors.nextG25 ? 'nextG25-error' : undefined}
          className={`mt-1 min-h-11 w-full rounded-lg border bg-white px-3 py-2 text-base text-slate-700 outline-none sm:text-sm transition focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15 ${
            g25Errors.nextG25 ? 'border-red-400' : 'border-slate-300'
          }`}
        />
        {g25Errors.nextG25 ? <p id="nextG25-error" role="alert" className="mt-1 text-xs text-red-600">{g25Errors.nextG25}</p> : null}
      </div>
    </>
  )
}
