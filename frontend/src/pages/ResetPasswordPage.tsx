import { useState, type FormEvent } from 'react'
import { ChevronLeft, LockKeyhole } from 'lucide-react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { AnswerInSight } from '../components/AnswerInSight'
import { useAuth } from '../context/AuthContext'
import LoginFooter from '../features/footer/components/LoginFooter'
import { resetPassword } from '../services/passwordReset'
import { isPasswordLongEnough, MIN_PASSWORD_LENGTH, passwordTooShort } from '../utils/password'
import { Eye, EyeOff } from 'lucide-react'

const texts = {
  reset: {
    title: 'Neues Passwort setzen',
    intro: `Gib ein neues Passwort mit mindestens ${MIN_PASSWORD_LENGTH} Zeichen für dein Konto ein.`,
    invalidLink: 'Der Reset-Link ist ungültig oder unvollständig.',
    submit: 'Passwort speichern',
    success: 'Passwort wurde erfolgreich zurückgesetzt. Du wirst zur Anmeldung weitergeleitet.',
    failure: 'Das Passwort konnte gerade nicht gesetzt werden.',
  },
  invitation: {
    title: 'Konto aktivieren',
    intro: `Wähle ein eigenes Passwort mit mindestens ${MIN_PASSWORD_LENGTH} Zeichen. Danach ist dein Konto aktiv und du kannst dich anmelden.`,
    invalidLink: 'Der Einladungslink ist ungültig oder unvollständig.',
    submit: 'Konto aktivieren',
    success: 'Dein Konto ist jetzt aktiv. Du wirst zur Anmeldung weitergeleitet.',
    failure: 'Dein Konto konnte gerade nicht aktiviert werden.',
  },
}

type ResetPasswordPageProps = {
  variant?: keyof typeof texts
}

