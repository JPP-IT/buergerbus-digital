import { type ReactNode, useCallback, useEffect, useRef, useState } from 'react'
import { CircleUserRound, Menu, Search } from 'lucide-react'
import { useNavigate } from 'react-router-dom'
import type { FahrerListItem } from '../types/FahrerListItem'
import type { Absence } from '../types/Absence'
import type { DutyTime } from '../types/DutyTime'
import { getAbsences } from '../services/absenceApi'
import { getAllFahrer } from '../services/fahrerList'
import { AbsenceSection } from '../features/absences/components/AbsenceSection'
import { AbsenceSummary } from '../features/absences/components/AbsenceSummary'
import { DriverEditDialog } from '../features/drivers/components/DriverEditDialog'
import { DriverFilters } from '../features/drivers/components/DriverFilters'
import { SelfRegistrationSetting } from '../features/drivers/components/SelfRegistrationSetting'
import { DutyTimeSection } from '../features/dutyTimes/components/DutyTimeSection'
import { summarizeDutyTimes } from '../features/dutyTimes/utils'
import {
  filterDrivers,
  formatServiceStart,
  getAbsencesOfDriver,
  getFilterDay,
  noDriverFilter,
  sortDrivers,
  type DriverFilter,
  type DriverOrder,
} from '../features/drivers/utils'
import { toDateKey } from '../features/dashboard/utils/dateUtils'
import { formatDay } from '../features/rentals/utils'
import { AnswerInSight } from '../components/AnswerInSight'
import { DialogFrame } from '../components/dialogs/DialogFrame'
import { ui } from '../design/ui'
import UserMenuButton from '../components/UserMenuButton'
import ProtectedSideMenu from '../components/ProtectedSideMenu'
import { useAuth } from '../context/AuthContext'
import { useInitiative } from '../context/InitiativeContext'
import { useRoleVisibility } from '../hooks/useRoleVisibility'

type DriverDialog = 'absences' | 'dutyTimes' | 'profile'

