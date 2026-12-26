import { useMemo } from 'react'
import { useAuth } from '../context/AuthContext'

function normalizeRole(role: string) {
  return role.trim().toLowerCase()
}

function roleRank(role: string) {
  switch (role) {
    case 'admin':
      return 3
    case 'disponent':
      return 2
    case 'fahrer':
      return 1
    case 'gast':
      return 0
    default:
      return -1
  }
}

function resolveEffectiveRole(roles: string[]) {
  if (roles.length === 0) {
    return null
  }

  return [...roles].sort((a, b) => roleRank(b) - roleRank(a))[0]
}

export function useRoleVisibility() {
  const { currentUser, isLoading } = useAuth()

  return useMemo(() => {
    const normalizedRoles = Array.from(new Set(
      (currentUser?.roles ?? [])
        .filter((role): role is string => typeof role === 'string')
        .map(normalizeRole),
    ))

    const effectiveRole = resolveEffectiveRole(normalizedRoles)
    const isGuestOnly = effectiveRole === 'gast'

    const isStaff = effectiveRole === 'admin' || effectiveRole === 'disponent'
    const isAdmin = effectiveRole === 'admin'

    return {
      roles: normalizedRoles,
      activeRole: effectiveRole,
      isAuthReady: !isLoading && currentUser !== null,
      isAdmin,
      isDisponent: effectiveRole === 'disponent',
      isFahrer: effectiveRole === 'fahrer',
      hasFahrerRole: normalizedRoles.includes('fahrer'),
      isGast: isGuestOnly,
      canManageDataCrud: isStaff,
      canManagePassengers: isStaff,
      canManageTargetAddresses: isStaff,
      // Guests see the occupancy of the vehicles instead.
      canViewRides: isStaff || effectiveRole === 'fahrer',
      // Drivers receive only their own entry.
      canViewDrivers: isStaff || effectiveRole === 'fahrer',
      // Guests ask for a vehicle and see their own requests, the disposition decides (F16).
      canViewRentalRequests: isStaff || isGuestOnly,
      canViewInitiativeOptions: isStaff,
      canManageInitiatives: isAdmin,
      canManageUsers: isStaff,
      canManageRoles: isStaff,
      canManageRoleAssignments: isStaff,
      canManageNotifications: isAdmin,
      // The disposition writes to its own initiative only (F17).
      canSendBroadcasts: isStaff,
      canManageSettings: isAdmin,
    }
  }, [currentUser, isLoading])
}
