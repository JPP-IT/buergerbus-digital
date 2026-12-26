import { createContext, useCallback, useContext, useEffect, useState } from 'react'
import { useAuth } from './AuthContext'

type InitiativeContextValue = {
  activeInitiativeId: number | null
  setActiveInitiativeId: (initiativeId: number | null) => void
  // For whoever knows which initiatives there are: the chosen one may have been deleted.
  keepChoiceAmong: (initiatives: { id: number }[]) => void
}

const InitiativeContext = createContext<InitiativeContextValue | undefined>(undefined)

export function InitiativeProvider({ children }: { children: React.ReactNode }) {
  const { currentUser } = useAuth()
  const ownInitiativeId = currentUser?.initiative?.id ?? null
  const [activeInitiativeId, setActiveInitiativeId] = useState<number | null>(null)

  useEffect(() => {
    setActiveInitiativeId(ownInitiativeId)
  }, [currentUser?.id, ownInitiativeId])

  // Back to the own one, as after signing in. If that is gone too, the calendar takes the first one.
  const keepChoiceAmong = useCallback((initiatives: { id: number }[]) => {
    const exists = (initiativeId: number | null) => initiatives.some(({ id }) => id === initiativeId)
    setActiveInitiativeId((current) => [current, ownInitiativeId].find(exists) ?? null)
  }, [ownInitiativeId])

  return (
    <InitiativeContext.Provider value={{ activeInitiativeId, setActiveInitiativeId, keepChoiceAmong }}>
      {children}
    </InitiativeContext.Provider>
  )
}

export function useInitiative() {
  const value = useContext(InitiativeContext)
  if (!value) throw new Error('useInitiative must be used within an InitiativeProvider')
  return value
}
