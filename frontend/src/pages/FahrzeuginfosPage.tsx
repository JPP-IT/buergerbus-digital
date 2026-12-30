import { useEffect, useMemo, useRef, useState } from 'react'
import type { FormEvent } from 'react'
import { Menu, Search, UserRound } from 'lucide-react'
import { useNavigate } from 'react-router-dom'
import {
  createFahrzeug,
  deleteFahrzeug,
  getFahrzeuge,
  updateFahrzeug,
} from '../services/fahrzeugApi'
import { NotFoundError, PlannedRidesError } from '../services/fahrtApi'
import { fetchInitiatives } from '../services/users'
import {
  createSchaden,
  getSchaedenByFahrzeug,
  updateSchaden,
} from '../services/schadenApi'
import {
  createWartung,
  getWartungenByFahrzeug,
  updateWartung,
} from '../services/wartungApi'
import type {
  Fahrzeug,
  FahrzeugFieldConfig,
  FahrzeugFormData,
  FahrzeugFormMode,
} from '../types/Fahrzeug'
import type { Schaden, SchadenFormData } from '../types/Schaden'
import type { Wartung, WartungFormData } from '../types/Wartung'
import type { InitiativeSummary } from '../types/UserProfile'
import { useAuth } from '../context/AuthContext'
import UserMenuButton from '../components/UserMenuButton'
import { AnswerInSight } from '../components/AnswerInSight'
import ProtectedSideMenu from '../components/ProtectedSideMenu'
import { useRoleVisibility } from '../hooks/useRoleVisibility'
import VehicleFormDialog from '../features/vehicles/components/VehicleFormDialog'
import { ConfirmationDialog } from '../components/dialogs/ConfirmationDialog'
import { useOpenedEntry, type OpenedEntry } from '../components/dialogs/useOpenedEntry'
import { ui } from '../design/ui'
import VehicleTable from '../features/vehicles/components/VehicleTable'
import type { FahrzeugTab } from '../features/vehicles/types'
import {
  createEmptySchadenForm,
  createEmptyVehicleForm,
  createEmptyWartungForm,
  hasSameValues,
  MAX_KILOMETERSTAND,
  parseKilometerstand,
  parseKosten,
  toSchadenFormData,
  toVehicleFormData,
  toWartungFormData,
  vehicleFields,
} from '../features/vehicles/utils'

const vehicleFormFields: FahrzeugFieldConfig[] = [
  { name: 'kennzeichen', label: 'Kennzeichen', type: 'text' },
  { name: 'bezeichnung', label: 'Bezeichnung', type: 'text' },
  { name: 'initiativeId', label: 'Initiative', type: 'select' },
  { name: 'kapazitaet', label: 'Kapazität', type: 'number' },
  // As text, because a number field takes "123.000" for 123.
  { name: 'kilometerstand', label: 'Kilometerstand', type: 'text', inputMode: 'numeric' },
  { name: 'betriebsaufnahme', label: 'Betriebsaufnahme', type: 'date' },
  { name: 'status', label: 'Status', type: 'text' },
  { name: 'bemerkung', label: 'Bemerkung', type: 'textarea' },
]

const schadenStatusOptions = ['Offen', 'In Bearbeitung', 'Behoben', 'Nicht reparierbar']

// A list with what the server has saved: a changed entry stays where it is, a new one comes first.
function withSaved<T extends { id: number }>(list: T[], saved: T) {
  return list.some((item) => item.id === saved.id) ? list.map((item) => (item.id === saved.id ? saved : item)) : [saved, ...list]
}

// A list as it was when the page asked for it. What was saved here meanwhile may be missing in it.
function withSavedMeanwhile<T extends { id: number }>(loaded: T[], saved: T[]) {
  return [...loaded, ...saved.filter(({ id }) => !loaded.some((item) => item.id === id))]
}

function newestFirst<T>(list: T[], dateOf: (item: T) => string) {
  const timeOf = (item: T) => new Date(dateOf(item)).getTime() || 0
  return [...list].sort((first, second) => timeOf(second) - timeOf(first))
}

