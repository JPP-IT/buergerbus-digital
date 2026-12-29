import { useCallback, useEffect, useLayoutEffect, useRef, useState, type FormEvent } from 'react'
import { useNavigate } from 'react-router-dom'
import { useOpenedEntry } from '../components/dialogs/useOpenedEntry'
import { AbsenceSection } from '../features/absences/components/AbsenceSection'
import { DutyTimeSection } from '../features/dutyTimes/components/DutyTimeSection'
import { MailSelection } from '../features/profile/components/MailSelection'
import { PasswordChangeForm } from '../features/profile/components/PasswordChangeForm'
import { ProfileActions } from '../features/profile/components/ProfileActions'
import { ProfileHeader } from '../features/profile/components/ProfileHeader'
import { ProfileInfoCard } from '../features/profile/components/ProfileInfoCard'
import { ThemeSettings } from '../features/profile/components/ThemeSettings'
import type { PasswordFormData, ProfileFormData } from '../features/profile/types'
import { useG25Check } from '../features/profile/useG25Check'
import { profileFields, toProfileForm } from '../features/profile/utils'
import { setStoredToken } from '../services/httpClient'
import { changePassword, updateUserProfile } from '../services/profile'
import { isPasswordLongEnough, passwordTooShort } from '../utils/password'
import { useAuth } from '../context/AuthContext'
import { useRoleVisibility } from '../hooks/useRoleVisibility'
import type { UserProfile } from '../types/UserProfile'

