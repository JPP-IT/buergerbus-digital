import { useEffect, useId, useRef, type Dispatch, type SetStateAction } from 'react'
import type { InitiativeSummary, RoleSummary } from '../../../types/UserProfile'
import type { CreateUserForm } from '../types'
import { INPUT_LIMITS } from '../../../config/inputLimits'
import { ui } from '../../../design/ui'
import { NO_AUTOFILL } from '../../../utils/autofill'
import { Field, Required } from '../../rentals/components/PeriodFields'
import { RentalDialog, RentalError } from '../../rentals/components/RentalDialog'

type CreateUserModalProps = {
  canManageRoleAssignments: boolean
  createError: string
  createFieldErrors: Record<string, string>
  createForm: CreateUserForm
  createRoleOptions: RoleSummary[]
  initiatives: InitiativeSummary[]
  isCreating: boolean
  isDisponent: boolean
  onClose: () => void
  onSubmit: () => void
  setCreateForm: Dispatch<SetStateAction<CreateUserForm>>
}

function CreateUserModal({
  canManageRoleAssignments,
  createError,
  createFieldErrors,
  createForm,
  createRoleOptions,
  initiatives,
  isCreating,
  isDisponent,
  onClose,
  onSubmit,
  setCreateForm,
}: CreateUserModalProps) {
  const id = useId()
  const fieldsRef = useRef<HTMLDivElement>(null)
  const change = (changes: Partial<CreateUserForm>) => setCreateForm((prev) => ({ ...prev, ...changes }))

  // Ties the message to its field, for screen readers.
  function describe(field: keyof CreateUserForm, hintId?: string) {
    const hasError = Boolean(createFieldErrors[field])
    return {
      'aria-invalid': hasError || undefined,
      'aria-describedby': [hasError ? `${id}-${field}` : '', hintId ?? ''].filter(Boolean).join(' ') || undefined,
    }
  }

  function renderError(field: keyof CreateUserForm) {
    const message = createFieldErrors[field]
    return message ? <p id={`${id}-${field}`} className="mt-1 text-sm text-rose-700">{message}</p> : null
  }

  // To the first mistake. With large letters it may be above the screen, with its message below the field.
  useEffect(() => {
    const field = fieldsRef.current?.querySelector<HTMLElement>('[aria-invalid="true"]')
    field?.focus({ preventScroll: true })
    field?.closest('label')?.parentElement?.scrollIntoView({ block: 'nearest' })
  }, [createFieldErrors])

  return (
    <RentalDialog
      title="Benutzer anlegen"
      submitLabel="Benutzer anlegen"
      sendingLabel="Wird angelegt …"
      isSending={isCreating}
      isSubmitDisabled={!canManageRoleAssignments}
      onClose={onClose}
      onSubmit={onSubmit}
      notice={createError ? <RentalError>{createError}</RentalError> : null}
    >
      <p className="text-sm leading-6 text-slate-600">Felder mit <Required /> sind Pflicht.</p>
      <div ref={fieldsRef} className="mt-4 grid grid-cols-1 gap-4 sm:grid-cols-2">
        <div>
          <Field label="Rolle" isRequired>
            <select
              value={createForm.roleId}
              onChange={(event) => change({ roleId: event.target.value })}
              required
              disabled={!canManageRoleAssignments || createRoleOptions.length === 0}
              className={ui.field}
              {...describe('roleId')}
            >
              <option value="">Bitte wählen...</option>
              {createRoleOptions.map((role) => <option key={role.id} value={role.id}>{role.name}</option>)}
            </select>
          </Field>
          {renderError('roleId')}
        </div>

        <div>
          <Field label="Initiative" isRequired>
            <select
              value={createForm.initiativeId}
              onChange={(event) => change({ initiativeId: event.target.value })}
              required
              disabled={!canManageRoleAssignments || initiatives.length === 0 || isDisponent}
              className={ui.field}
              {...describe('initiativeId')}
            >
              <option value="">Bitte wählen...</option>
              {initiatives.map((initiative) => <option key={initiative.id} value={initiative.id}>{initiative.name}</option>)}
            </select>
          </Field>
          {renderError('initiativeId')}
        </div>

        <div className="sm:col-span-2">
          <Field label="Name" isRequired>
            <input
              type="text"
              autoComplete={NO_AUTOFILL}
              value={createForm.name}
              maxLength={INPUT_LIMITS.username}
              onChange={(event) => change({ name: event.target.value })}
              required
              disabled={!canManageRoleAssignments}
              className={ui.field}
              {...describe('name')}
            />
          </Field>
          {renderError('name')}
        </div>

        <div className="sm:col-span-2">
          <Field label="E-Mail" isRequired>
            <input
              type="email"
              autoComplete={NO_AUTOFILL}
              value={createForm.email}
              maxLength={INPUT_LIMITS.email}
              onChange={(event) => change({ email: event.target.value })}
              required
              disabled={!canManageRoleAssignments}
              className={ui.field}
              {...describe('email', `${id}-hint`)}
            />
          </Field>
          {renderError('email')}
          <p id={`${id}-hint`} className="mt-2 text-sm text-slate-600">
            An diese Adresse geht eine Einladung. Über den Link darin wählt die Person ihr Passwort selbst.
          </p>
        </div>
      </div>
    </RentalDialog>
  )
}

export default CreateUserModal
