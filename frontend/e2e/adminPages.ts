import { expect, type Locator, type Page } from '@playwright/test'

import { broadcast, dayFromToday, driver, initiatives, mockApi, targetAddress, type MockApi } from './mockApi'

// The master data and administration pages with their dialogs, for every check that holds for all of them: the size
// of the controls and the names of the fields (touchTargets.spec.ts), contrast and text size (admin.readability.spec.ts).

const admin = { ...driver, id: 8, username: 'verwaltung.test', email: 'verwaltung@example.invalid', vorname: 'Vera', activeRole: 'admin', roles: ['admin', 'disponent'], fahrer: null }
export const invited = { ...driver, id: 9, username: 'eingeladen.test', email: 'maximilian.mustermann@example.invalid', isActive: true, accountStatus: 'invited' }
const inactive = { ...driver, id: 10, username: 'inaktiv.test', email: 'inaktiv@example.invalid', isActive: false, accountStatus: 'inactive' }
export const passenger = {
  id: 1, vorname: 'Anna', nachname: 'Musterfrau', adresse: 'Testweg 1, 12345 Musterstadt', telefonnummer: '01234 567890', festnetznummer: '01234 567891',
  handynummer: '0170 1234567', email: 'anna@example.invalid', aktiv: true, initiativeId: 1, initiativeName: 'Testinitiative',
}
export const settings = {
  temporaryParticipantRetentionDays: 30, inactivePassengerRetentionDays: 365, enableDriverAssignmentEmails: true, enableSelfRegistrationEmails: true,
  defaultRideDurationMinutes: 60, showDashboardNotifications: true, maxEmailAttempts: 5, emailHistoryRetentionDays: 90, maxEmailsPerMinute: 30,
  enableEmailHistoryCleanup: true, auditLogRetentionDays: 365, notificationRetentionDays: 90, updatedAtUtc: '2026-12-01T00:00:00Z',
}
export const notification = {
  id: 'n1', title: 'Neue Haltestelle', message: 'Ab Montag am Marktplatz.', audience: 'All', initiativeId: null, initiativeName: null, priority: 'Info',
  validFromUtc: '2026-12-01T00:00:00Z', validUntilUtc: null, isActive: true, createdAtUtc: '2026-12-01T00:00:00Z', updatedAtUtc: null,
}
export const mail = {
  id: '3f2504e0-4f89-41d3-9a0c-0305e82c3301', emailType: 'UserCreated', recipient: 'eingeladen@example.invalid', subject: 'Einladung', status: 'Sent', attempts: 1,
  createdAtUtc: '2026-12-01T00:00:00Z', sentAtUtc: '2026-12-01T00:01:00Z', nextAttemptUtc: null, lastError: null,
}
// Searches the whole history as the server does: the subject and the address, and the kinds and states the page names.
export function findMails<T extends Pick<typeof mail, 'emailType' | 'recipient' | 'subject' | 'status'>>(url: string, mails: T[]) {
  const query = new URL(url).searchParams
  const text = (query.get('search') ?? '').trim().toLowerCase()
  const codes = query.getAll('code')
  const found = mails.filter(({ emailType, recipient, subject, status }) =>
    `${subject}\n${recipient}`.toLowerCase().includes(text) || codes.includes(emailType) || codes.includes(status))
  const [page, pageSize] = [Number(query.get('page') ?? 1), Number(query.get('pageSize') ?? 25)]
  return { items: found.slice((page - 1) * pageSize, page * pageSize), page, pageSize, totalCount: found.length }
}
export const template = {
  id: 1, templateType: 'UserCreated', displayName: 'Einladung', description: 'Geht an neue Konten.', allowedPlaceholders: ['Name', 'Link', 'ExpirationMinutes', 'ChangedFieldsSummary'], requiredPlaceholders: ['Link'],
  subject: 'Einladung', heading: 'Willkommen', intro: 'Hallo', body: 'Bitte öffne den Link.', closing: 'Viele Grüße', signature: 'Testinitiative', footer: '', updatedAtUtc: '2026-12-01T00:00:00Z',
}
export const sitePage = { id: 'p1', slug: 'datenschutzerklaerung', title: 'Datenschutz', content: 'Angaben zur Testinitiative', isPublished: true, showInFooter: true, footerSortOrder: 1 }
export const footerLink = { id: 'f1', label: 'Datenschutz', linkType: 'InternalPage', sitePageId: 'p1', sitePageSlug: 'datenschutzerklaerung', externalUrl: null, sortOrder: 1, isActive: true, openInNewTab: false }

