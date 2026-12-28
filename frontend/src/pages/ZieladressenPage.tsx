import { useEffect, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { AnswerInSight } from '../components/AnswerInSight'
import { ConfirmationDialog } from '../components/dialogs/ConfirmationDialog'
import { ui } from '../design/ui'
import { PassengerHeader } from '../features/passengers/components/PassengerHeader'
import { PassengerSearchBar } from '../features/passengers/components/PassengerSearchBar'
import { TargetAddressFormDialog } from '../features/targetAddresses/components/TargetAddressFormDialog'
import { TargetAddressTable } from '../features/targetAddresses/components/TargetAddressTable'
import { filterTargetAddresses, sortTargetAddresses, type TargetAddressSortOrder } from '../features/targetAddresses/utils'
import { useRoleVisibility } from '../hooks/useRoleVisibility'
import { NotFoundError } from '../services/fahrtApi'
import { getInitiativen } from '../services/initiativeApi'
import { deleteZieladresse, getZieladressen } from '../services/zieladresseApi'
import type { Initiative } from '../types/Initiative'
import type { Zieladresse } from '../types/Zieladresse'

const messageOf = (error: unknown, fallback: string) => error instanceof Error ? error.message : fallback

/** The target addresses that can be used again (F03). The server sends admins all of them and the disposition those of its own initiative. */
function ZieladressenPage() {
  const navigate = useNavigate()
  const { isAdmin } = useRoleVisibility()
  const [isSideMenuOpen, setIsSideMenuOpen] = useState(false)
  const [addresses, setAddresses] = useState<Zieladresse[] | null>(null)
  const [initiatives, setInitiatives] = useState<Initiative[]>([])
  const [loadError, setLoadError] = useState('')
  const [initiativesError, setInitiativesError] = useState('')
  const [deleteError, setDeleteError] = useState('')
  // Numbered, so that the same words once more are a new message.
  const [success, setSuccess] = useState({ text: '', number: 0 })
  const showSuccess = (text: string) => setSuccess(({ number }) => ({ text, number: number + 1 }))
  const [search, setSearch] = useState('')
  const [sortOrder, setSortOrder] = useState<TargetAddressSortOrder>('az')
  const [initiativeId, setInitiativeId] = useState<number | null>(null)
  const [selectedId, setSelectedId] = useState<number | null>(null)
  const [openDialog, setOpenDialog] = useState<'add' | 'edit' | 'delete' | null>(null)
  const [isDeleting, setIsDeleting] = useState(false)

  const visible = sortTargetAddresses(filterTargetAddresses(addresses ?? [], { search, initiativeId }), sortOrder)
  // An entry that is filtered out is not changed or deleted unseen. An open form stays, also when somebody else has
  // changed the entry so that it does not fit any more.
  const selected = (openDialog === 'edit' ? addresses ?? [] : visible).find((item) => item.id === selectedId) ?? null

  useEffect(() => {
    let isActive = true
    void getZieladressen()
      .then((loaded) => { if (isActive) setAddresses(loaded) })
      .catch((reason: unknown) => { if (isActive) setLoadError(messageOf(reason, 'Die Zieladressen konnten nicht geladen werden.')) })
    return () => { isActive = false }
  }, [])

  useEffect(() => {
    if (!isAdmin) return
    let isActive = true
    void getInitiativen()
      .then((loaded) => { if (isActive) setInitiatives(loaded) })
      .catch((reason: unknown) => { if (isActive) setInitiativesError(messageOf(reason, 'Initiativen konnten nicht geladen werden.')) })
    return () => { isActive = false }
  }, [isAdmin])

  function open(dialog: 'add' | 'edit' | 'delete') {
    showSuccess('')
    setOpenDialog(dialog)
  }

  function handleSaved(saved: Zieladresse, isOpen: boolean) {
    const isNew = !addresses?.some(({ id }) => id === saved.id)
    showSuccess(`Zieladresse „${saved.bezeichnung}“ wurde ${isNew ? 'angelegt' : 'gespeichert'}.`)
    setAddresses((current) => [...(current ?? []).filter((item) => item.id !== saved.id), saved])
    setDeleteError('')
    // Closed while it was still being saved. By now another form may be open, which stays as it is.
    if (!isOpen) return
    setSelectedId(saved.id)
    setOpenDialog(null)
    // What was just saved is always in sight.
    if (filterTargetAddresses([saved], { search, initiativeId }).length === 0) {
      setSearch('')
      setInitiativeId(null)
    }
  }

  async function handleDelete({ id, bezeichnung }: Zieladresse) {
    const remove = () => setAddresses((current) => (current ?? []).filter((item) => item.id !== id))
    setDeleteError('')
    setIsDeleting(true)
    try {
      await deleteZieladresse(id)
      remove()
      showSuccess(`Zieladresse „${bezeichnung}“ wurde gelöscht.`)
    } catch (reason) {
      // Somebody else was faster.
      if (reason instanceof NotFoundError) remove()
      setDeleteError(messageOf(reason, 'Die Zieladresse konnte nicht gelöscht werden.'))
    }
    setIsDeleting(false)
    setOpenDialog(null)
  }

  return (
    <main className="min-h-screen bg-slate-100 text-slate-900">
      <PassengerHeader
        isSideMenuOpen={isSideMenuOpen}
        onCloseSideMenu={() => setIsSideMenuOpen(false)}
        onOpenProfile={() => navigate('/profil')}
        onOpenSideMenu={() => setIsSideMenuOpen(true)}
      />

      <div className="p-3 sm:p-4 lg:p-6">
        <section className="overflow-hidden rounded-2xl border border-slate-200 bg-white shadow-sm sm:rounded-3xl">
          <div className="border-b border-slate-200 p-4 sm:p-6">
            <h1 className="text-3xl font-bold tracking-tight text-slate-800 sm:text-4xl">Zieladressen</h1>

            <PassengerSearchBar searchQuery={search} onSearchQueryChange={setSearch} label="Zieladressen suchen" placeholder="Suche nach Bezeichnung, Adresse, Hinweisen ..." />
            <div className="mt-3 grid gap-3 sm:grid-cols-2 lg:max-w-4xl">
              <label className="text-sm font-semibold text-slate-700">
                Bezeichnung sortieren
                <select value={sortOrder} onChange={(event) => setSortOrder(event.target.value as TargetAddressSortOrder)} className={`${ui.field} font-normal`}>
                  <option value="az">A-Z</option>
                  <option value="za">Z-A</option>
                </select>
              </label>
              {isAdmin ? (
                <label className="text-sm font-semibold text-slate-700">
                  Initiative filtern
                  <select value={initiativeId ?? ''} onChange={(event) => setInitiativeId(event.target.value ? Number(event.target.value) : null)} className={`${ui.field} font-normal`}>
                    <option value="">Alle Initiativen</option>
                    {initiatives.map((initiative) => <option key={initiative.id} value={initiative.id}>{initiative.name}</option>)}
                  </select>
                </label>
              ) : null}
            </div>
          </div>

          {initiativesError ? <p role="alert" className={`border-b px-5 py-3 text-sm sm:px-6 ${ui.danger}`}>{initiativesError}</p> : null}

          <TargetAddressTable
            addresses={visible}
            emptyText={loadError || (addresses === null ? 'Zieladressen werden geladen …' : addresses.length === 0 ? 'Noch keine Zieladresse vorhanden.' : 'Keine passende Zieladresse gefunden.')}
            selectedId={selected?.id ?? null}
            onSelect={setSelectedId}
          />

          {/* Next to the buttons, so that it is in sight when one of them was just pressed. */}
          {deleteError ? <AnswerInSight role="alert" className={`border-y px-5 py-3 text-sm sm:px-6 ${ui.danger}`}>{deleteError}</AnswerInSight> : null}
          <div role="status">
            {success.text ? <AnswerInSight key={success.number} className={`break-words border-y px-5 py-3 text-sm sm:px-6 ${ui.success}`}>{success.text}</AnswerInSight> : null}
          </div>
          <div className="flex w-full flex-col items-stretch gap-3 p-4 sm:flex-row sm:items-center sm:justify-end">
            <button type="button" onClick={() => open('add')} disabled={addresses === null} className="min-h-11 rounded-xl bg-emerald-700 px-5 py-2 text-sm font-semibold text-white transition hover:bg-emerald-800 disabled:cursor-not-allowed disabled:opacity-50">
              Zieladresse hinzufügen
            </button>
            <button type="button" onClick={() => open('edit')} disabled={!selected} className={ui.secondaryButton}>Bearbeiten</button>
            <button type="button" onClick={() => open('delete')} disabled={!selected} className={ui.dangerButton}>Zieladresse löschen</button>
          </div>
        </section>
      </div>

      {openDialog === 'add' || (openDialog === 'edit' && selected) ? (
        <TargetAddressFormDialog
          address={openDialog === 'edit' ? selected : null}
          initiativeId={initiativeId}
          initiatives={initiatives}
          isAdmin={isAdmin}
          onClose={() => setOpenDialog(null)}
          onSaved={handleSaved}
          onReloaded={setAddresses}
        />
      ) : null}

      <ConfirmationDialog
        isOpen={openDialog === 'delete' && selected !== null}
        title="Zieladresse löschen"
        description={`Möchtest du „${selected?.bezeichnung ?? ''}“ wirklich löschen?`}
        confirmLabel="Zieladresse löschen"
        isConfirming={isDeleting}
        onCancel={() => { if (!isDeleting) setOpenDialog(null) }}
        onConfirm={() => { if (selected) void handleDelete(selected) }}
      />
    </main>
  )
}

export default ZieladressenPage
