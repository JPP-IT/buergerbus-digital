import { useEffect, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { PassengerDetailsCard } from '../features/passengers/components/PassengerDetailsCard'
import { PassengerFormDialog } from '../features/passengers/components/PassengerFormDialog'
import { PassengerHeader } from '../features/passengers/components/PassengerHeader'
import { PassengerSearchBar } from '../features/passengers/components/PassengerSearchBar'
import { PassengerTable } from '../features/passengers/components/PassengerTable'
import {
  applyGuestStatusFilter,
  createEmptyForm,
  createFormFromGuest,
  filterGuests,
  passengerFields,
  sortGuestsByLastName,
  toFahrgastUpsertRequest,
  type PassengerNameSortOrder,
  type PassengerStatusFilter,
} from '../features/passengers/utils'
import {
  createFahrgast,
  deletePassenger,
  getFahrgaeste,
  getFahrgast,
  updateFahrgast,
} from '../services/fahrgastApi'
import { NotFoundError, PlannedRidesError } from '../services/fahrtApi'
import { getInitiativen } from '../services/initiativeApi'
import { useAuth } from '../context/AuthContext'
import { useRoleVisibility } from '../hooks/useRoleVisibility'
import type { Fahrgast, FahrgastFormData } from '../types/Fahrgast'
import type { Initiative } from '../types/Initiative'
import { AnswerInSight } from '../components/AnswerInSight'
import { ConfirmationDialog } from '../components/dialogs/ConfirmationDialog'
import { useOpenedEntry } from '../components/dialogs/useOpenedEntry'
import { ui } from '../design/ui'

const nameOf = ({ vorname, nachname }: Fahrgast) => [vorname, nachname].filter(Boolean).join(' ')

function FahrgastinfosPage() {
  const navigate = useNavigate()
  const { currentUser } = useAuth()
  const { canManageDataCrud, canManagePassengers, isAdmin } = useRoleVisibility()
  const isCrudRestricted = !canManageDataCrud
  const [isSideMenuOpen, setIsSideMenuOpen] = useState(false)
  const [isEditModalOpen, setIsEditModalOpen] = useState(false)
  const [isCreateModalOpen, setIsCreateModalOpen] = useState(false)
  const [guests, setGuests] = useState<Fahrgast[]>([])
  const [isLoading, setIsLoading] = useState(false)
  const [loadError, setLoadError] = useState('')
  const [editError, setEditError] = useState('')
  const [createError, setCreateError] = useState('')
  const [deleteError, setDeleteError] = useState('')
  const [success, setSuccess] = useState('')
  const [selectedGuestId, setSelectedGuestId] = useState<number | null>(null)
  const [searchQuery, setSearchQuery] = useState('')
  const [statusFilter, setStatusFilter] = useState<PassengerStatusFilter>('all')
  const [nameSortOrder, setNameSortOrder] = useState<PassengerNameSortOrder>('az')
  const [editForm, setEditForm] = useState<FahrgastFormData>(createEmptyForm())
  const [createForm, setCreateForm] = useState<FahrgastFormData>(createEmptyForm())
  const [initiatives, setInitiatives] = useState<Initiative[]>([])
  const [initiativesError, setInitiativesError] = useState('')
  const [initiativeFilterId, setInitiativeFilterId] = useState<number | null>(null)
  const [isDeleteConfirmationOpen, setIsDeleteConfirmationOpen] = useState(false)
  // The passenger of the question: until the answer of the server, another one may have been selected.
  const [plannedQuestion, setPlannedQuestion] = useState<{ guest: Fahrgast; message: string } | null>(null)
  const [isSaving, setIsSaving] = useState(false)
  const openedGuest = useOpenedEntry(passengerFields(initiatives))

  const selectedGuest = guests.find((entry) => entry.id === selectedGuestId) ?? null
  const filteredGuests = sortGuestsByLastName(applyFilters(guests), nameSortOrder)

  function applyFilters(entries: Fahrgast[]) {
    return applyGuestStatusFilter(
      filterGuests(
        initiativeFilterId == null ? entries : entries.filter((guest) => guest.initiativeId === initiativeFilterId),
        searchQuery,
      ),
      statusFilter,
    )
  }

  useEffect(() => {
    if (!canManagePassengers) {
      setGuests([])
      setSelectedGuestId(null)
      setIsLoading(false)
      return
    }

    let isActive = true

    setIsLoading(true)
    setLoadError('')

    void getFahrgaeste()
      .then((loadedGuests) => {
        if (!isActive) {
          return
        }

        setGuests(loadedGuests)
        setSelectedGuestId(null)
      })
      .catch(() => {
        if (isActive) {
          setLoadError('Fahrgastdaten konnten nicht geladen werden.')
        }
      })
      .finally(() => {
        if (isActive) {
          setIsLoading(false)
        }
      })

    return () => {
      isActive = false
    }
  }, [canManagePassengers])

  useEffect(() => {
    if (!isAdmin) {
      return
    }

    let isActive = true
    setInitiativesError('')

    void getInitiativen()
      .then((loaded) => {
        if (isActive) {
          setInitiatives(loaded)
        }
      })
      .catch((err) => {
        if (isActive) {
          setInitiativesError(err instanceof Error ? err.message : 'Initiativen konnten nicht geladen werden.')
        }
      })

    return () => {
      isActive = false
    }
  }, [isAdmin])

  function closeSideMenu() {
    setIsSideMenuOpen(false)
  }

  function handleOpenEditModal() {
    if (isCrudRestricted) {
      return
    }

    if (!selectedGuest) {
      return
    }

    const form = createFormFromGuest(selectedGuest)
    setEditForm(form)
    openedGuest.open({ form, version: selectedGuest.version })
    setEditError('')
    setDeleteError('')
    setSuccess('')
    setIsEditModalOpen(true)
  }

  // Not while something is saved: nobody would see a refusal, and opened again the form would still have the old values.
  function closeForm() {
    if (isSaving) return
    setIsEditModalOpen(false)
    setIsCreateModalOpen(false)
  }

  function handleEditFormChange(field: keyof FahrgastFormData, value: string) {
    setEditForm((prev) => ({
      ...prev,
      [field]: value,
    }))
  }

  function handleCreateFormChange(field: keyof FahrgastFormData, value: string) {
    setCreateForm((prev) => ({
      ...prev,
      [field]: value,
    }))
  }

  async function loadCurrentGuest(id: number) {
    const current = await getFahrgast(id)
    setGuests((prev) => prev.map((entry) => (entry.id === id ? current : entry)))
    return { form: createFormFromGuest(current), version: current.version }
  }

  async function handleSaveGuestChanges() {
    if (isCrudRestricted) {
      return
    }

    if (!selectedGuest) {
      setEditError('Diesen Fahrgast gibt es nicht mehr.')
      return
    }

    setEditError('')

    try {
      const payload = toFahrgastUpsertRequest(editForm, { isAdmin })

      if (isAdmin) {
        if (!payload.initiativeId || payload.initiativeId <= 0) {
          setEditError('Bitte eine Initiative auswählen.')
          return
        }
      }

      setIsSaving(true)
      const savedGuest = await updateFahrgast(selectedGuest.id, { ...payload, version: openedGuest.version() })
        .catch(async (reason: unknown) => setEditForm(await openedGuest.goOnFromCurrent(reason, editForm, () => loadCurrentGuest(selectedGuest.id))))
      if (!savedGuest) return
      setGuests((prev) => prev.map((entry) => (entry.id === selectedGuest.id ? savedGuest : entry)))
      setIsEditModalOpen(false)
      setSuccess(`Die Angaben zu ${nameOf(savedGuest)} wurden gespeichert.`)
    } catch (err) {
      setEditError(err instanceof Error ? err.message : 'Fahrgast konnte nicht gespeichert werden.')
    } finally {
      setIsSaving(false)
    }
  }

  async function handleDeleteGuest(guest: Fahrgast | null, confirmPlannedRides = false) {
    if (isCrudRestricted) {
      return
    }

    if (!guest) {
      return
    }

    const remove = () => {
      setGuests((prev) => prev.filter((entry) => entry.id !== guest.id))
      setSelectedGuestId((current) => (current === guest.id ? null : current))
    }
    setDeleteError('')

    try {
      console.info('Deleting passenger', { passengerId: guest.id, route: '/api/v1/passengers/:id' })
      await deletePassenger(guest.id, { confirmPlannedRides })
      remove()
      setSuccess(`Die Angaben zu ${nameOf(guest)} wurden gelöscht.`)
    } catch (err) {
      if (err instanceof PlannedRidesError) {
        setPlannedQuestion({ guest, message: err.message })
        return
      }
      // Somebody else was faster.
      if (err instanceof NotFoundError) remove()
      console.error('Failed to delete passenger', {
        passengerId: guest.id,
        route: '/api/v1/passengers/:id',
        error: err,
      })
      setDeleteError(err instanceof Error ? err.message : 'Fahrgast konnte nicht gelöscht werden.')
    }
  }

  function requestDeleteGuest() {
    if (selectedGuest) {
      setSuccess('')
      setIsDeleteConfirmationOpen(true)
    }
  }

  function handleOpenCreateModal() {
    if (isCrudRestricted) {
      return
    }

    setCreateForm({
      ...createEmptyForm(),
      initiativeId: initiativeFilterId == null ? '' : String(initiativeFilterId),
    })
    setCreateError('')
    setDeleteError('')
    setSuccess('')
    setIsCreateModalOpen(true)
  }

  async function handleCreateGuest() {
    if (isCrudRestricted) {
      return
    }

    setCreateError('')

    try {
      const payload = toFahrgastUpsertRequest(createForm, { isAdmin })

      if (isAdmin) {
        if (!payload.initiativeId || payload.initiativeId <= 0) {
          setCreateError('Bitte eine Initiative auswählen.')
          return
        }
      }

      setIsSaving(true)
      const savedGuest = await createFahrgast(payload)

      setGuests((prev) => [...prev, savedGuest])
      setSelectedGuestId(savedGuest.id)
      setIsCreateModalOpen(false)
      setSuccess(`${nameOf(savedGuest)} wurde als Fahrgast angelegt.`)
      // Whoever was just added is always in sight.
      if (applyFilters([savedGuest]).length === 0) {
        setSearchQuery('')
        setStatusFilter('all')
        setInitiativeFilterId(null)
      }
    } catch (err) {
      setCreateError(err instanceof Error ? err.message : 'Fahrgast konnte nicht angelegt werden.')
    } finally {
      setIsSaving(false)
    }
  }

  return (
    <main className="min-h-screen bg-slate-100 text-slate-900">
      <PassengerHeader
        isSideMenuOpen={isSideMenuOpen}
        onCloseSideMenu={closeSideMenu}
        onOpenProfile={() => navigate('/profil')}
        onOpenSideMenu={() => setIsSideMenuOpen(true)}
      />

      <div className="p-3 sm:p-4 lg:p-6">
        <section className="overflow-hidden rounded-2xl border border-slate-200 bg-white shadow-sm sm:rounded-3xl">
          <div className="border-b border-slate-200 p-4 sm:p-6">
            <h1 className="text-3xl font-bold tracking-tight text-slate-800 sm:text-4xl">Fahrgastinfos</h1>

            <PassengerSearchBar searchQuery={searchQuery} onSearchQueryChange={setSearchQuery} />
            <div className={`mt-3 grid gap-3 ${isAdmin ? 'sm:grid-cols-2 lg:grid-cols-3' : 'sm:grid-cols-2'} lg:max-w-4xl`}>
              <label className="text-sm font-semibold text-slate-700">
                Status
                <select
                  value={statusFilter}
                  onChange={(event) => setStatusFilter(event.target.value as PassengerStatusFilter)}
                  className="mt-1 min-h-11 w-full rounded-xl border border-slate-300 bg-white px-3 py-2 font-normal"
                >
                  <option value="all">Alle</option>
                  <option value="active">Aktiv</option>
                  <option value="inactive">Inaktiv</option>
                </select>
              </label>

              <label className="text-sm font-semibold text-slate-700">
                Nachname sortieren
                <select
                  value={nameSortOrder}
                  onChange={(event) => setNameSortOrder(event.target.value as PassengerNameSortOrder)}
                  className="mt-1 min-h-11 w-full rounded-xl border border-slate-300 bg-white px-3 py-2 font-normal"
                >
                  <option value="az">A-Z</option>
                  <option value="za">Z-A</option>
                </select>
              </label>
              {isAdmin ? (
                <label className="text-sm font-semibold text-slate-700">
                  Initiative filtern
                  <select
                    value={initiativeFilterId ?? ''}
                    onChange={(event) => setInitiativeFilterId(event.target.value ? Number(event.target.value) : null)}
                    className="mt-1 min-h-11 w-full rounded-xl border border-slate-300 bg-white px-3 py-2 font-normal"
                  >
                    <option value="">Alle Initiativen</option>
                    {initiatives.map((initiative) => <option key={initiative.id} value={initiative.id}>{initiative.name}</option>)}
                  </select>
                </label>
              ) : null}
            </div>
          </div>

          <PassengerTable
            filteredGuests={filteredGuests}
            isLoading={isLoading}
            loadError={loadError}
            selectedGuestId={selectedGuestId}
            onSelectedGuestIdChange={setSelectedGuestId}
          />

          {/* Next to the buttons, so that it is in sight when one of them was just pressed. */}
          {deleteError ? (
            <AnswerInSight role="alert" className={`border-y px-5 py-3 text-sm sm:px-6 ${ui.danger}`}>
              {deleteError}
            </AnswerInSight>
          ) : null}
          <div role="status">
            {success ? <AnswerInSight key={success} className={`break-words border-y px-5 py-3 text-sm sm:px-6 ${ui.success}`}>{success}</AnswerInSight> : null}
          </div>

          {!isCrudRestricted ? (
            <div className="flex w-full flex-col items-stretch gap-3 p-4 sm:flex-row sm:items-center sm:justify-end">
              <button
                type="button"
                onClick={handleOpenCreateModal}
                className="rounded-xl bg-emerald-700 px-5 py-3 text-sm font-semibold text-white transition hover:bg-emerald-800 sm:py-2.5"
              >
                Fahrgast hinzufügen
              </button>
              <button
                type="button"
                onClick={handleOpenEditModal}
                disabled={!selectedGuestId}
                className={`rounded-xl px-5 py-3 text-sm font-semibold transition sm:py-2.5 ${
                  selectedGuestId
                    ? 'border border-slate-300 bg-white text-slate-700 hover:bg-slate-50'
                    : 'cursor-not-allowed border border-slate-200 bg-slate-100 text-slate-400'
                }`}
              >
                Bearbeiten
              </button>
              <button
                type="button"
                onClick={requestDeleteGuest}
                disabled={!selectedGuestId}
                className={`rounded-xl px-5 py-3 text-sm font-semibold text-white transition sm:py-2.5 ${
                  selectedGuestId ? 'bg-rose-600 hover:bg-rose-700' : 'cursor-not-allowed bg-rose-200'
                }`}
              >
                Fahrgast löschen
              </button>
            </div>
          ) : null}
        </section>
      </div>

      {isEditModalOpen ? (
        <PassengerFormDialog
          change={openedGuest.change}
          closeLabel="Bearbeiten schließen"
          error={editError}
          form={editForm}
          initiatives={initiatives}
          isAdmin={isAdmin}
          isSaving={isSaving}
          nonAdminInitiativeName={selectedGuest?.initiativeName ?? currentUser?.initiative?.name ?? '-'}
          submitClassName="px-5 sm:py-2.5"
          submitLabel="Änderungen speichern"
          title="Fahrgast bearbeiten"
          onClose={closeForm}
          onFieldChange={handleEditFormChange}
          onSubmit={() => {
            void handleSaveGuestChanges()
          }}
        />
      ) : null}

      {isCreateModalOpen ? (
        <PassengerFormDialog
          closeLabel="Hinzufügen schließen"
          error={createError}
          form={createForm}
          initiatives={initiatives}
          initiativesError={initiativesError}
          isAdmin={isAdmin}
          isSaving={isSaving}
          nonAdminInitiativeName={currentUser?.initiative?.name ?? '-'}
          submitClassName="px-5 sm:py-2.5"
          submitLabel="Fahrgast anlegen"
          title="Fahrgast hinzufügen"
          onClose={closeForm}
          onFieldChange={handleCreateFormChange}
          onSubmit={() => {
            void handleCreateGuest()
          }}
        />
      ) : null}

      {selectedGuest ? <PassengerDetailsCard selectedGuest={selectedGuest} /> : null}
      <ConfirmationDialog
        isOpen={isDeleteConfirmationOpen}
        title="Fahrgast löschen"
        description={`Möchtest du ${selectedGuest ? nameOf(selectedGuest) : 'diesen Fahrgast'} wirklich löschen?`}
        confirmLabel="Fahrgast löschen"
        onCancel={() => setIsDeleteConfirmationOpen(false)}
        onConfirm={() => { setIsDeleteConfirmationOpen(false); void handleDeleteGuest(selectedGuest) }}
      />
      <ConfirmationDialog
        isOpen={plannedQuestion !== null}
        title="Noch eingeplant"
        description={plannedQuestion ? `${nameOf(plannedQuestion.guest)}: ${plannedQuestion.message}` : ''}
        confirmLabel="Trotzdem löschen"
        onCancel={() => setPlannedQuestion(null)}
        onConfirm={() => { setPlannedQuestion(null); void handleDeleteGuest(plannedQuestion?.guest ?? null, true) }}
      />
    </main>
  )
}

export default FahrgastinfosPage