function ProfilePage() {
  const navigate = useNavigate()
  const { currentUser, isLoading, error, refreshProfile } = useAuth()
  const { hasFahrerRole } = useRoleVisibility()
  const [isSideMenuOpen, setIsSideMenuOpen] = useState(false)
  const [isSaving, setIsSaving] = useState(false)
  const [saveError, setSaveError] = useState<string | null>(null)
  const [saveSuccess, setSaveSuccess] = useState<string | null>(null)
  const [isChangingPassword, setIsChangingPassword] = useState(false)
  const [changePasswordError, setChangePasswordError] = useState<string | null>(null)
  const [changePasswordSuccess, setChangePasswordSuccess] = useState<string | null>(null)
  const [showCurrentPassword, setShowCurrentPassword] = useState(false)
  const [showNewPassword, setShowNewPassword] = useState(false)
  const [showConfirmPassword, setShowConfirmPassword] = useState(false)

  const [formData, setFormData] = useState<ProfileFormData>({
    username: '',
    email: '',
    firstName: '',
    lastName: '',
    phone: '',
    driverLicense: '',
    lastG25: '',
    nextG25: '',
    street: '',
    postCode: '',
    city: '',
    remarks: '',
  })

  const [passwordForm, setPasswordForm] = useState<PasswordFormData>({
    currentPassword: '',
    newPassword: '',
    confirmNewPassword: '',
  })

  const [phoneError, setPhoneError] = useState('')
  const g25 = useG25Check()
  // After saving, the profile is loaded again: the messages stay, they are only for another user gone.
  const shownUserId = useRef<number | null>(null)
  // What the form held when the server last answered. A field typed in since then keeps its text.
  const lastFormData = useRef<ProfileFormData>(formData)
  // While it is being saved, typing goes on. The answer needs what is in the form by then.
  const currentFormData = useRef<ProfileFormData>(formData)
  useLayoutEffect(() => { currentFormData.current = formData }, [formData])
  const { open, version, goOnFromCurrent, change: changedMeanwhile } = useOpenedEntry(profileFields)
  const [isTakingOver, setIsTakingOver] = useState(false)

  const fillForm = useCallback((user: UserProfile) => {
    const before = lastFormData.current
    const loaded = toProfileForm(user)
    lastFormData.current = loaded
    open({ form: loaded, version: user.version })
    setFormData((prev) => {
      const next = { ...loaded }
      for (const field of Object.keys(loaded) as Array<keyof ProfileFormData>) {
        if (prev[field] !== before[field]) next[field] = prev[field]
      }
      return next
    })
  }, [open])

  // The profile may have been loaded long ago, at the login.
  useEffect(() => { void refreshProfile() }, [refreshProfile])

  useEffect(() => {
    if (!currentUser || isTakingOver) return

    if (shownUserId.current === currentUser.id) {
      // Somebody else has changed the profile. Once something is typed the form stays as it is, and saving says what
      // has changed (F13).
      const loaded = lastFormData.current
      const isTyped = profileFields.some(({ keys }) => keys.some((key) => currentFormData.current[key] !== loaded[key]))
      if (currentUser.version !== version() && !isTyped) fillForm(currentUser)
      return
    }

    shownUserId.current = currentUser.id
    lastFormData.current = toProfileForm(currentUser)
    open({ form: lastFormData.current, version: currentUser.version })
    setFormData(lastFormData.current)
    setSaveError(null)
    setSaveSuccess(null)
    setChangePasswordError(null)
    setChangePasswordSuccess(null)
    setPasswordForm({
      currentPassword: '',
      newPassword: '',
      confirmNewPassword: '',
    })
  }, [currentUser, fillForm, isTakingOver, open, version])

  const userRoles = Array.from(new Set((currentUser?.roles ?? []).filter(Boolean)))
  const userId = currentUser ? String(currentUser.id) : '-'
  const initiativeName = currentUser?.initiative?.name ?? ''

  function closeSideMenu() {
    setIsSideMenuOpen(false)
  }

  function handleInputChange(field: keyof ProfileFormData, value: string) {
    setFormData((prev) => ({
      ...prev,
      [field]: value,
    }))

    if (field === 'phone') {
      const phoneRegex = /^[\d\s+()/-]*$/
      setPhoneError(value && !phoneRegex.test(value) ? 'Ungültige Telefonnummer' : '')
    }
    if (field === 'lastG25' || field === 'nextG25') g25.clear(field)
  }

  function handlePasswordInputChange(field: keyof PasswordFormData, value: string) {
    setPasswordForm((prev) => ({ ...prev, [field]: value }))
    setChangePasswordError(null)
    setChangePasswordSuccess(null)
  }

  // Until the current state is in the form, nothing can be typed.
  async function loadCurrent() {
    setIsTakingOver(true)
    const user = await refreshProfile()
    if (!user) throw new Error('Profil konnte nicht geladen werden.')
    lastFormData.current = toProfileForm(user)
    return { form: lastFormData.current, version: user.version }
  }

  async function handleSaveProfile() {
    if (!currentUser) {
      return
    }

    if (phoneError) {
      setSaveSuccess(null)
      setSaveError('Bitte prüfe die Telefonnummer.')
      return
    }

    setSaveError(null)
    setSaveSuccess(null)
    if (!g25.check(formData, lastFormData.current)) return

    const normalizeNullable = (value: string) => {
      const trimmed = value.trim()
      return trimmed.length === 0 ? null : trimmed
    }

    setIsSaving(true)

    try {
      const saved = await updateUserProfile(currentUser.id, {
        version: version(),
        username: normalizeNullable(formData.username) ?? '',
        vorname: normalizeNullable(formData.firstName),
        nachname: normalizeNullable(formData.lastName),
        strasse: normalizeNullable(formData.street),
        postleitzahl: normalizeNullable(formData.postCode),
        ort: normalizeNullable(formData.city),
        telefonnummer: normalizeNullable(formData.phone),
        fuehrerscheinklasse: normalizeNullable(formData.driverLicense),
        letzteG25: formData.lastG25 ? formData.lastG25 : null,
        naechsteG25: formData.nextG25 ? formData.nextG25 : null,
        bemerkung: normalizeNullable(formData.remarks),
        fahrer: hasFahrerRole
          ? {
              bemerkung: normalizeNullable(formData.remarks),
            }
          : null,
      }).catch(async (reason: unknown) => setFormData(await goOnFromCurrent(reason, currentFormData.current, loadCurrent)))
      if (!saved) return

      lastFormData.current = formData
      fillForm(saved)

      setSaveSuccess('Profil wurde gespeichert.')
      void refreshProfile()
    } catch (err) {
      setSaveError(err instanceof Error ? err.message : 'Profil konnte nicht gespeichert werden.')
    } finally {
      setIsSaving(false)
      setIsTakingOver(false)
    }
  }

  async function handleChangePassword(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setChangePasswordSuccess(null)

    const { currentPassword, newPassword, confirmNewPassword } = passwordForm

    if (!currentPassword || !newPassword || !confirmNewPassword) {
      setChangePasswordError('Bitte alle Passwortfelder ausfüllen.')
      return
    }

    if (newPassword === currentPassword) {
      setChangePasswordError('Neues Passwort darf nicht dem aktuellen Passwort entsprechen.')
      return
    }

    if (newPassword !== confirmNewPassword) {
      setChangePasswordError('Neues Passwort und Bestätigung stimmen nicht überein.')
      return
    }

    if (!isPasswordLongEnough(newPassword)) {
      setChangePasswordError(passwordTooShort)
      return
    }

    setIsChangingPassword(true)
    setChangePasswordError(null)

    try {
      const response = await changePassword({
        currentPassword,
        newPassword,
      })

      if (response.newToken) setStoredToken(response.newToken)
      setChangePasswordSuccess(response.message || 'Passwort wurde erfolgreich geändert.')
      setPasswordForm({
        currentPassword: '',
        newPassword: '',
        confirmNewPassword: '',
      })
    } catch (err) {
      setChangePasswordError(err instanceof Error ? err.message : 'Passwort konnte nicht geändert werden.')
    } finally {
      setIsChangingPassword(false)
    }
  }

  return (
    <main className="min-h-screen bg-slate-100 text-slate-900">
      <ProfileHeader
        isSideMenuOpen={isSideMenuOpen}
        onOpenSideMenu={() => setIsSideMenuOpen(true)}
        onCloseSideMenu={closeSideMenu}
        onNavigateToProfile={() => navigate('/profil')}
      />

      <div className="space-y-2 p-2 sm:space-y-3 sm:p-3 lg:space-y-4 lg:p-4">
        {hasFahrerRole && currentUser?.fahrer ? (
          <>
            <section aria-labelledby="absences-title" className="rounded-2xl border border-slate-200 bg-white p-4 shadow-sm sm:p-5">
              <h2 id="absences-title" className="mb-3 text-lg font-bold text-slate-800 sm:text-xl">Abwesenheiten</h2>
              <AbsenceSection
                key={currentUser.fahrer.id}
                driverId={currentUser.fahrer.id}
                hint="Trage ein, wann du nicht fahren kannst. Die Disposition deiner Initiative und die Admins sehen den Zeitraum und die Art."
              />
            </section>
            <section aria-labelledby="duty-times-title" className="rounded-2xl border border-slate-200 bg-white p-4 shadow-sm sm:p-5">
              <h2 id="duty-times-title" className="mb-3 text-lg font-bold text-slate-800 sm:text-xl">Dienstzeiten</h2>
              <DutyTimeSection
                key={currentUser.fahrer.id}
                driverId={currentUser.fahrer.id}
                hint="Trage ein, an welchen Wochentagen und zu welchen Zeiten du üblicherweise fährst. Die Disposition deiner Initiative und die Admins sehen das."
              />
            </section>
          </>
        ) : null}

        <section className="rounded-2xl border border-slate-200 bg-white p-4 shadow-sm sm:p-5">
          <fieldset disabled={isTakingOver} className="min-w-0">
            <ProfileInfoCard
              error={error}
              isLoading={isLoading}
              hasCurrentUser={Boolean(currentUser)}
              userRoles={userRoles}
              userId={userId}
              initiativeName={initiativeName}
              formData={formData}
              changedMeanwhile={changedMeanwhile}
              phoneError={phoneError}
              g25Errors={g25.errors}
              onInputChange={handleInputChange}
            />
          </fieldset>

          <PasswordChangeForm
            passwordForm={passwordForm}
            showCurrentPassword={showCurrentPassword}
            showNewPassword={showNewPassword}
            showConfirmPassword={showConfirmPassword}
            changePasswordSuccess={changePasswordSuccess}
            changePasswordError={changePasswordError}
            isChangingPassword={isChangingPassword}
            onSubmit={handleChangePassword}
            onPasswordFormChange={handlePasswordInputChange}
            onToggleCurrentPassword={() => setShowCurrentPassword((value) => !value)}
            onToggleNewPassword={() => setShowNewPassword((value) => !value)}
            onToggleConfirmPassword={() => setShowConfirmPassword((value) => !value)}
          />

          <ProfileActions
            isSaving={isSaving}
            saveSuccess={saveSuccess}
            saveError={saveError}
            onSaveProfile={handleSaveProfile}
          />
          <ThemeSettings />
          {currentUser ? <MailSelection key={currentUser.id} /> : null}
        </section>
      </div>
    </main>
  )
}

export default ProfilePage