function toOpenedVehicle(vehicle: Fahrzeug): OpenedEntry<FahrzeugFormData> {
  return { form: toVehicleFormData(vehicle), version: vehicle.version ?? '' }
}

function FahrzeuginfosPage() {
  const navigate = useNavigate()
  const { currentUser } = useAuth()
  const { canManageDataCrud, canViewInitiativeOptions } = useRoleVisibility()
  const isCrudRestricted = !canManageDataCrud
  const [isSideMenuOpen, setIsSideMenuOpen] = useState(false)
  const [vehicles, setVehicles] = useState<Fahrzeug[]>([])
  const [initiativen, setInitiativen] = useState<InitiativeSummary[]>([])
  const [selectedVehicleId, setSelectedVehicleId] = useState<number | null>(null)
  const [isLoading, setIsLoading] = useState(true)
  const [loadError, setLoadError] = useState('')
  const [deleteError, setDeleteError] = useState('')
  const [searchQuery, setSearchQuery] = useState('')
  const [isModalOpen, setIsModalOpen] = useState(false)
  const [modalMode, setModalMode] = useState<FahrzeugFormMode>('create')
  const [formData, setFormData] = useState<FahrzeugFormData>(createEmptyVehicleForm())
  const [formError, setFormError] = useState('')
  const [successMessage, setSuccessMessage] = useState('')
  const [isSaving, setIsSaving] = useState(false)
  const [activeTab, setActiveTab] = useState<FahrzeugTab>('stammdaten')
  const [wartungen, setWartungen] = useState<Wartung[]>([])
  const [schaeden, setSchaeden] = useState<Schaden[]>([])
  const [detailsLoading, setDetailsLoading] = useState(false)
  const [detailsError, setDetailsError] = useState('')
  const [wartungFormData, setWartungFormData] = useState<WartungFormData>(
    createEmptyWartungForm(),
  )
  const [schadenFormData, setSchadenFormData] = useState<SchadenFormData>(
    createEmptySchadenForm(),
  )
  const [wartungFormError, setWartungFormError] = useState('')
  const [schadenFormError, setSchadenFormError] = useState('')
  const [wartungSuccessMessage, setWartungSuccessMessage] = useState('')
  const [schadenSuccessMessage, setSchadenSuccessMessage] = useState('')
  const [editingWartungId, setEditingWartungId] = useState<number | null>(null)
  const [editingSchadenId, setEditingSchadenId] = useState<number | null>(null)
  const [isDeleteConfirmationOpen, setIsDeleteConfirmationOpen] = useState(false)
  // The vehicle of the question: until the answer of the server, another one may have been selected.
  const [plannedQuestion, setPlannedQuestion] = useState<{ vehicle: Fahrzeug; message: string } | null>(null)
  const [hasBegunBlockedPeriod, setHasBegunBlockedPeriod] = useState(false)
  // The vehicle is saved, and the dialog is still open for what was begun in its other tabs.
  const [isVehicleSaved, setIsVehicleSaved] = useState(false)
  const latestReload = useRef(0)
  const openedVehicle = useOpenedEntry(vehicleFields(initiativen))

  const selectedVehicle = useMemo(
    () => vehicles.find((vehicle) => vehicle.id === selectedVehicleId) ?? null,
    [selectedVehicleId, vehicles],
  )

  useEffect(() => {
    let isActive = true

    async function loadVehicles() {
      setIsLoading(true)
      setLoadError('')

      try {
        const loadedVehicles = await getFahrzeuge()
        const loadedInitiativen = canViewInitiativeOptions
          ? await fetchInitiatives()
          : [] as InitiativeSummary[]
        if (isActive) {
          setVehicles(loadedVehicles)
          setInitiativen(loadedInitiativen)
        }
      } catch {
        if (isActive) {
          setLoadError('Fahrzeugdaten konnten nicht geladen werden.')
        }
      } finally {
        if (isActive) {
          setIsLoading(false)
        }
      }
    }

    void loadVehicles()

    return () => {
      isActive = false
    }
  }, [canViewInitiativeOptions, currentUser?.id])

  async function loadVehiclesAgain() {
    const reload = ++latestReload.current
    const loaded = await getFahrzeuge()
    if (reload === latestReload.current) setVehicles(loaded)
    return loaded
  }

  // The server works out the open damages and the next maintenance of the list. Without an answer the list keeps what
  // was saved.
  async function reloadVehicles() {
    await loadVehiclesAgain().catch(() => undefined)
  }

  async function loadCurrentVehicle(id: number) {
    const current = (await loadVehiclesAgain()).find((vehicle) => vehicle.id === id)
    if (!current) throw new NotFoundError('Dieses Fahrzeug gibt es nicht mehr.')
    return toOpenedVehicle(current)
  }

  useEffect(() => {
    let isActive = true

    async function loadVehicleDetails(vehicleId: number, userId: number) {
      setDetailsLoading(true)
      setDetailsError('')
      // Those of the vehicle before must not be changed from here.
      setWartungen([])
      setSchaeden([])

      try {
        const [loadedWartungen, loadedSchaeden] = await Promise.all([
          getWartungenByFahrzeug(vehicleId, userId),
          getSchaedenByFahrzeug(vehicleId, userId),
        ])

        if (isActive) {
          setWartungen((saved) => withSavedMeanwhile(loadedWartungen, saved))
          setSchaeden((saved) => withSavedMeanwhile(loadedSchaeden, saved))
        }
      } catch {
        if (isActive) {
          setDetailsError('Wartungen oder Schäden konnten nicht geladen werden.')
        }
      } finally {
        if (isActive) {
          setDetailsLoading(false)
        }
      }
    }

    if (!canManageDataCrud || !selectedVehicleId || !currentUser?.id) {
      setWartungen([])
      setSchaeden([])
      setDetailsError('')
      return () => {
        isActive = false
      }
    }

    void loadVehicleDetails(selectedVehicleId, currentUser.id)

    return () => {
      isActive = false
    }
  }, [canManageDataCrud, currentUser?.id, selectedVehicleId])

  function closeSideMenu() {
    setIsSideMenuOpen(false)
  }


  function handleVehicleSelection(vehicleId: number, isChecked: boolean) {
    setSelectedVehicleId(isChecked ? vehicleId : null)
  }

  // Nothing of the form that was open before may end up at this vehicle.
  function openDialog(mode: FahrzeugFormMode, data: FahrzeugFormData) {
    setModalMode(mode)
    setFormData(data)
    setFormError('')
    setSuccessMessage('')
    setDeleteError('')
    setActiveTab('stammdaten')
    setIsVehicleSaved(false)
    setEditingWartungId(null)
    setWartungFormData(createEmptyWartungForm())
    setWartungFormError('')
    setWartungSuccessMessage('')
    setEditingSchadenId(null)
    setSchadenFormData(createEmptySchadenForm())
    setSchadenFormError('')
    setSchadenSuccessMessage('')
    setIsModalOpen(true)
  }

  function openCreateVehicleModal() {
    if (isCrudRestricted) {
      return
    }

    const defaultInitiativeId = currentUser?.initiative?.id ?? initiativen[0]?.id ?? null
    openedVehicle.open(null)
    openDialog('create', {
      ...createEmptyVehicleForm(),
      initiativeId: defaultInitiativeId ? String(defaultInitiativeId) : '',
    })
  }

  function openEditVehicleModal() {
    if (isCrudRestricted) {
      return
    }

    if (!selectedVehicle) {
      setLoadError('Bitte wähle ein Fahrzeug aus, um die Daten zu bearbeiten.')
      return
    }

    const opened = toOpenedVehicle(selectedVehicle)
    openedVehicle.open(opened)
    openDialog('edit', opened.form)
  }

  // Not while something is saved: nobody would see a refusal, and opened again the form would still have the old values.
  function closeModal() {
    if (!isSaving) setIsModalOpen(false)
  }

  function handleFieldChange(fieldName: keyof FahrzeugFormData, value: string) {
    setIsVehicleSaved(false)
    setFormData((previous) => ({
      ...previous,
      [fieldName]: value,
    }))
  }

  function validateVehicleForm(data: FahrzeugFormData) {
    const kapazitaet = Number(data.kapazitaet)
    const kilometerstand = parseKilometerstand(data.kilometerstand)
    const initiativeId = Number(data.initiativeId)

    if (!data.kennzeichen.trim()) {
      return 'Kennzeichen ist erforderlich.'
    }

    if (!data.bezeichnung.trim()) {
      return 'Bezeichnung ist erforderlich.'
    }

    if (!Number.isFinite(kapazitaet) || kapazitaet < 1 || kapazitaet > 8) {
      return 'Kapazität muss zwischen 1 und 8 liegen.'
    }

    if (kilometerstand === null) {
      return 'Bitte den Kilometerstand in ganzen Kilometern eingeben, zum Beispiel 123000 oder 123.000.'
    }

    if (kilometerstand > MAX_KILOMETERSTAND) {
      return 'Der Kilometerstand ist zu hoch. Bitte die Zahl prüfen.'
    }

    if (!data.betriebsaufnahme) {
      return 'Betriebsaufnahme ist erforderlich.'
    }

    if (!Number.isFinite(initiativeId) || initiativeId <= 0) {
      return 'Initiative ist erforderlich.'
    }

    return ''
  }

  // Begun in the other tabs of the dialog, and lost when it closes.
  const editedWartung = wartungen.find((wartung) => wartung.id === editingWartungId)
  const editedSchaden = schaeden.find((schaden) => schaden.id === editingSchadenId)
  const begunEntries: Array<{ tab: FahrzeugTab; name: string }> = []
  if (!hasSameValues(wartungFormData, editedWartung ? toWartungFormData(editedWartung) : createEmptyWartungForm())) {
    begunEntries.push({ tab: 'wartungen', name: 'Wartung' })
  }
  if (!hasSameValues(schadenFormData, editedSchaden ? toSchadenFormData(editedSchaden) : createEmptySchadenForm())) {
    begunEntries.push({ tab: 'schaeden', name: 'Schaden' })
  }
  if (hasBegunBlockedPeriod) begunEntries.push({ tab: 'sperrzeiten', name: 'Sperrzeit' })

  async function handleSaveVehicle(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()

    if (isCrudRestricted || isSaving) {
      return
    }

    setFormError('')
    setSuccessMessage('')

    const validationError = validateVehicleForm(formData)
    if (validationError) {
      setFormError(validationError)
      return
    }

    const request = {
      kennzeichen: formData.kennzeichen.trim(),
      bezeichnung: formData.bezeichnung.trim(),
      kapazitaet: Number(formData.kapazitaet),
      kilometerstand: parseKilometerstand(formData.kilometerstand)!,
      betriebsaufnahme: formData.betriebsaufnahme,
      initiativeId: Number(formData.initiativeId),
      bemerkung: formData.bemerkung.trim() ? formData.bemerkung.trim() : null,
      status: formData.status.trim() ? formData.status.trim() : null,
    }

    const isCreating = modalMode === 'create'
    if (!isCreating && !selectedVehicle) {
      setFormError('Dieses Fahrzeug gibt es nicht mehr.')
      return
    }

    setIsSaving(true)

    try {
      const saved = isCreating || !selectedVehicle
        ? await createFahrzeug(currentUser?.id, request)
        : await updateFahrzeug(selectedVehicle.id, currentUser?.id, { ...request, version: openedVehicle.version() })
          .catch(async (reason: unknown) => setFormData(await openedVehicle.goOnFromCurrent(reason, formData, () => loadCurrentVehicle(selectedVehicle.id))))
      if (!saved) return
      openedVehicle.open(toOpenedVehicle(saved))
      setVehicles((previous) => withSaved(previous, saved))
      setSelectedVehicleId(saved.id)
      if (begunEntries.length > 0) {
        // The dialog stays open and says itself that the vehicle is saved.
        setIsVehicleSaved(true)
        setActiveTab(begunEntries[0].tab)
      } else {
        setSuccessMessage(isCreating ? 'Fahrzeug wurde erfolgreich angelegt.' : 'Fahrzeug wurde erfolgreich gespeichert.')
        setIsModalOpen(false)
      }
      void reloadVehicles()
    } catch (err) {
      setFormError(err instanceof Error ? err.message : 'Das Fahrzeug konnte nicht gespeichert werden.')
    } finally {
      setIsSaving(false)
    }
  }

  async function handleDeleteVehicle(vehicle: Fahrzeug | null, confirmPlannedRides = false) {
    if (isCrudRestricted) {
      return
    }

    if (!vehicle) {
      setDeleteError('Bitte wähle ein Fahrzeug aus, um es zu löschen.')
      return
    }

    if (!currentUser?.id) {
      setDeleteError('Benutzerkontext fehlt.')
      return
    }

    const { id } = vehicle
    const remove = () => {
      setVehicles((previous) => previous.filter((item) => item.id !== id))
      setSelectedVehicleId((current) => (current === id ? null : current))
      void reloadVehicles()
    }
    setSuccessMessage('')
    setDeleteError('')

    try {
      await deleteFahrzeug(id, currentUser.id, { confirmPlannedRides })
      remove()
      setSuccessMessage('Fahrzeug wurde gelöscht.')
    } catch (err) {
      if (err instanceof PlannedRidesError) {
        setPlannedQuestion({ vehicle, message: err.message })
        return
      }
      // Somebody else was faster.
      if (err instanceof NotFoundError) remove()
      setDeleteError(err instanceof Error ? err.message : 'Das Fahrzeug konnte nicht gelöscht werden.')
    }
  }

  function requestDeleteVehicle() {
    if (!selectedVehicle) {
      setDeleteError('Bitte wähle ein Fahrzeug aus, um es zu löschen.')
      return
    }
    setIsDeleteConfirmationOpen(true)
  }

  function handleWartungFieldChange(fieldName: keyof WartungFormData, value: string) {
    setWartungFormData((previous) => ({
      ...previous,
      [fieldName]: value,
    }))
  }

  function handleSchadenFieldChange(fieldName: keyof SchadenFormData, value: string) {
    setSchadenFormData((previous) => ({
      ...previous,
      [fieldName]: value,
    }))
  }

  function startEditWartung(wartung: Wartung) {
    if (isCrudRestricted || isSaving) {
      return
    }

    setEditingWartungId(wartung.id)
    setWartungFormError('')
    setWartungSuccessMessage('')
    setWartungFormData(toWartungFormData(wartung))
  }

  function cancelEditWartung() {
    setEditingWartungId(null)
    setWartungFormData(createEmptyWartungForm())
    setWartungFormError('')
  }

  function startEditSchaden(schaden: Schaden) {
    if (isCrudRestricted || isSaving) {
      return
    }

    setEditingSchadenId(schaden.id)
    setSchadenFormError('')
    setSchadenSuccessMessage('')
    setSchadenFormData(toSchadenFormData(schaden))
  }

  function cancelEditSchaden() {
    setEditingSchadenId(null)
    setSchadenFormData(createEmptySchadenForm())
    setSchadenFormError('')
  }

  const sortedVehicles = useMemo(
    () => {
      const normalizedSearch = searchQuery.trim().toLowerCase()
      return vehicles
        .filter((vehicle) => {
          const haystack = `${vehicle.id} ${vehicle.kennzeichen} ${vehicle.bezeichnung} ${vehicle.initiativeName ?? ''} ${vehicle.status} ${vehicle.bemerkung ?? ''}`.toLowerCase()
          return haystack.includes(normalizedSearch)
        })
        .sort((a, b) => a.kennzeichen.localeCompare(b.kennzeichen, 'de'))
    },
    [searchQuery, vehicles],
  )
  const sortedWartungen = useMemo(() => newestFirst(wartungen, (wartung) => wartung.letzterTermin), [wartungen])
  const sortedSchaeden = useMemo(() => newestFirst(schaeden, (schaden) => schaden.entstandenAm), [schaeden])

  async function handleSaveWartung(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()

    if (isCrudRestricted || isSaving) {
      return
    }

    setWartungFormError('')
    setWartungSuccessMessage('')

    if (!selectedVehicle) {
      setWartungFormError('Dieses Fahrzeug gibt es nicht mehr.')
      return
    }
    if (!currentUser?.id) {
      setWartungFormError('Kein Benutzerkontext verfügbar.')
      return
    }

    if (!wartungFormData.letzterTermin) {
      setWartungFormError('Letzter Termin ist erforderlich.')
      return
    }

    if (!wartungFormData.ort.trim()) {
      setWartungFormError('Ort ist erforderlich.')
      return
    }

    const kostenValue = wartungFormData.kosten.trim()
    const kosten = parseKosten(kostenValue)
    if (kostenValue && kosten === null) {
      setWartungFormError('Bitte die Kosten in Euro eingeben, zum Beispiel 1250 oder 1.250,50.')
      return
    }

    setIsSaving(true)

    try {
      const request = {
        letzterTermin: wartungFormData.letzterTermin,
        naechsterTermin: wartungFormData.naechsterTermin || null,
        grund: wartungFormData.grund.trim() ? wartungFormData.grund.trim() : null,
        ort: wartungFormData.ort.trim(),
        kosten,
      }

      const saved = editingWartungId
        ? await updateWartung(editingWartungId, currentUser.id, request)
        : await createWartung(selectedVehicle.id, currentUser.id, request)
      setWartungen((previous) => withSaved(previous, saved))
      setWartungSuccessMessage(editingWartungId ? 'Wartung wurde erfolgreich aktualisiert.' : 'Wartung wurde erfolgreich angelegt.')
      setEditingWartungId(null)
      setWartungFormData(createEmptyWartungForm())
      void reloadVehicles()
    } catch (err) {
      // Somebody else has deleted it meanwhile.
      if (editingWartungId && err instanceof NotFoundError) {
        setWartungen((previous) => previous.filter((item) => item.id !== editingWartungId))
        cancelEditWartung()
        void reloadVehicles()
      }
      setWartungFormError(err instanceof Error ? err.message : 'Wartung konnte nicht gespeichert werden.')
    } finally {
      setIsSaving(false)
    }
  }

  async function handleSaveSchaden(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()

    if (isCrudRestricted || isSaving) {
      return
    }

    setSchadenFormError('')
    setSchadenSuccessMessage('')

    if (!selectedVehicle) {
      setSchadenFormError('Dieses Fahrzeug gibt es nicht mehr.')
      return
    }
    if (!currentUser?.id) {
      setSchadenFormError('Kein Benutzerkontext verfügbar.')
      return
    }

    if (!schadenFormData.beschreibung.trim()) {
      setSchadenFormError('Beschreibung ist erforderlich.')
      return
    }

    if (!schadenFormData.entstandenAm) {
      setSchadenFormError('Entstanden am ist erforderlich.')
      return
    }

    if (!schadenFormData.status) {
      setSchadenFormError('Status ist erforderlich.')
      return
    }

    setIsSaving(true)

    try {
      const request = {
        beschreibung: schadenFormData.beschreibung.trim(),
        entstandenAm: schadenFormData.entstandenAm,
        behobenAm: schadenFormData.behobenAm || null,
        status: schadenFormData.status,
      }

      const saved = editingSchadenId
        ? await updateSchaden(editingSchadenId, currentUser.id, request)
        : await createSchaden(selectedVehicle.id, currentUser.id, request)
      setSchaeden((previous) => withSaved(previous, saved))
      setSchadenSuccessMessage(editingSchadenId ? 'Schaden wurde erfolgreich aktualisiert.' : 'Schaden wurde erfolgreich angelegt.')
      setEditingSchadenId(null)
      setSchadenFormData(createEmptySchadenForm())
      void reloadVehicles()
    } catch (err) {
      // Somebody else has deleted it meanwhile.
      if (editingSchadenId && err instanceof NotFoundError) {
        setSchaeden((previous) => previous.filter((item) => item.id !== editingSchadenId))
        cancelEditSchaden()
        void reloadVehicles()
      }
      setSchadenFormError(err instanceof Error ? err.message : 'Schaden konnte nicht gespeichert werden.')
    } finally {
      setIsSaving(false)
    }
  }

  return (
    <main className="min-h-screen bg-slate-100 text-slate-900">
      <header className="border-b border-slate-200 bg-white/95 px-4 py-3 shadow-sm backdrop-blur sm:px-6">
        <div className="flex flex-wrap items-center justify-between gap-4">
          <div className="flex min-w-0 items-center gap-3">
            <button
              type="button"
              onClick={() => setIsSideMenuOpen(true)}
              className="inline-flex h-11 w-11 shrink-0 items-center justify-center rounded-xl border border-slate-200 text-slate-600 transition hover:bg-slate-50 focus:outline-none focus-visible:ring-2 focus-visible:ring-[#0053a0]/40"
              aria-label="Navigation öffnen"
            >
              <Menu className="h-5 w-5" aria-hidden="true" />
            </button>

            <h1 className="min-w-0 text-2xl font-bold text-slate-800">Fahrzeugverwaltung</h1>
          </div>

          <UserMenuButton
            onClick={() => navigate('/profil')}
            icon={<UserRound className="h-6 w-6" aria-hidden="true" />}
          />
        </div>
      </header>

      <div className="p-2 sm:p-3 lg:p-4">
        <section className="rounded-2xl border border-slate-200 bg-white p-4 shadow-sm sm:p-5">
          <div className="mb-4">
            <div className="relative">
              <Search className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-slate-400" />
              <input
                type="text"
                value={searchQuery}
                onChange={(event) => setSearchQuery(event.target.value)}
                aria-label="Fahrzeuge suchen"
                placeholder="Suche nach Kennzeichen, Bezeichnung, Initiative ..."
                className="min-h-11 w-full rounded-xl border border-slate-300 py-2 pl-9 pr-3 text-sm text-slate-700 outline-none transition placeholder:text-slate-400 focus:border-[#0053a0] focus:ring-2 focus:ring-[#0053a0]/15"
              />
            </div>
          </div>

          {loadError ? (
            <div className="mb-4 rounded-lg border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-700">
              {loadError}
            </div>
          ) : null}

          <div role="status">
            {successMessage ? (
              <AnswerInSight className="mb-4 rounded-lg border border-emerald-200 bg-emerald-50 px-4 py-3 text-sm text-emerald-700">
                {successMessage}
              </AnswerInSight>
            ) : null}
          </div>

          <div className="md:overflow-x-auto">
            <VehicleTable
              isLoading={isLoading}
              vehicles={sortedVehicles}
              searchQuery={searchQuery}
              selectedVehicleId={selectedVehicleId}
              onVehicleSelection={handleVehicleSelection}
            />
          </div>
          {/* Next to the buttons, so that it is in sight when one of them was just pressed. */}
          {deleteError ? (
            <AnswerInSight role="alert" className={`mt-4 rounded-lg border px-4 py-3 text-sm ${ui.danger}`}>
              {deleteError}
            </AnswerInSight>
          ) : null}
          {!isCrudRestricted ? (
            <div className="mt-4 grid w-full grid-cols-1 gap-2 sm:grid-cols-3 md:flex md:justify-end">
              <button
                type="button"
                onClick={openCreateVehicleModal}
                className="min-h-11 rounded-lg bg-emerald-700 px-4 py-2 text-sm font-semibold text-white hover:bg-emerald-800"
              >
                Fahrzeug hinzufügen
              </button>
              <button
                type="button"
                onClick={openEditVehicleModal}
                disabled={!selectedVehicle}
                className={`min-h-11 rounded-lg px-4 py-2 text-sm font-semibold text-white ${
                  selectedVehicle
                    ? 'bg-[#0053a0] hover:bg-[#004783]'
                    : 'cursor-not-allowed bg-gray-300'
                }`}
              >
                Daten bearbeiten
              </button>
              <button
                type="button"
                onClick={requestDeleteVehicle}
                disabled={!selectedVehicle}
                className={`min-h-11 rounded-lg px-4 py-2 text-sm font-semibold text-white ${
                  selectedVehicle ? 'bg-rose-600 hover:bg-rose-700' : 'cursor-not-allowed bg-red-300'
                }`}
              >
                Fahrzeug löschen
              </button>
            </div>
          ) : null}
        </section>
      </div>

      <ProtectedSideMenu isOpen={isSideMenuOpen} onClose={closeSideMenu} />

      {isModalOpen ? (
        <VehicleFormDialog
          activeTab={activeTab}
          begunTabs={begunEntries.map(({ tab }) => tab)}
          change={openedVehicle.change}
          detailsError={detailsError}
          detailsLoading={detailsLoading}
          editingSchadenId={editingSchadenId}
          editingWartungId={editingWartungId}
          formData={formData}
          formError={formError}
          initativen={initiativen}
          isCrudRestricted={isCrudRestricted}
          isSaving={isSaving}
          mode={modalMode}
          schadenFormData={schadenFormData}
          schadenFormError={schadenFormError}
          schaeden={sortedSchaeden}
          schadenStatusOptions={schadenStatusOptions}
          schadenSuccessMessage={schadenSuccessMessage}
          submitLabel={modalMode === 'create' ? 'Fahrzeug hinzufügen' : 'Änderungen speichern'}
          title={modalMode === 'create' ? 'Fahrzeug hinzufügen' : 'Fahrzeugdaten bearbeiten'}
          unsavedEntries={isVehicleSaved ? begunEntries.map(({ name }) => name) : []}
          vehicleId={modalMode === 'edit' ? selectedVehicleId : null}
          vehicleFormFields={vehicleFormFields}
          wartungFormData={wartungFormData}
          wartungFormError={wartungFormError}
          wartungen={sortedWartungen}
          wartungSuccessMessage={wartungSuccessMessage}
          onBlockedPeriodBegun={setHasBegunBlockedPeriod}
          onCancelEditSchaden={cancelEditSchaden}
          onCancelEditWartung={cancelEditWartung}
          onClose={closeModal}
          onFieldChange={handleFieldChange}
          onSaveSchaden={handleSaveSchaden}
          onSaveVehicle={handleSaveVehicle}
          onSaveWartung={handleSaveWartung}
          onSchadenFieldChange={handleSchadenFieldChange}
          onSetActiveTab={setActiveTab}
          onStartEditSchaden={startEditSchaden}
          onStartEditWartung={startEditWartung}
          onWartungFieldChange={handleWartungFieldChange}
        />
      ) : null}
      <ConfirmationDialog
        isOpen={isDeleteConfirmationOpen}
        title="Fahrzeug löschen"
        description={`Möchtest du das Fahrzeug ${selectedVehicle?.kennzeichen ?? ''} wirklich löschen?`}
        confirmLabel="Fahrzeug löschen"
        onCancel={() => setIsDeleteConfirmationOpen(false)}
        onConfirm={() => { setIsDeleteConfirmationOpen(false); void handleDeleteVehicle(selectedVehicle) }}
      />
      <ConfirmationDialog
        isOpen={plannedQuestion !== null}
        title="Noch eingeplant"
        description={plannedQuestion ? `${plannedQuestion.vehicle.kennzeichen}: ${plannedQuestion.message}` : ''}
        confirmLabel="Trotzdem löschen"
        onCancel={() => setPlannedQuestion(null)}
        onConfirm={() => { setPlannedQuestion(null); void handleDeleteVehicle(plannedQuestion?.vehicle ?? null, true) }}
      />
    </main>
  )
}

export default FahrzeuginfosPage