function FahrerinfosPage() {
  const navigate = useNavigate()
  const { activeInitiativeId } = useInitiative()
  const { canManageInitiatives } = useRoleVisibility()
  const { currentUser, refreshProfile } = useAuth()
  const [isSideMenuOpen, setIsSideMenuOpen] = useState(false)
  const [drivers, setDrivers] = useState<FahrerListItem[]>([])
  const [isLoading, setIsLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [chosenFilter, setChosenFilter] = useState<DriverFilter>(noDriverFilter)
  const [order, setOrder] = useState<DriverOrder>('name')
  // Missing until they are loaded: "nothing entered" would be wrong then.
  const [absences, setAbsences] = useState<Absence[] | null>(null)
  const [absenceError, setAbsenceError] = useState<string | null>(null)
  const [selectedDriverId, setSelectedDriverId] = useState<number | null>(null)
  const [openDialog, setOpenDialog] = useState<DriverDialog | null>(null)
  // Something is being saved in the dialog of the absences or the duty times.
  const [isBusy, setIsBusy] = useState(false)
  const [success, setSuccess] = useState('')
  const resultRef = useRef<HTMLParagraphElement>(null)

  useEffect(() => {
    let isMounted = true
    if (canManageInitiatives && activeInitiativeId == null) {
      setDrivers([])
      setIsLoading(false)
      return () => { isMounted = false }
    }
    setDrivers([])
    setIsLoading(true)
    setError(null)

    getAllFahrer(activeInitiativeId, true)
      .then((data) => {
        if (!isMounted) return
        setDrivers(data)
      })
      .catch((err) => {
        if (!isMounted) return
        setDrivers([])
        setError(err instanceof Error ? err.message : 'Fahrerprofil konnte nicht geladen werden.')
      })
      .finally(() => {
        if (!isMounted) return
        setIsLoading(false)
      })

    return () => {
      isMounted = false
    }
  }, [activeInitiativeId, canManageInitiatives])

  const lastLoad = useRef(0)
  const loadAbsences = useCallback(async () => {
    // The answer for the initiative before must not come after the one for this.
    const load = ++lastLoad.current
    if (canManageInitiatives && activeInitiativeId == null) return
    try {
      const loaded = await getAbsences({ initiativeId: activeInitiativeId })
      if (load !== lastLoad.current) return
      setAbsences(loaded)
      setAbsenceError(null)
    } catch (caught) {
      if (load !== lastLoad.current) return
      setAbsences(null)
      setAbsenceError(caught instanceof Error ? caught.message : 'Die Abwesenheiten konnten nicht geladen werden.')
    }
  }, [activeInitiativeId, canManageInitiatives])

  useEffect(() => { void loadAbsences() }, [loadAbsences])

  function closeSideMenu() {
    setIsSideMenuOpen(false)
  }

  // The dialog gives the focus back to its button. That one is disabled when an entry hides the driver it belongs to.
  useEffect(() => {
    if (!openDialog && document.activeElement === document.body) resultRef.current?.focus({ preventScroll: true })
  }, [openDialog])

  function showDriver(changed: FahrerListItem) {
    setDrivers((current) => current.map((driver) => driver.fahrerId === changed.fahrerId ? changed : driver))
  }

  function handleSaved(saved: FahrerListItem) {
    showDriver(saved)
    // A planner who drives as well: the own profile would still show the old data and write them back.
    if (saved.benutzerId === currentUser?.id) void refreshProfile()
    setOpenDialog(null)
    setSuccess(`Die Angaben zu ${saved.name} wurden gespeichert.`)
  }

  function handleDutyTimesChanged(fahrerId: number, dienstzeiten: DutyTime[]) {
    setDrivers((current) => current.map((driver) => driver.fahrerId === fahrerId ? { ...driver, dienstzeiten } : driver))
  }

  function renderDutyTimes({ dienstzeiten }: FahrerListItem) {
    if (!dienstzeiten.length) return <p>Keine eingetragen</p>
    return (
      <ul className="space-y-1">
        {summarizeDutyTimes(dienstzeiten).map(({ days, period }) => <li key={period}>{days} <span className="whitespace-nowrap">{period}</span></li>)}
      </ul>
    )
  }

  function renderPhoneLink(phoneNumber?: string | null): ReactNode {
    if (!phoneNumber) {
      return '-'
    }

    return (
      <a className="inline-flex min-h-11 items-center break-words font-medium text-[#0053a0] underline-offset-2 hover:underline" href={`tel:${phoneNumber}`}>
        {phoneNumber}
      </a>
    )
  }

  function renderEmailLink(email?: string | null): ReactNode {
    if (!email) {
      return null
    }

    return (
      <a className="inline-flex min-h-11 items-center break-all font-medium text-[#0053a0] underline-offset-2 hover:underline" href={`mailto:${email}`}>
        {email}
      </a>
    )
  }

  function renderAbsences(driver: FahrerListItem) {
    const [next, ...further] = getAbsencesOfDriver(driver, absences ?? [], filterDay)
    return (
      <div className="flex flex-col items-start gap-2">
        {next ? <AbsenceSummary absence={next} /> : absences ? <p>Keine eingetragen</p> : absenceError ? <p>Nicht geladen</p> : null}
        {further.length ? <p className="text-slate-600">und {further.length} weitere</p> : null}
      </div>
    )
  }

  // As with the passengers: one driver is ticked, and the buttons below the list are for that one.
  function renderAction(dialog: DriverDialog, label: string) {
    return (
      <button type="button" disabled={!selectedDriver || !shownDrivers.includes(selectedDriver)} onClick={() => { setOpenDialog(dialog); setSuccess('') }} className={ui.secondaryButton}>
        {label}
      </button>
    )
  }

  function renderSelection(driver: FahrerListItem, label?: string) {
    return (
      <label className="inline-flex min-h-11 min-w-11 cursor-pointer items-center gap-2 text-sm font-semibold text-slate-700">
        <input
          type="checkbox"
          checked={selectedDriver === driver}
          disabled={!driver.aktiv}
          onChange={(event) => setSelectedDriverId(event.target.checked ? driver.fahrerId : null)}
          aria-label={`${driver.name} auswählen`}
          className="h-5 w-5 shrink-0 accent-[#0053a0]"
        />
        {label}
      </label>
    )
  }

  const today = toDateKey(new Date())
  // Without the absences nobody knows who is available.
  const filter: DriverFilter = absences ? chosenFilter : { ...chosenFilter, availability: 'all' }
  const filterDay = filter.availability === 'all' ? null : getFilterDay(filter.day, today)
  const shownDrivers = sortDrivers(filterDrivers(drivers, absences ?? [], filter, today), absences ?? [], order, filter.dutyDay)
  // An entry can hide the driver it belongs to. An open dialog stays all the same, only the buttons need a driver one sees.
  const selectedDriver = drivers.find((driver) => driver.fahrerId === selectedDriverId && driver.aktiv) ?? null

  return (
    <main className="min-h-screen bg-slate-100 text-slate-900">
      <header className="border-b border-slate-200 bg-white/95 px-4 py-3 shadow-sm backdrop-blur sm:px-6">
        <div className="flex flex-wrap items-center justify-between gap-4">
          <div className="flex items-center gap-3">
            <button
              type="button"
              onClick={() => setIsSideMenuOpen(true)}
              className="inline-flex h-11 w-11 shrink-0 items-center justify-center rounded-xl border border-slate-200 text-slate-600 transition hover:bg-slate-50 focus:outline-none focus-visible:ring-2 focus-visible:ring-[#0053a0]/40"
              aria-label="Navigation öffnen"
            >
              <Menu className="h-5 w-5" aria-hidden="true" />
            </button>
          </div>

          <UserMenuButton
            onClick={() => navigate('/profil')}
            icon={<CircleUserRound className="h-6 w-6" aria-hidden="true" />}
          />
        </div>
      </header>

      <div className="p-3 sm:p-4 lg:p-6">
        <section className="rounded-3xl border border-slate-200 bg-white shadow-sm">
          <div className="border-b border-slate-200 p-5 sm:p-6">
            <h1 className="text-4xl font-bold tracking-tight text-slate-800">Fahrerinfos</h1>

            <div className="mt-4 w-full">
              <div className="relative">
                <Search className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-slate-400" />
                <input
                  type="text"
                  value={filter.search}
                  onChange={(event) => setChosenFilter({ ...chosenFilter, search: event.target.value })}
                  aria-label="Fahrer suchen"
                  placeholder="Suche nach Name, Telefonnummer, Bemerkung ..."
                  className="min-h-11 w-full rounded-xl border border-slate-300 py-2 pl-9 pr-3 text-sm text-slate-700 outline-none transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15"
                />
              </div>
              <DriverFilters
                filter={filter}
                order={order}
                today={today}
                hasAbsences={absences !== null}
                onFilterChange={(changes) => setChosenFilter({ ...chosenFilter, ...changes })}
                onOrderChange={setOrder}
              />
              {activeInitiativeId == null ? null : <SelfRegistrationSetting key={activeInitiativeId} initiativeId={activeInitiativeId} />}
            </div>
          </div>

          <div className="p-5 sm:p-6">
            {canManageInitiatives && activeInitiativeId == null ? (
              <div className="rounded-2xl border border-amber-200 bg-amber-50 p-4 text-sm text-amber-800">Bitte zuerst eine Initiative im Dashboard auswählen.</div>
            ) : isLoading ? (
              <div className="rounded-2xl border border-slate-200 bg-slate-50 p-4 text-sm text-slate-700">
                Lade Fahrer ...
              </div>
            ) : error ? (
              <div className="rounded-2xl border border-rose-200 bg-rose-50 p-4 text-sm text-rose-700">
                {error}
              </div>
            ) : drivers.length === 0 ? (
              <div className="rounded-2xl border border-slate-200 bg-slate-50 p-4 text-sm text-slate-700">Keine Fahrer vorhanden.</div>
            ) : (
              <>
                {absenceError ? <p role="alert" className={`mb-4 rounded-2xl border p-4 text-sm ${ui.danger}`}>{absenceError}</p> : null}
                <p ref={resultRef} tabIndex={-1} aria-live="polite" className="mb-3 text-sm text-slate-700 outline-none">
                  {filterDay ? `${filter.availability === 'absent' ? 'Abwesend' : 'Verfügbar'} am ${formatDay(filterDay)}. ` : ''}
                  {shownDrivers.length} von {drivers.length} angezeigt
                </p>
                {shownDrivers.length === 0 ? (
                  <div className="rounded-2xl border border-slate-200 bg-slate-50 p-4 text-sm text-slate-700">Keine passenden Fahrer gefunden.</div>
                ) : null}
                {/* The table needs more room than a tablet held upright has. */}
                <div className="grid gap-3 md:grid-cols-2 lg:hidden">
                  {shownDrivers.map((driver) => (
                    <article
                      key={driver.fahrerId}
                      className={`rounded-2xl border p-4 shadow-sm ${
                        selectedDriver === driver ? 'border-[#0053a0] bg-white ring-2 ring-[#0053a0]/20' : driver.aktiv ? 'border-slate-200 bg-white' : 'border-red-200 bg-red-50'
                      }`}
                    >
                      <div className="flex flex-wrap items-start justify-between gap-2">
                        <div className="min-w-0">
                          <h2 className="break-words text-lg font-semibold leading-6 text-slate-900">{driver.name}</h2>
                          <p className="mt-1 text-xs font-semibold uppercase tracking-wide text-slate-600">
                            Fahrer-ID {driver.fahrerId}
                          </p>
                        </div>
                        <span
                          className={`inline-flex min-h-11 items-center rounded-xl px-3 py-2 text-sm font-semibold ${
                            driver.aktiv ? 'bg-emerald-50 text-emerald-700' : 'bg-red-100 text-red-700'
                          }`}
                        >
                          {driver.status}
                        </span>
                      </div>

                      <dl className="mt-4 grid grid-cols-1 gap-3 text-sm">
                        <div>
                          <dt className="text-xs font-semibold uppercase tracking-wide text-slate-600">Telefon</dt>
                          <dd className="mt-1 break-words text-slate-800">{renderPhoneLink(driver.telefonnummer)}</dd>
                        </div>

                        {driver.email ? (
                          <div>
                            <dt className="text-xs font-semibold uppercase tracking-wide text-slate-600">E-Mail</dt>
                            <dd className="mt-1 text-slate-800">{renderEmailLink(driver.email)}</dd>
                          </div>
                        ) : null}

                        <div>
                          <dt className="text-xs font-semibold uppercase tracking-wide text-slate-600">Fahrzeug</dt>
                          <dd className="mt-1 break-words text-slate-800">{driver.fahrzeug || '-'}</dd>
                        </div>

                        <div>
                          <dt className="text-xs font-semibold uppercase tracking-wide text-slate-600">Fahrer seit</dt>
                          <dd className="mt-1 text-slate-800">{formatServiceStart(driver.fahrerSeit)}</dd>
                        </div>

                        <div>
                          <dt className="text-xs font-semibold uppercase tracking-wide text-slate-600">Dienstzeiten</dt>
                          <dd className="mt-1 text-slate-800">{renderDutyTimes(driver)}</dd>
                        </div>

                        <div>
                          <dt className="text-xs font-semibold uppercase tracking-wide text-slate-600">Bemerkung</dt>
                          <dd className="mt-1 break-words text-slate-800">{driver.bemerkung || '-'}</dd>
                        </div>

                        <div>
                          <dt className="text-xs font-semibold uppercase tracking-wide text-slate-600">Abwesenheit</dt>
                          <dd className="mt-1 text-slate-800">{renderAbsences(driver)}</dd>
                        </div>
                      </dl>
                      <div className="mt-3 border-t border-slate-200 pt-2">{renderSelection(driver, 'Auswählen')}</div>
                    </article>
                  ))}
                </div>

                {/* Narrow gaps up to 1280 px, so that it also fits a tablet held sideways whose font is wide. */}
                <div className={shownDrivers.length ? 'hidden overflow-x-auto rounded-2xl border border-slate-200 lg:block' : 'hidden'}>
                  <table className="w-full border-collapse text-sm">
                    <thead>
                      <tr className="border-b border-slate-200 bg-slate-50">
                        <th className="px-2 py-3 xl:px-4 text-left font-semibold text-slate-700">Auswahl</th>
                        <th className="px-2 py-3 xl:px-4 text-left font-semibold text-slate-700">Fahrer-ID</th>
                        <th className="px-2 py-3 xl:px-4 text-left font-semibold text-slate-700">Name</th>
                        <th className="px-2 py-3 xl:px-4 text-left font-semibold text-slate-700">Telefonnummer</th>
                        <th className="min-w-18 px-2 py-3 xl:px-4 text-left font-semibold text-slate-700">Status</th>
                        <th className="px-2 py-3 xl:px-4 text-left font-semibold text-slate-700">Dienstzeiten</th>
                        <th className="px-2 py-3 xl:px-4 text-left font-semibold text-slate-700">Bemerkung</th>
                        <th className="px-2 py-3 xl:px-4 text-left font-semibold text-slate-700">Abwesenheit</th>
                      </tr>
                    </thead>
                    <tbody>
                      {shownDrivers.map((driver) => (
                        <tr key={driver.fahrerId} className={`border-b border-slate-100 ${driver.aktiv ? '' : 'bg-red-50 text-red-700'}`}>
                          <td className="px-2 py-3 xl:px-4">{renderSelection(driver)}</td>
                          <td className="px-2 py-3 xl:px-4">{driver.fahrerId}</td>
                          <td className="px-2 py-3 xl:px-4">
                            <p>{driver.name}</p>
                            <p className="text-xs text-slate-600">Fahrer seit {formatServiceStart(driver.fahrerSeit)}</p>
                          </td>
                          <td className="px-2 py-3 xl:px-4">{renderPhoneLink(driver.telefonnummer)}</td>
                          <td className="px-2 py-3 xl:px-4">{driver.status}</td>
                          <td className="px-2 py-3 xl:px-4">{renderDutyTimes(driver)}</td>
                          <td className="px-2 py-3 xl:px-4">{driver.bemerkung || '-'}</td>
                          <td className="px-2 py-3 xl:px-4">{renderAbsences(driver)}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>

                {shownDrivers.some((driver) => !driver.aktiv) ? (
                  <p className="mt-3 text-sm text-slate-700">Inaktive Fahrer lassen sich hier nur ansehen.</p>
                ) : null}

                <div className="mt-4 flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-end">
                  <div role="status" className={success ? 'sm:flex-1' : 'sr-only'}>
                    {success ? <AnswerInSight className={`rounded-xl border px-4 py-3 text-sm ${ui.success}`}>{success}</AnswerInSight> : null}
                  </div>
                  {renderAction('dutyTimes', 'Dienstzeiten')}
                  {renderAction('absences', 'Abwesenheiten')}
                  {renderAction('profile', 'Bearbeiten')}
                </div>
              </>
            )}
          </div>
        </section>
      </div>

      {openDialog === 'absences' && selectedDriver ? (
        <DialogFrame title={`Abwesenheiten von ${selectedDriver.name}`} isBusy={isBusy} onClose={() => setOpenDialog(null)}>
          <div className="min-h-0 flex-1 overflow-y-auto px-4 py-4 pb-[calc(env(safe-area-inset-bottom)+16px)] sm:px-6">
            <AbsenceSection
              driverId={selectedDriver.fahrerId}
              hint={`${selectedDriver.name} sieht diese Einträge im eigenen Profil und kann sie ändern.`}
              onChanged={() => void loadAbsences()}
              onBusy={setIsBusy}
            />
          </div>
        </DialogFrame>
      ) : null}

      {openDialog === 'dutyTimes' && selectedDriver ? (
        <DialogFrame title={`Dienstzeiten von ${selectedDriver.name}`} isBusy={isBusy} onClose={() => setOpenDialog(null)}>
          <div className="min-h-0 flex-1 overflow-y-auto px-4 py-4 pb-[calc(env(safe-area-inset-bottom)+16px)] sm:px-6">
            <DutyTimeSection
              driverId={selectedDriver.fahrerId}
              hint={`Trage ein, wann ${selectedDriver.name} üblicherweise fährt. Die Einträge stehen auch im eigenen Profil und lassen sich dort ändern.`}
              onChanged={(times) => handleDutyTimesChanged(selectedDriver.fahrerId, times)}
              onBusy={setIsBusy}
            />
          </div>
        </DialogFrame>
      ) : null}

      {openDialog === 'profile' && selectedDriver ? <DriverEditDialog driver={selectedDriver} onClose={() => setOpenDialog(null)} onSaved={handleSaved} onReloaded={showDriver} /> : null}

      <ProtectedSideMenu isOpen={isSideMenuOpen} onClose={closeSideMenu} />
    </main>
  )
}

export default FahrerinfosPage