function ResetPasswordPage({ variant = 'reset' }: ResetPasswordPageProps) {
  const text = texts[variant]
  const navigate = useNavigate()
  const { logout } = useAuth()
  const { hash, search } = useLocation()
  // Mails sent before the token moved behind "#" still carry it behind "?".
  const token = new URLSearchParams(hash.slice(1) || search).get('token') ?? ''
  const [password, setPassword] = useState('')
  const [confirmPassword, setConfirmPassword] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [successMessage, setSuccessMessage] = useState<string | null>(null)
  const [isSubmitting, setIsSubmitting] = useState(false)
  const [showPassword, setShowPassword] = useState(false)
  const [showConfirmPassword, setShowConfirmPassword] = useState(false)

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()

    if (!token) {
      setError(text.invalidLink)
      return
    }

    if (!password || !confirmPassword) {
      setError('Bitte beide Passwortfelder ausfüllen.')
      return
    }

    if (password !== confirmPassword) {
      setError('Die Passwörter stimmen nicht überein.')
      return
    }

    if (!isPasswordLongEnough(password)) {
      setError(passwordTooShort)
      return
    }

    setError(null)
    setIsSubmitting(true)

    try {
      await resetPassword({ token, newPassword: password }, text.failure)
      // Someone else may still be signed in here. Without this the login page would open their account.
      logout()
      setSuccessMessage(text.success)
      window.setTimeout(() => {
        navigate('/', { replace: true })
      }, 1800)
    } catch (err) {
      setError(err instanceof Error ? err.message : text.failure)
    } finally {
      setIsSubmitting(false)
    }
  }

  return (
    <main className="relative min-h-screen overflow-hidden bg-white px-5 py-8 text-slate-900 sm:px-6 lg:px-8">
      <div className="relative flex min-h-[calc(100vh-4rem)] w-full items-center justify-center">
        <section className="w-full max-w-md">
          <div className="w-full rounded-[2rem] border border-sky-100 bg-white p-6 narrow:p-4 shadow-[0_30px_80px_rgba(14,116,144,0.12)] sm:p-8">
            <div className="mb-8 space-y-4">
              <div className="inline-flex h-12 w-12 items-center justify-center rounded-2xl bg-sky-50 text-sky-700">
                <LockKeyhole className="h-6 w-6" aria-hidden="true" />
              </div>

              <div>
                <p className="text-sm font-semibold uppercase tracking-[0.2em] text-sky-700">
                  Bürgerbus Digital
                </p>
                <h1 className="mt-3 text-3xl font-semibold tracking-tight text-slate-900">
                  {text.title}
                </h1>
                <p className="mt-3 text-sm leading-6 text-slate-500 sm:text-base">
                  {text.intro}
                </p>
              </div>
            </div>

            {!token ? (
              <p className="rounded-2xl border border-rose-100 bg-rose-50 px-4 py-3 text-sm text-rose-700">
                {text.invalidLink}
              </p>
            ) : null}

            <form className="mt-6 space-y-4" onSubmit={handleSubmit} noValidate>
              <div className="space-y-2">
                <label htmlFor="new-password" className="text-sm font-medium text-slate-700">
                  Neues Passwort
                </label>

                <div className="relative">
                  <input
                    id="new-password"
                    type={showPassword ? 'text' : 'password'}
                    autoComplete="new-password"
                    value={password}
                    onChange={(event) => {
                      setPassword(event.target.value)
                      if (error) {
                        setError(null)
                      }
                    }}
                    placeholder="Neues Passwort eingeben"
                    aria-invalid={Boolean(error)}
                    className="w-full rounded-2xl border border-sky-200 bg-white px-4 py-4 pr-14 text-base text-slate-900 shadow-sm outline-none transition placeholder:text-slate-400 focus:border-sky-400 focus:ring-4 focus:ring-sky-100"
                  />

                  <button
                    type="button"
                    onClick={() => setShowPassword((v) => !v)}
                    aria-label={showPassword ? 'Passwort verbergen' : 'Passwort anzeigen'}
                    className="absolute right-1 top-1/2 inline-flex h-11 w-11 -translate-y-1/2 items-center justify-center rounded-xl text-slate-500 hover:text-slate-700 focus:outline-none focus-visible:ring-2 focus-visible:ring-sky-200"
                  >
                    {showPassword ? (
                      <EyeOff className="h-5 w-5" aria-hidden="true" />
                    ) : (
                      <Eye className="h-5 w-5" aria-hidden="true" />
                    )}
                  </button>
                </div>
              </div>

              <div className="space-y-2">
                <label htmlFor="confirm-password" className="text-sm font-medium text-slate-700">
                  Passwort wiederholen
                </label>

                <div className="relative">
                  <input
                    id="confirm-password"
                    type={showConfirmPassword ? 'text' : 'password'}
                    autoComplete="new-password"
                    value={confirmPassword}
                    onChange={(event) => {
                      setConfirmPassword(event.target.value)
                      if (error) {
                        setError(null)
                      }
                    }}
                    placeholder="Passwort wiederholen"
                    aria-invalid={Boolean(error)}
                    className="w-full rounded-2xl border border-sky-200 bg-white px-4 py-4 pr-14 text-base text-slate-900 shadow-sm outline-none transition placeholder:text-slate-400 focus:border-sky-400 focus:ring-4 focus:ring-sky-100"
                  />

                  <button
                    type="button"
                    onClick={() => setShowConfirmPassword((v) => !v)}
                    aria-label={showConfirmPassword ? 'Wiederholung verbergen' : 'Wiederholung anzeigen'}
                    className="absolute right-1 top-1/2 inline-flex h-11 w-11 -translate-y-1/2 items-center justify-center rounded-xl text-slate-500 hover:text-slate-700 focus:outline-none focus-visible:ring-2 focus-visible:ring-sky-200"
                  >
                    {showConfirmPassword ? (
                      <EyeOff className="h-5 w-5" aria-hidden="true" />
                    ) : (
                      <Eye className="h-5 w-5" aria-hidden="true" />
                    )}
                  </button>
                </div>
              </div>

              {error ? (
                <AnswerInSight role="alert" className="rounded-2xl border border-rose-100 bg-rose-50 px-4 py-3 text-sm text-rose-700">
                  {error}
                </AnswerInSight>
              ) : null}

              <div role="status" className={successMessage ? undefined : 'sr-only'}>
                {successMessage ? (
                  <AnswerInSight className="rounded-2xl border border-emerald-100 bg-emerald-50 px-4 py-3 text-sm text-emerald-700">
                    {successMessage}
                  </AnswerInSight>
                ) : null}
              </div>

              <button
                type="submit"
                disabled={isSubmitting || !token || Boolean(successMessage)}
                className="w-full rounded-full bg-sky-700 px-6 py-4 text-base font-semibold text-white shadow-[0_18px_40px_rgba(2,132,199,0.15)] transition hover:bg-sky-800 focus:outline-none focus-visible:ring-4 focus-visible:ring-sky-200 disabled:cursor-not-allowed disabled:opacity-60"
              >
                {isSubmitting ? 'Passwort wird gesetzt...' : text.submit}
              </button>
            </form>

            <div className="mt-8 flex justify-center">
              <Link
                to="/"
                className="inline-flex min-h-11 items-center gap-2 rounded-xl px-3 text-sm font-medium text-sky-700 transition hover:text-sky-800 hover:underline focus:outline-none focus-visible:ring-2 focus-visible:ring-sky-200"
              >
                <ChevronLeft className="h-4 w-4" aria-hidden="true" />
                Zurück zum Login
              </Link>
            </div>
          </div>

          <LoginFooter alwaysInNewTab />
        </section>
      </div>
    </main>
  )
}

export default ResetPasswordPage