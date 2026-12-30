import { ChangedMeanwhileNotice } from '../../../components/dialogs/ChangedMeanwhileNotice'
import type { EntryChange } from '../../../components/dialogs/useOpenedEntry'
import { NO_AUTOFILL } from '../../../utils/autofill'
import type { ProfileFormData } from '../types'
import { INPUT_LIMITS } from '../../../config/inputLimits'
import { formatRoleLabel, type G25Errors } from '../utils'
import { DriverInfoSection } from './DriverInfoSection'

type ProfileInfoCardProps = {
  error: string | null
  isLoading: boolean
  hasCurrentUser: boolean
  userRoles: string[]
  userId: string
  initiativeName: string
  formData: ProfileFormData
  changedMeanwhile: EntryChange | null
  phoneError: string
  g25Errors: G25Errors
  onInputChange: (field: keyof ProfileFormData, value: string) => void
}

export function ProfileInfoCard({
  error,
  isLoading,
  hasCurrentUser,
  userRoles,
  userId,
  initiativeName,
  formData,
  changedMeanwhile,
  phoneError,
  g25Errors,
  onInputChange,
}: ProfileInfoCardProps) {
  return (
    <>
      {error ? (
        <p className="mb-4 rounded-xl border border-rose-200 bg-rose-50 px-4 py-3 text-sm text-rose-700">
          {error}
        </p>
      ) : null}

      {isLoading && !hasCurrentUser ? (
        <p className="mb-4 text-sm text-slate-500">Profil wird geladen...</p>
      ) : null}
      <div className="mb-4 border-b border-slate-200 pb-3">
        <h2 className="text-lg font-bold text-slate-800 sm:text-xl">Profil</h2>
      </div>

      <div className="mb-6">
        <p className="mb-2 text-xs font-semibold uppercase tracking-wide text-slate-500">
          Rollen
        </p>
        <div className="flex flex-wrap gap-2">
          {userRoles.length > 0 ? (
            userRoles.map((role) => (
              <span
                key={role}
                className="rounded-full bg-[#0053a0] px-3 py-1.5 text-xs font-semibold text-white"
              >
                {formatRoleLabel(role)}
              </span>
            ))
          ) : (
            <span className="text-xs text-slate-400">Keine Rollen zugewiesen</span>
          )}
        </div>
      </div>

      <ChangedMeanwhileNotice change={changedMeanwhile} className="mb-4 scroll-my-3" />

      <div className="grid gap-4 lg:grid-cols-2">
        <div>
          <label htmlFor="userId" className="block text-xs font-semibold text-slate-700">
            Benutzer-ID
          </label>
          <input
            id="userId"
            type="text"
            value={userId}
            disabled
            className="mt-1 min-h-11 w-full rounded-lg border border-slate-300 bg-slate-50 px-3 py-2 text-base text-slate-700 outline-none sm:text-sm cursor-not-allowed"
          />
        </div>

        <div>
          <label htmlFor="username" className="block text-xs font-semibold text-slate-700">
            Benutzername
          </label>
          <input
            id="username"
            type="text"
            value={formData.username}
            maxLength={INPUT_LIMITS.username}
            onChange={(e) => onInputChange('username', e.target.value)}
            className="mt-1 min-h-11 w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-base text-slate-700 outline-none sm:text-sm transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15"
          />
        </div>

        <div>
          <label htmlFor="email" className="block text-xs font-semibold text-slate-700">
            E-Mail-Adresse
          </label>
          <input
            id="email"
            type="email"
            value={formData.email}
            disabled
            placeholder="email@example.de"
            className="mt-1 min-h-11 w-full rounded-lg border border-slate-300 bg-slate-50 px-3 py-2 text-base text-slate-700 outline-none sm:text-sm cursor-not-allowed"
          />
        </div>

        <div>
          <label htmlFor="initiative" className="block text-xs font-semibold text-slate-700">
            Initiative
          </label>
          <input
            id="initiative"
            type="text"
            value={initiativeName || 'Nicht gesetzt'}
            disabled
            className="mt-1 min-h-11 w-full rounded-lg border border-slate-300 bg-slate-50 px-3 py-2 text-base text-slate-700 outline-none sm:text-sm cursor-not-allowed"
          />
        </div>

        <div>
          <label className="block text-xs font-semibold text-slate-700">
            Vorname
            <input
              type="text"
              autoComplete={NO_AUTOFILL}
              value={formData.firstName}
              maxLength={INPUT_LIMITS.text}
              onChange={(e) => onInputChange('firstName', e.target.value)}
              placeholder="z. B. Max"
              className="mt-1 font-normal min-h-11 w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-base text-slate-700 outline-none sm:text-sm transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15"
            />
          </label>
        </div>

        <div>
          <label className="block text-xs font-semibold text-slate-700">
            Nachname
            <input
              type="text"
              autoComplete={NO_AUTOFILL}
              value={formData.lastName}
              maxLength={INPUT_LIMITS.text}
              onChange={(e) => onInputChange('lastName', e.target.value)}
              placeholder="z. B. Mustermann"
              className="mt-1 font-normal min-h-11 w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-base text-slate-700 outline-none sm:text-sm transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15"
            />
          </label>
        </div>

        <div>
          <label className="block text-xs font-semibold text-slate-700">
            Telefonnummer
            <input
              type="tel"
              autoComplete={NO_AUTOFILL}
              value={formData.phone}
              maxLength={INPUT_LIMITS.shortText}
              onChange={(e) => onInputChange('phone', e.target.value)}
              placeholder="+49 170 1002003"
              className={`mt-1 font-normal min-h-11 w-full rounded-lg border bg-white px-3 py-2 text-base text-slate-700 outline-none sm:text-sm transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15 ${
                phoneError ? 'border-red-400' : 'border-slate-300'
              }`}
            />
          </label>
          {phoneError && <p className="mt-1 text-xs text-red-600">{phoneError}</p>}
        </div>

        <DriverInfoSection formData={formData} g25Errors={g25Errors} onInputChange={onInputChange} />
      </div>

      <div className="mt-4">
        <label className="block text-xs font-semibold text-slate-700">
          Straße
          <input
            type="text"
            autoComplete={NO_AUTOFILL}
            value={formData.street}
            maxLength={INPUT_LIMITS.text}
            onChange={(e) => onInputChange('street', e.target.value)}
            placeholder="Musterstraße 123"
            className="mt-1 font-normal min-h-11 w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-base text-slate-700 outline-none sm:text-sm transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15"
          />
        </label>
      </div>

      <div className="grid gap-4 lg:grid-cols-2 mt-4">
        <div>
          <label className="block text-xs font-semibold text-slate-700">
            Postleitzahl
            <input
              type="text"
              autoComplete={NO_AUTOFILL}
              value={formData.postCode}
              maxLength={INPUT_LIMITS.shortText}
              onChange={(e) => onInputChange('postCode', e.target.value)}
              placeholder="12345"
              className="mt-1 font-normal min-h-11 w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-base text-slate-700 outline-none sm:text-sm transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15"
            />
          </label>
        </div>

        <div>
          <label className="block text-xs font-semibold text-slate-700">
            Ort
            <input
              type="text"
              autoComplete={NO_AUTOFILL}
              value={formData.city}
              maxLength={INPUT_LIMITS.text}
              onChange={(e) => onInputChange('city', e.target.value)}
              placeholder="Berlin"
              className="mt-1 font-normal min-h-11 w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-base text-slate-700 outline-none sm:text-sm transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15"
            />
          </label>
        </div>
      </div>

      <div className="mt-4">
        <label htmlFor="remarks" className="block text-xs font-semibold text-slate-700">
          Bemerkung
        </label>
        <textarea
          id="remarks"
          value={formData.remarks}
          maxLength={INPUT_LIMITS.remark}
          onChange={(e) => onInputChange('remarks', e.target.value)}
          placeholder="Bemerkungen..."
          rows={3}
          className="mt-1 min-h-11 w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-base text-slate-700 outline-none sm:text-sm transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15"
        />
      </div>

    </>
  )
}