// An admin sees everything on these pages.
export async function openAsAdmin(page: Page, path: string, answers: Record<string, unknown> = {}) {
  const api = await mockApi(page, { signedIn: true, role: 'admin' })
  await page.route(url => url.pathname in answers, route => route.fulfill({ json: answers[new URL(route.request().url()).pathname] }))
  await page.goto(path)
  return api
}

export const heading = (page: Page, name: string) => page.getByRole('heading', { name, exact: true })
// Cards on the phone, a table on the tablet.
export const inList = (locator: Locator) => locator.filter({ visible: true }).first()

type Visit = {
  open: (path: string, answers?: Record<string, unknown>) => Promise<MockApi>
  // Called for the page and for each of its dialogs, with an element that shows that it is there.
  measure: (element: Locator) => Promise<void>
}

export const adminPages: { title: string; visit: (page: Page, visit: Visit) => Promise<void> }[] = [
  {
    title: 'passengers',
    visit: async (page, { open, measure }) => {
      await open('/fahrgastinfos', { '/api/v1/passengers': [passenger] })
      await measure(inList(page.getByRole('link', { name: passenger.telefonnummer })))

      await page.getByRole('button', { name: 'Fahrgast hinzufügen' }).click()
      await measure(page.getByRole('dialog', { name: 'Fahrgast hinzufügen' }))
      await page.getByRole('button', { name: 'Hinzufügen schließen' }).click()

      await inList(page.getByRole('checkbox').or(page.getByRole('button', { name: 'Details' }))).click()
      await page.getByRole('button', { name: 'Fahrgast löschen' }).click()
      await measure(page.getByRole('dialog', { name: 'Fahrgast löschen' }))
    },
  },
  {
    title: 'vehicles',
    visit: async (page, { open, measure }) => {
      const api = await open('/fahrzeuginfos', {
        '/api/v1/initiatives/options': initiatives,
        '/api/v1/vehicles/1/maintenance': [{ id: 11, fahrzeugId: 1, initiativeId: 1, letzterTermin: `${dayFromToday(-30)}T00:00:00`, naechsterTermin: null, grund: 'Inspektion', ort: 'Werkstatt Nord', kosten: 120 }],
        '/api/v1/vehicles/1/damages': [{ id: 12, fahrzeugId: 1, initiativeId: 1, beschreibung: 'Kratzer an der Tür', entstandenAm: `${dayFromToday(-30)}T00:00:00`, behobenAm: null, status: 'Offen' }],
      })
      api.blockedPeriods.push({ id: 900, fahrzeugId: 1, von: `${dayFromToday(1)}T00:00:00`, bis: `${dayFromToday(2)}T00:00:00`, grund: 'Werkstatt' })
      await inList(page.getByRole('checkbox')).check()
      await measure(heading(page, 'Fahrzeugverwaltung'))

      await page.getByRole('button', { name: 'Daten bearbeiten' }).click()
      const dialog = page.getByRole('dialog', { name: 'Fahrzeugdaten bearbeiten' })
      await measure(dialog)
      for (const [tab, entry] of [['Wartungen', 'Werkstatt Nord'], ['Schäden', 'Kratzer an der Tür']]) {
        await dialog.getByRole('button', { name: tab }).click()
        await inList(dialog.getByRole('button', { name: 'Bearbeiten' }).or(dialog.getByRole('cell', { name: entry }))).click()
        await measure(dialog.getByRole('button', { name: 'Änderungen speichern' }))
      }
      await dialog.getByRole('button', { name: 'Sperrzeiten' }).click()
      await dialog.getByRole('button', { name: /^Bearbeiten/ }).click()
      await dialog.getByRole('checkbox', { name: 'Ganztägig' }).uncheck()
      await measure(dialog.getByRole('combobox', { name: 'Uhrzeit von: Stunde' }))
    },
  },
  {
    title: 'drivers and their form',
    visit: async (page, { open, measure }) => {
      await open('/fahrerinfos')
      await inList(page.getByRole('checkbox', { name: 'Erika Beispiel auswählen' })).check()
      await measure(heading(page, 'Fahrerinfos'))
      await page.getByRole('button', { name: 'Bearbeiten', exact: true }).click()
      await measure(page.getByRole('dialog', { name: 'Profil von Erika Beispiel bearbeiten' }))
    },
  },
  {
    title: 'target addresses',
    visit: async (page, { open, measure }) => {
      const api = await open('/zieladressen')
      api.targetAddresses.push(targetAddress(601, 'Ärztehaus am Markt'))
      await page.reload()
      await inList(page.getByRole('checkbox').or(page.getByRole('button', { name: 'Ärztehaus am Markt auswählen' }))).click()
      await measure(heading(page, 'Zieladressen'))

      await page.getByRole('button', { name: 'Bearbeiten', exact: true }).click()
      await measure(page.getByRole('dialog', { name: 'Zieladresse bearbeiten' }))
    },
  },
  {
    title: 'initiatives',
    visit: async (page, { open, measure }) => {
      await open('/initiativen', { '/api/v1/admin/initiatives/1/delete-preview': { initiativeId: 1, initiativeName: 'Testinitiative', canDelete: false, isDefault: false, reason: 'Es sind noch Konten zugeordnet.', affected: {} } })
      await measure(inList(page.getByRole('button', { name: 'Bearbeiten' })))

      await inList(page.getByRole('button', { name: 'Bearbeiten' })).click()
      await measure(heading(page, 'Initiative bearbeiten'))
      await page.getByRole('button', { name: 'Abbrechen' }).click()

      await inList(page.getByRole('button', { name: 'Löschen' })).click()
      await measure(page.getByRole('dialog', { name: 'Initiative löschen' }))
    },
  },
  {
    title: 'users and their roles',
    visit: async (page, { open, measure }) => {
      await open('/rollenverteilung', {
        '/api/v1/initiatives/options': initiatives,
        '/api/v1/roles': ['admin', 'disponent', 'fahrer', 'gast'].map((name, index) => ({ id: index + 1, name })),
        '/api/v1/users': { items: [{ ...admin, isActive: true }, inactive, invited], page: 1, pageSize: 25, totalItems: 3, totalPages: 1 },
      })
      await measure(inList(page.getByRole('button', { name: 'Einladung erneut senden' })))

      await page.getByRole('button', { name: '+ Benutzer anlegen' }).click()
      await measure(page.getByRole('dialog', { name: 'Benutzer anlegen' }))
      await page.getByRole('button', { name: 'Dialog schließen' }).click()

      // The last one is the invited user, who is not an admin yet.
      await page.getByRole('button', { name: 'admin', exact: true }).filter({ visible: true }).last().click()
      await measure(page.getByRole('dialog', { name: 'Admin-Rolle bestätigen' }))
    },
  },
  {
    title: 'profile of a user',
    visit: async (page, { open, measure }) => {
      await open(`/users/${invited.id}/profile`, { [`/api/v1/users/${invited.id}`]: invited })
      await measure(page.getByRole('button', { name: 'Profil bearbeiten' }))

      await page.getByRole('button', { name: 'Profil bearbeiten' }).click()
      await measure(page.getByRole('button', { name: 'Profil speichern' }))
    },
  },
  {
    title: 'notifications',
    visit: async (page, { open, measure }) => {
      await open('/admin/benachrichtigungen', { '/api/v1/admin/notifications': [notification] })
      await measure(page.getByRole('cell', { name: notification.title }))

      await page.getByRole('button', { name: 'Bearbeiten' }).click()
      await measure(heading(page, 'Mitteilung bearbeiten'))
    },
  },
  {
    title: 'mails',
    visit: async (page, { open, measure }) => {
      await open('/admin/email', {
        '/api/v1/admin/settings': settings,
        '/api/v1/admin/email/templates': [template],
        '/api/v1/admin/email/dashboard': { pending: 0, processing: 0, sentToday: 1, failed: 1, activeAutomaticEmails: 2 },
        '/api/v1/admin/email/outbox': { items: [mail, { ...mail, id: 'm2', status: 'Failed', lastError: 'Postfach voll' }], page: 1, pageSize: 25, totalCount: 60 },
      })
      await measure(page.getByRole('button', { name: 'Erneut senden' }))

      await page.getByRole('button', { name: 'Details öffnen' }).click()
      await measure(heading(page, 'Versandinformationen'))
    },
  },
  {
    title: 'mail to many people',
    visit: async (page, { open, measure }) => {
      const api = await open('/rundmail')
      api.broadcasts = [broadcast(1, 'Winterfahrplan', ['Sent', 'Pending']), broadcast(2, 'Weihnachtsfeier', ['Sent', 'Failed']), broadcast(3, 'Neue Haltestelle', ['Sent'])]
      await page.getByRole('button', { name: 'Aktualisieren' }).click()
      await measure(heading(page, 'Neue Haltestelle'))
      await page.getByRole('button', { name: 'Details zu Weihnachtsfeier' }).click()
      await measure(page.getByRole('dialog', { name: 'Rundmail' }).getByRole('list', { name: 'Empfänger' }))
      await page.getByRole('button', { name: 'Schließen', exact: true }).click()

      await page.getByRole('radio', { name: 'Bestimmte Rollen' }).check()
      await page.getByRole('button', { name: 'Versand vorbereiten' }).click()
      await measure(page.getByRole('alert'))
      await page.getByRole('radio', { name: 'Einzelne Personen' }).check()
      await page.getByRole('checkbox', { name: 'Erika Beispiel' }).check()
      await measure(page.getByText('1 Person ausgewählt: Erika Beispiel'))
      await page.getByLabel('Betreff').fill('Neue Datenschutzbestimmungen')
      await page.getByLabel('Nachricht').fill('Ab Januar gelten neue Zeiten.')
      await page.getByRole('button', { name: 'Versand vorbereiten' }).click()
      // The button fades in once the number is there. What counts is how it looks afterwards.
      await expect(page.getByRole('button', { name: 'Jetzt senden' })).toHaveCSS('opacity', '1')
      await measure(heading(page, 'Zusammenfassung'))
      await page.getByRole('button', { name: 'Jetzt senden' }).click()
      await measure(page.getByRole('status'))
    },
  },
  {
    title: 'templates of the mails',
    visit: async (page, { open, measure }) => {
      await open('/admin/email/templates', {
        '/api/v1/admin/email/templates': [template],
        [`/api/v1/admin/email/templates/${template.templateType}/preview`]: { subject: 'Einladung zu Bürgerbus Digital für die Testinitiative', html: '<p>Hallo</p>', plainText: 'Hallo' },
      })
      await measure(inList(page.getByRole('button', { name: 'Bearbeiten' })))

      await inList(page.getByRole('button', { name: 'Bearbeiten' })).click()
      await measure(heading(page, 'Einladung bearbeiten'))
      await page.getByRole('button', { name: 'Vorschau' }).click()
      await measure(page.getByTitle('Mail-Vorschau'))
      await page.getByRole('button', { name: 'Schließen', exact: true }).click()
      await page.getByRole('button', { name: 'Dialog schließen' }).click()

      await page.route(url => url.pathname === '/api/v1/admin/email/templates', route => route.fulfill({ status: 503 }))
      await page.reload()
      await measure(page.getByRole('button', { name: 'Erneut laden' }))
    },
  },
  {
    title: 'change log',
    visit: async (page, { open, measure }) => {
      const entry = { id: 7, timestampUtc: '2026-12-01T10:00:00Z', action: 'EMAIL_TEMPLATE_UPDATED', entityType: 'EmailTemplate', entityId: '3', initiativeName: 'Testinitiative', result: 'Success' }
      await open('/admin/audit-logs', {
        '/api/v1/admin/audit-logs': { items: [entry], page: 1, pageSize: 25, totalCount: 1 },
        '/api/v1/admin/audit-logs/7': { ...entry, metadata: {} },
      })
      await measure(page.getByRole('row').filter({ hasText: 'EmailTemplate #3' }))
      await page.getByRole('button', { name: 'Details öffnen' }).click()
      await measure(page.getByRole('dialog', { name: 'EMAIL_TEMPLATE_UPDATED' }))
    },
  },
  {
    title: 'settings',
    visit: async (page, { open, measure }) => {
      await open('/admin/einstellungen', { '/api/v1/admin/settings': settings })
      await page.getByLabel('Mailverlauf (Tage)').fill('30')
      await measure(heading(page, 'Einstellungen'))

      await page.getByRole('button', { name: 'Speichern' }).click()
      await measure(page.getByRole('dialog', { name: 'Löschfrist verkürzen?' }))
    },
  },
  {
    title: 'pages and links of the footer',
    visit: async (page, { open, measure }) => {
      await open('/admin/seiten', { '/api/v1/admin/pages': { pages: [sitePage] }, '/api/v1/admin/footer-links': { links: [footerLink] } })
      await page.getByRole('button', { name: 'Bearbeiten' }).click()
      await measure(heading(page, 'Seite bearbeiten'))
      await page.getByRole('button', { name: 'Löschen' }).click()
      await measure(page.getByRole('dialog', { name: 'Seite löschen' }))

      await page.goto('/admin/footer-links')
      await page.getByRole('button', { name: 'Bearbeiten' }).click()
      await measure(heading(page, 'Footer-Link bearbeiten'))
      await page.getByLabel('Link-Typ').selectOption('ExternalUrl')
      await measure(page.getByLabel('Externe URL'))
    },
  },
]
