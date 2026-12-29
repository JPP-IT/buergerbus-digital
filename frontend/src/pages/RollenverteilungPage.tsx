import { useCallback, useEffect, useRef, useState } from 'react'
import { useLocation, useNavigate } from 'react-router-dom'
import { useAuth } from '../context/AuthContext'
import ProtectedSideMenu from '../components/ProtectedSideMenu'
import AdminRoleConfirmationDialog from '../features/users/components/AdminRoleConfirmationDialog'
import CreateUserModal from '../features/users/components/CreateUserModal'
import RollenverteilungHeader from '../features/users/components/RollenverteilungHeader'
import UsersRoleTable from '../features/users/components/UsersRoleTable'
import type {
  CreateUserForm,
  CreateUserPayload,
  InvitationProgress,
  PendingAdminConfirmation,
  ReloadUsersOverrides,
} from '../features/users/types'
import { getCreateRoleOptions } from '../features/users/utils'
import { useRoleVisibility } from '../hooks/useRoleVisibility'
import { renewStoredToken, setStoredToken } from '../services/httpClient'
import {
  createBenutzer,
  fetchInitiatives,
  fetchRoles,
  fetchUserProfile,
  getUsers,
  sendInvitationAgain,
  updateUserInitiative,
  updateUserRoles,
} from '../services/users'
import type { InitiativeSummary, RoleSummary, UserSummary } from '../types/UserProfile'

function RollenverteilungPage() {
  const navigate = useNavigate()
  // The page of a profile leads here once the profile is deleted.
  const { deletedProfile } = (useLocation().state ?? {}) as { deletedProfile?: { id: number; name: string } }
  const { currentUser, refreshProfile } = useAuth()
  const { canManageRoleAssignments, canManageUsers, isAdmin, isDisponent } = useRoleVisibility()
  const currentInitiativeId = currentUser?.initiative?.id ?? null
  const [isSideMenuOpen, setIsSideMenuOpen] = useState(false)
  const [isCreateModalOpen, setIsCreateModalOpen] = useState(false)
  const [searchQuery, setSearchQuery] = useState('')
  const [page, setPage] = useState(1)
  const [pageSize, setPageSize] = useState(25)
  const [totalItems, setTotalItems] = useState(0)
  const [totalPages, setTotalPages] = useState(0)
  const [users, setUsers] = useState<UserSummary[]>([])
  // Loaded before a profile was deleted, the list still has it.
  const [deletedIds, setDeletedIds] = useState<number[]>([])
  const remainingUsers = users.filter(({ id }) => !deletedIds.includes(id))
  const [roles, setRoles] = useState<RoleSummary[]>([])
  const [initiatives, setInitiatives] = useState<InitiativeSummary[]>([])
  const [isLoading, setIsLoading] = useState(true)
  const [loadError, setLoadError] = useState('')
  // Drawn anew each time, so that the same refusal for another user is told again.
  const [saveError, setSaveErrorNotice] = useState({ id: 0, text: '' })
  const setSaveError = (text: string) => setSaveErrorNotice(({ id }) => ({ id: id + 1, text }))
  const [saveSuccess, setSaveSuccess] = useState('')
  const successTimerRef = useRef<number | null>(null)
  const [savingUserId, setSavingUserId] = useState<number | null>(null)
  // The last change of the initiative of each user, with the initiative that is saved afterwards.
  const initiativeChanges = useRef(new Map<number, Promise<InitiativeSummary | null>>())
  const [invitationProgress, setInvitationProgress] = useState<Record<number, InvitationProgress>>({})
  const [pendingAdminConfirmation, setPendingAdminConfirmation] = useState<PendingAdminConfirmation | null>(null)

  const [createForm, setCreateForm] = useState<CreateUserForm>({
    roleId: '',
    initiativeId: '',
    name: '',
    email: '',
  })
  const [createFieldErrors, setCreateFieldErrors] = useState<Record<string, string>>({})
  const [createError, setCreateError] = useState('')
  const [isCreating, setIsCreating] = useState(false)

  useEffect(() => {
    return () => {
      if (successTimerRef.current) {
        window.clearTimeout(successTimerRef.current)
      }
    }
  }, [])

  const showSuccess = useCallback((message: string) => {
    setSaveSuccess(message)
    if (successTimerRef.current) {
      window.clearTimeout(successTimerRef.current)
    }
    successTimerRef.current = window.setTimeout(() => {
      setSaveSuccess('')
      successTimerRef.current = null
    }, 6000)
  }, [])

  // Told once, not again after a reload. The empty page comes first, for long enough that screen readers know it: they
  // only tell what changes in it.
  useEffect(() => {
    if (!deletedProfile) return

    const timer = window.setTimeout(() => {
      showSuccess(`Das Profil von ${deletedProfile.name} wurde gelöscht.`)
      setDeletedIds((current) => [...current, deletedProfile.id])
      navigate('.', { replace: true, state: null })
    }, 500)
    return () => window.clearTimeout(timer)
  }, [deletedProfile, navigate, showSuccess])

  useEffect(() => {
    let isActive = true

    async function loadMeta() {
      if (!canManageRoleAssignments) {
        setInitiatives([])
        setRoles([])
        return
      }

      setLoadError('')

      try {
        const [loadedInitiatives, loadedRoles] = await Promise.all([
          fetchInitiatives(),
          fetchRoles(),
        ])

        if (!isActive) {
          return
        }

        setInitiatives(loadedInitiatives)
        setRoles(loadedRoles)
      } catch (err) {
        if (isActive) {
          setLoadError(err instanceof Error ? err.message : 'Stammdaten konnten nicht geladen werden.')
        }
      }
    }

    void loadMeta()

    return () => {
      isActive = false
    }
  }, [canManageRoleAssignments])

  useEffect(() => {
    let isActive = true

    async function loadUsers() {
      if (!canManageUsers) {
        setUsers([])
        setTotalItems(0)
        setTotalPages(0)
        setIsLoading(false)
        return
      }

      setIsLoading(true)
      setLoadError('')

      try {
        const response = await getUsers(page, pageSize, searchQuery)
        if (!isActive) {
          return
        }

        setUsers(response.items)
        setTotalItems(response.totalItems)
        setTotalPages(response.totalPages)
      } catch (err) {
        if (isActive) {
          setLoadError(err instanceof Error ? err.message : 'Nutzer konnten nicht geladen werden.')
        }
      } finally {
        if (isActive) {
          setIsLoading(false)
        }
      }
    }

    void loadUsers()

    return () => {
      isActive = false
    }
  }, [canManageUsers, page, pageSize, searchQuery])

  function closeSideMenu() {
    setIsSideMenuOpen(false)
  }

  function openCreateModal() {
    if (!canManageRoleAssignments) {
      return
    }

    setCreateForm({
      roleId: '',
      initiativeId: isDisponent && currentInitiativeId != null ? String(currentInitiativeId) : '',
      name: '',
      email: '',
    })
    setCreateFieldErrors({})
    setCreateError('')
    setIsCreateModalOpen(true)
  }

  function closeCreateModal() {
    if (isCreating) {
      return
    }

    setIsCreateModalOpen(false)
  }

  function closeAdminConfirmation() {
    const isExistingUserUpdatePending =
      pendingAdminConfirmation?.kind === 'existing-user'
      && savingUserId === pendingAdminConfirmation.userId

    if (isCreating || isExistingUserUpdatePending) {
      return
    }

    setPendingAdminConfirmation(null)
  }

  function applyUserRoleUpdate(
    userId: number,
    nextRoles: string[],
    nextActiveRole: string,
    previousRoles: string[],
    previousActiveRole: string | null,
  ) {
    setUsers((prev) =>
      prev.map((entry) =>
        entry.id === userId
          ? { ...entry, roles: nextRoles, activeRole: nextActiveRole }
          : entry,
      ),
    )

    setSavingUserId(userId)

    void updateUserRoles(userId, nextRoles, nextActiveRole)
      .then(async (saved) => {
        if (saved.newToken) {
          setStoredToken(saved.newToken)
          await refreshProfile()
        }

        // The server switches the driver profile on and off together with the role.
        const [wasDriver, isDriver] = [previousRoles, saved.roles].map((names) => names.some((name) => name.toLowerCase() === 'fahrer'))
        setUsers((prev) =>
          prev.map((entry) =>
            entry.id === userId
              ? {
                  ...entry,
                  roles: saved.roles,
                  activeRole: saved.activeRole ?? nextActiveRole,
                  isActive: wasDriver === isDriver ? entry.isActive : isDriver,
                }
              : entry,
          ),
        )
      })
      .catch((err) => {
        setUsers((prev) =>
          prev.map((entry) =>
            entry.id === userId ? { ...entry, roles: previousRoles, activeRole: previousActiveRole } : entry,
          ),
        )
        setSaveError(err instanceof Error ? err.message : 'Rollen konnten nicht gespeichert werden.')
      })
      .finally(() => {
        setSavingUserId((current) => (current === userId ? null : current))
      })
  }

  async function submitCreateUser(payload: CreateUserPayload) {
    setIsCreating(true)

    try {
      await createBenutzer(payload)

      setPage(1)
      setSearchQuery(payload.email)
      // The account is there also when the list does not load. With a new search the page loads it once more by itself
      // and tells when that fails.
      const isNewSearch = page !== 1 || searchQuery !== payload.email
      await reloadUsers({ page: 1, searchQuery: payload.email }).catch((err) => {
        if (!isNewSearch) setLoadError(err instanceof Error ? err.message : 'Nutzer konnten nicht geladen werden.')
      })

      showSuccess('Benutzer wurde angelegt. Die Einladung wird per E-Mail verschickt.')
      closeCreateModal()
      setCreateForm({
        roleId: '',
        initiativeId: '',
        name: '',
        email: '',
      })
      setCreateFieldErrors({})
    } catch (err) {
      setCreateError(err instanceof Error ? err.message : 'Benutzer konnte nicht angelegt werden.')
    } finally {
      setIsCreating(false)
    }
  }

  function handleAdminConfirmation() {
    if (!pendingAdminConfirmation) {
      return
    }

    if (pendingAdminConfirmation.kind === 'existing-user') {
      const { userId, nextRoles, nextActiveRole, previousRoles, previousActiveRole } = pendingAdminConfirmation
      setPendingAdminConfirmation(null)
      applyUserRoleUpdate(userId, nextRoles, nextActiveRole, previousRoles, previousActiveRole)
      return
    }

    const { userName, email, roleId, initiativeId } = pendingAdminConfirmation
    setPendingAdminConfirmation(null)
    void submitCreateUser({
      name: userName,
      email,
      roleId,
      initiativeId,
    })
  }

  async function handleSendInvitationAgain(user: UserSummary) {
    setSaveError('')
    setInvitationProgress((prev) => ({ ...prev, [user.id]: 'sending' }))

    try {
      await sendInvitationAgain(user.id)
      setInvitationProgress((prev) => ({ ...prev, [user.id]: 'sent' }))
      showSuccess(`Die Einladung an ${user.email} wird erneut verschickt.`)
    } catch (err) {
      setSaveError(err instanceof Error ? err.message : 'Einladung konnte nicht gesendet werden.')
      // The account may have been activated or deactivated since the list was loaded.
      const profile = await fetchUserProfile(user.id).catch(() => null)
      if (profile) {
        setUsers((prev) =>
          prev.map((entry) => (entry.id === user.id ? { ...entry, accountStatus: profile.accountStatus } : entry)),
        )
      }
      setInvitationProgress((prev) =>
        Object.fromEntries(Object.entries(prev).filter(([id]) => Number(id) !== user.id)),
      )
    }
  }

  function toggleRole(userId: number, role: string) {
    if (!canManageRoleAssignments || savingUserId === userId) {
      return
    }

    const user = users.find((entry) => entry.id === userId)
    if (!user) {
      return
    }

    setSaveError('')

    const normalizedClickedRole = role.toLowerCase()
    const hasRole = user.roles.some((entry) => entry.toLowerCase() === normalizedClickedRole)
    const nextRoles = hasRole
      ? user.roles.filter((entry) => entry.toLowerCase() !== normalizedClickedRole)
      : user.roles.length < 2
        ? [...user.roles, role]
        : user.roles
    const nextActiveRole = role

    if (!hasRole && user.roles.length >= 2) {
      setSaveError('Es können maximal zwei Rollen gleichzeitig ausgewählt werden.')
      return
    }

    if (hasRole && user.roles.length <= 1) {
      setSaveError('Benutzer müssen mindestens eine Rolle haben.')
      return
    }

    if (!hasRole && normalizedClickedRole === 'admin') {
      setPendingAdminConfirmation({
        kind: 'existing-user',
        userId,
        userName: user.username,
        nextRoles,
        nextActiveRole,
        previousRoles: user.roles,
        previousActiveRole: user.activeRole ?? null,
      })
      return
    }

    applyUserRoleUpdate(userId, nextRoles, nextActiveRole, user.roles, user.activeRole ?? null)
  }

  function handleInitiativeChange(userId: number, nextValue: string) {
    if (!canManageRoleAssignments) {
      return
    }

    const nextInitiativeId = Number(nextValue)
    if (!nextInitiativeId) {
      return
    }

    const previousUser = users.find((entry) => entry.id === userId)
    if (!previousUser) {
      return
    }

    const nextInitiative = initiatives.find((entry) => entry.id === nextInitiativeId) ?? null

    setSaveError('')

    setUsers((prev) =>
      prev.map((entry) =>
        entry.id === userId ? { ...entry, initiative: nextInitiative } : entry,
      ),
    )

    // One after the other, so that the list shows what is saved in the end, whatever the server refuses.
    const changes = initiativeChanges.current
    const change = (changes.get(userId) ?? Promise.resolve(previousUser.initiative ?? null)).then((saved) =>
      updateUserInitiative(userId, nextInitiativeId).catch((err) => {
        setSaveError(err instanceof Error ? err.message : 'Initiative konnte nicht gespeichert werden.')
        return saved
      }),
    )
    changes.set(userId, change)
    void change.then((initiative) => {
      if (changes.get(userId) !== change) {
        return
      }

      changes.delete(userId)
      setUsers((prev) => prev.map((entry) => (entry.id === userId ? { ...entry, initiative } : entry)))
      // The calendar and the forms start with the own initiative, and the server reads it from the token.
      if (userId === currentUser?.id) void renewStoredToken().then(refreshProfile)
    })
  }

  const createRoleOptions = getCreateRoleOptions(roles, isDisponent)

  async function reloadUsers(overrides?: ReloadUsersOverrides) {
    const nextPage = overrides?.page ?? page
    const nextPageSize = overrides?.pageSize ?? pageSize
    const nextSearch = overrides?.searchQuery ?? searchQuery
    const response = await getUsers(nextPage, nextPageSize, nextSearch)
    setUsers(response.items)
    setTotalItems(response.totalItems)
    setTotalPages(response.totalPages)
  }

  async function handleCreateUserSubmit() {
    if (!canManageRoleAssignments) {
      return
    }

    setCreateError('')

    const nextErrors: Record<string, string> = {}
    const trimmedName = createForm.name.trim()
    const trimmedEmail = createForm.email.trim()
    const roleId = Number(createForm.roleId)
    const initiativeId = Number(createForm.initiativeId)

    if (!roleId) {
      nextErrors.roleId = 'Bitte eine Rolle auswählen.'
    }

    if (!initiativeId) {
      nextErrors.initiativeId = 'Bitte eine Initiative auswählen.'
    }

    if (!trimmedName) {
      nextErrors.name = 'Name ist erforderlich.'
    }

    if (!trimmedEmail) {
      nextErrors.email = 'E-Mail ist erforderlich.'
    } else if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(trimmedEmail)) {
      nextErrors.email = 'E-Mail ist ungültig.'
    } else if (!/^[\x21-\x7e]+@/.test(trimmedEmail)) {
      nextErrors.email = 'E-Mail ist ungültig: Vor dem @ sind keine Umlaute und kein ß erlaubt.'
    }

    setCreateFieldErrors(nextErrors)
    if (Object.keys(nextErrors).length > 0) {
      return
    }

    const selectedRole = roles.find((entry) => entry.id === roleId)
    if (!selectedRole) {
      setCreateError('Die ausgewählte Rolle konnte nicht gefunden werden.')
      return
    }

    if (selectedRole.name.toLowerCase() === 'admin') {
      setPendingAdminConfirmation({
        kind: 'new-user',
        userName: trimmedName,
        email: trimmedEmail,
        roleId,
        initiativeId,
      })
      return
    }

    await submitCreateUser({
      name: trimmedName,
      email: trimmedEmail,
      roleId,
      initiativeId,
    })
  }

  return (
    <main className="min-h-screen overflow-x-clip bg-slate-100 text-slate-900">
      <RollenverteilungHeader
        onOpenSideMenu={() => setIsSideMenuOpen(true)}
        onOpenProfile={() => navigate('/profil')}
      />

      <div className="p-2 sm:p-3 lg:p-4">
        <UsersRoleTable
          canManageRoleAssignments={canManageRoleAssignments}
          currentInitiativeId={currentInitiativeId}
          currentUserId={currentUser?.id ?? null}
          currentUserInitiativeId={currentUser?.initiative?.id ?? null}
          initiatives={initiatives}
          invitationProgress={invitationProgress}
          isAdmin={isAdmin}
          isDisponent={isDisponent}
          isLoading={isLoading}
          loadError={loadError}
          onInitiativeChange={handleInitiativeChange}
          onNavigateToProfile={(userId) => navigate(`/users/${userId}/profile`)}
          onOpenCreateModal={openCreateModal}
          onPageChange={setPage}
          onPageSizeChange={(nextPageSize) => {
            setPageSize(nextPageSize)
            setPage(1)
          }}
          onSearchChange={(nextSearchQuery) => {
            setSearchQuery(nextSearchQuery)
            setPage(1)
          }}
          onSendInvitationAgain={(user) => {
            void handleSendInvitationAgain(user)
          }}
          page={page}
          pageSize={pageSize}
          roles={roles}
          savingUserId={savingUserId}
          searchQuery={searchQuery}
          saveError={saveError}
          saveSuccess={saveSuccess}
          toggleRole={toggleRole}
          totalItems={totalItems - (users.length - remainingUsers.length)}
          totalPages={totalPages}
          users={remainingUsers}
        />
      </div>

      {isSideMenuOpen ? (
        <ProtectedSideMenu isOpen={isSideMenuOpen} onClose={closeSideMenu} />
      ) : null}

      {pendingAdminConfirmation ? (
        <AdminRoleConfirmationDialog
          isCreating={isCreating}
          onCancel={closeAdminConfirmation}
          onConfirm={handleAdminConfirmation}
          pendingAdminConfirmation={pendingAdminConfirmation}
          savingUserId={savingUserId}
        />
      ) : null}

      {isCreateModalOpen ? (
        <CreateUserModal
          canManageRoleAssignments={canManageRoleAssignments}
          createError={createError}
          createFieldErrors={createFieldErrors}
          createForm={createForm}
          createRoleOptions={createRoleOptions}
          initiatives={initiatives}
          isCreating={isCreating}
          isDisponent={isDisponent}
          onClose={closeCreateModal}
          onSubmit={() => {
            void handleCreateUserSubmit()
          }}
          setCreateForm={setCreateForm}
        />
      ) : null}
    </main>
  )
}

export default RollenverteilungPage
