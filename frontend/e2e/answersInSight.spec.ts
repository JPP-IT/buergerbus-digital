import { expect, test, type Locator, type Page, type Route } from '@playwright/test'

import { footerLink, inList, invited, mail, notification, openAsAdmin, passenger, settings, sitePage, template } from './adminPages'
import { setBrowserFontSize, widenLetters } from './layout'
import { broadcast, broadcastRecipients, dayFromToday, driver, initiatives, loginRejected, mockApi, targetAddress } from './mockApi'

// F20: the button may be far down the page, and its answer stands further up or below the screen. Whoever pressed it
// sees the answer without searching for it, also when the same answer comes once more. Nothing else moves the page.

const sizes = [
  { percent: 100, width: 360, height: 740 },
  { percent: 200, width: 360, height: 740 },
  { percent: 200, width: 740, height: 360 },
]

type Answer = { title: string; open: (page: Page) => Promise<unknown>; press: (page: Page) => Promise<void>; answer: (page: Page) => Locator; once?: boolean }

// At the upper edge of the screen, so that a message above the button is out of sight before.
async function press(button: Locator) {
  await button.evaluate(element => element.scrollIntoView({ block: 'start' }))
  await button.click()
}
const click = (name: string) => (page: Page) => press(page.getByRole('button', { name, exact: true }))
const clickLast = (name: string | RegExp) => (page: Page) => press(page.getByRole('button', { name }).filter({ visible: true }).last())
const text = (words: string) => (page: Page) => page.getByText(words, { exact: true })
const many = <T extends object>(entry: T, change: (index: number) => object) => Array.from({ length: 8 }, (_, index) => ({ ...entry, ...change(index + 1) }))
const refuse = (page: Page, method: string, path: string) =>
  page.route(url => url.pathname === path, route => route.request().method() === method ? route.fulfill({ status: 500 }) : route.fallback())
const opened = (open: (page: Page) => Promise<unknown>, ...refused: [method: string, path: string]) => async (page: Page) => {
  await open(page)
  await refuse(page, ...refused)
}

const openSettings = (page: Page) => openAsAdmin(page, '/admin/einstellungen', { '/api/v1/admin/settings': settings })
const openNotices = (page: Page) => openAsAdmin(page, '/admin/benachrichtigungen', {
  '/api/v1/admin/notifications': many(notification, index => ({ id: `n${index}` })), '/api/v1/admin/notifications/n8': { ...notification, id: 'n8' },
  '/api/v1/admin/notifications/n8/deactivate': { ...notification, id: 'n8', isActive: false },
})
const openPages = (page: Page) => openAsAdmin(page, '/admin/seiten', {
  '/api/v1/admin/pages': { pages: many(sitePage, index => ({ id: `p${index}` })) }, '/api/v1/admin/pages/p8': { ...sitePage, id: 'p8' }, '/api/v1/admin/pages/p7': {},
})
const openLinks = (page: Page) => openAsAdmin(page, '/admin/footer-links', {
  '/api/v1/admin/pages': { pages: [sitePage] }, '/api/v1/admin/footer-links': { links: many(footerLink, index => ({ id: `f${index}` })) },
  '/api/v1/admin/footer-links/f8': { ...footerLink, id: 'f8' }, '/api/v1/admin/footer-links/f7': {},
})
const openTemplates = async (page: Page) => {
  page.on('dialog', question => void question.accept())
  await openAsAdmin(page, '/admin/email/templates', {
    '/api/v1/admin/email/templates': many(template, index => ({ id: index, templateType: `T${index}` })), '/api/v1/admin/email/templates/T8': {}, '/api/v1/admin/email/templates/T8/reset': {},
  })
}
const openUser = (page: Page) => openAsAdmin(page, `/users/${invited.id}/profile`, { [`/api/v1/users/${invited.id}`]: invited })
const openDrivers = async (page: Page) => {
  await mockApi(page, { signedIn: true, role: 'disponent' })
  await page.goto('/fahrerinfos')
}
const openProfile = async (page: Page) => {
  await mockApi(page, { signedIn: true })
  await page.goto('/profil')
}
const changePassword = async (page: Page) => {
  await page.route('**/api/v1/auth/change-password', route => route.fulfill({ json: { success: true, message: '' } }))
  await page.locator('#currentPassword').fill('nur-ein-alter-test')
  for (const field of ['#newPassword', '#confirmNewPassword']) await page.locator(field).fill('nur-ein-neuer-test')
  await click('Passwort ändern')(page)
}
const mails = (page: Page) => page.getByRole('region', { name: 'E-Mails' })
const openGuestPage = (path: string) => async (page: Page) => {
  await mockApi(page)
  await page.goto(path)
}
const openLogin = async (page: Page) => {
  await openGuestPage('/')(page)
  await page.getByLabel('Passwort', { exact: true }).fill('nur-ein-test')
}
// Two entries each, so that the second answer has a button too.
const openOwnTimes = async (page: Page) => {
  const api = await mockApi(page, { signedIn: true })
  api.absences.push(...[20, 30].map(day => ({ id: day, fahrerId: 7, art: 'Urlaub', von: `${dayFromToday(day)}T00:00:00`, bis: `${dayFromToday(day + 1)}T00:00:00`, bemerkung: null })))
  api.drivers[0].dienstzeiten.push(...[1, 2].map(wochentag => ({ id: 800 + wochentag, wochentag, von: '08:00:00', bis: '12:00:00' })))
  await page.goto('/profil')
}
const deleteLastOf = (list: string) => async (page: Page) => {
  await press(page.getByRole('list', { name: list }).getByRole('button', { name: /^Löschen/ }).last())
  await page.getByRole('dialog').last().getByRole('button', { name: /löschen$/i }).click()
}
const inTurn = (...presses: ((page: Page) => Promise<void>)[]) => {
  const pressed = new WeakMap<Page, number>()
  return async (page: Page) => {
    const count = pressed.get(page) ?? 0
    pressed.set(page, count + 1)
    await presses[count](page)
  }
}
// First the last one, then the one above.
const oneAfterTheOther = (name: string) => {
  const pressed = new WeakMap<Page, number>()
  return async (page: Page) => {
    const count = pressed.get(page) ?? 0
    pressed.set(page, count + 1)
    const buttons = page.getByRole('button', { name })
    await press(buttons.nth(await buttons.count() - 1 - count))
  }
}
const editLast = (save: string | RegExp) => async (page: Page) => {
  await clickLast('Bearbeiten')(page)
  await clickLast(save)(page)
}
const deleteLast = async (page: Page) => {
  await clickLast('Löschen')(page)
  await page.getByRole('dialog').getByRole('button', { name: /löschen$/ }).click()
}
const openVehicle = async (page: Page, tab: string) => {
  const api = await openAsAdmin(page, '/fahrzeuginfos', {
    '/api/v1/initiatives/options': initiatives,
    '/api/v1/vehicles/1/maintenance': many({ fahrzeugId: 1, initiativeId: 1, letzterTermin: `${dayFromToday(-30)}T00:00:00`, naechsterTermin: null, grund: 'Inspektion', ort: 'Werkstatt Nord', kosten: 120 }, index => ({ id: index })),
    '/api/v1/vehicles/1/damages': many({ fahrzeugId: 1, initiativeId: 1, beschreibung: 'Kratzer an der Tür', entstandenAm: `${dayFromToday(-30)}T00:00:00`, behobenAm: null, status: 'Offen' }, index => ({ id: index })),
  })
  api.blockedPeriods.push(...Array.from({ length: 9 }, (_, index) => ({ id: 800 + index, fahrzeugId: 1, von: `${dayFromToday(20 + 2 * index)}T00:00:00`, bis: `${dayFromToday(21 + 2 * index)}T00:00:00`, grund: 'Werkstatt' })))
  await inList(page.getByRole('checkbox')).check()
  await page.getByRole('button', { name: 'Daten bearbeiten' }).click()
  await page.getByRole('dialog').getByRole('button', { name: tab, exact: true }).click()
}

const inDialog = (page: Page, name: string) => page.getByRole('dialog').getByRole('button', { name, exact: true }).click()
const openPassengers = async (page: Page) => {
  await openAsAdmin(page, '/fahrgastinfos', { '/api/v1/passengers': [passenger], '/api/v1/passengers/1': passenger, '/api/v1/admin/initiatives': initiatives })
  let count = 1
  await page.route(url => url.pathname === '/api/v1/passengers', route =>
    route.request().method() === 'POST' ? route.fulfill({ status: 201, json: { ...passenger, id: ++count, vorname: 'Clara' } }) : route.fallback())
  await inList(page.getByRole('checkbox').or(page.getByRole('button', { name: 'Details' }))).click()
}
const openTargetAddresses = async (page: Page) => {
  const api = await openAsAdmin(page, '/zieladressen')
  api.targetAddresses.push(targetAddress(501, 'Ärztehaus am Markt'))
  await page.reload()
  await inList(page.getByRole('checkbox').or(page.getByRole('button', { name: 'Ärztehaus am Markt auswählen' }))).click()
}
const openInitiatives = (page: Page) => openAsAdmin(page, '/initiativen', {
  '/api/v1/admin/initiatives': many(initiatives[0], index => ({ id: index, name: `Testinitiative ${index}` })), '/api/v1/admin/initiatives/8': initiatives[0],
})

const openMails = (page: Page) => openAsAdmin(page, '/admin/email', {
  '/api/v1/admin/settings': settings,
  '/api/v1/admin/email/templates': [],
  '/api/v1/admin/email/dashboard': { pending: 0, processing: 0, sentToday: 1, failed: 1, activeAutomaticEmails: 2 },
  '/api/v1/admin/email/outbox': { items: many({ ...mail, status: 'Failed', lastError: 'Postfach voll' }, index => ({ id: `m${index}` })), page: 1, pageSize: 25, totalCount: 8 },
  '/api/v1/admin/email/outbox/m8/retry': {},
})
const openBroadcasts = async (page: Page) => {
  const api = await openAsAdmin(page, '/rundmail')
  await expect(page.getByText('Es wurde noch keine Rundmail gesendet.')).toBeVisible()
  api.broadcasts.push(...Array.from({ length: 30 }, (_, index) => broadcast(index + 1, `Rundmail ${index + 1}`, ['Sent'])))
  await page.getByRole('button', { name: 'Aktualisieren' }).click()
  await expect(page.getByRole('heading', { name: 'Rundmail 25' })).toBeVisible()
  await page.getByRole('radio', { name: 'Alle aktiven Nutzer' }).check()
}
const openWithout = (path: string) => async (page: Page) => {
  await opened(page => openAsAdmin(page, '/rundmail'), 'GET', path)(page)
  await page.reload()
}
const writeToEverybody = async (page: Page) => {
  await page.getByRole('textbox', { name: 'Betreff' }).fill('Winterfahrplan')
  await page.getByRole('textbox', { name: 'Nachricht' }).fill('Ab Januar gelten neue Zeiten.')
  await click('Versand vorbereiten')(page)
}

const answers: Answer[] = [
  { title: 'settings that are saved', open: openSettings, press: click('Speichern'), answer: text('Einstellungen gespeichert.') },
  {
    title: 'settings that are refused',
    open: opened(openSettings, 'PUT', '/api/v1/admin/settings'), press: click('Speichern'), answer: text('Einstellungen konnten nicht gespeichert werden.'),
  },
  {
    title: 'a mail to everybody without a subject',
    open: openBroadcasts, press: click('Versand vorbereiten'), answer: text('Betreff und Nachricht sind erforderlich.'),
  },
  {
    title: 'a mail to everybody that is sent',
    open: openBroadcasts,
    press: async page => {
      await page.getByRole('radio', { name: 'Alle aktiven Nutzer' }).check()
      await writeToEverybody(page)
      await click('Jetzt senden')(page)
    },
    answer: text(`Rundmail an ${broadcastRecipients.length} Empfänger zur Zustellung eingereiht.`),
  },
  { title: 'older broadcasts that cannot be loaded', open: opened(openBroadcasts, 'GET', '/api/v1/admin/broadcast-emails'), press: click('Ältere'), answer: page => page.getByRole('alert').getByText('Benachrichtigungen konnten nicht geladen werden.') },
  {
    title: 'broadcasts that cannot be loaded, neither again nor older',
    open: opened(openBroadcasts, 'GET', '/api/v1/admin/broadcast-emails'), press: inTurn(click('Aktualisieren'), click('Ältere')), answer: page => page.getByRole('alert').getByText('Benachrichtigungen konnten nicht geladen werden.'),
  },
  { title: 'broadcasts that still cannot be loaded', open: openWithout('/api/v1/admin/broadcast-emails'), press: click('Erneut versuchen'), answer: page => page.getByRole('alert').getByRole('paragraph') },
  { title: 'recipients that still cannot be loaded', open: openWithout('/api/v1/admin/broadcast-emails/recipients'), press: click('Erneut versuchen'), answer: page => page.getByRole('alert').getByRole('paragraph') },
  { title: 'a mail that is sent again', open: openMails, press: clickLast('Erneut senden'), answer: text('E-Mail erneut in die Warteschlange eingereiht.') },
  {
    title: 'two mails that cannot be sent again',
    open: opened(opened(openMails, 'POST', '/api/v1/admin/email/outbox/m8/retry'), 'POST', '/api/v1/admin/email/outbox/m7/retry'), press: oneAfterTheOther('Erneut senden'), answer: page => page.getByRole('alert'),
  },
  { title: 'mails that cannot be loaded again', open: opened(openMails, 'GET', '/api/v1/admin/email/outbox'), press: click('Aktualisieren'), answer: text('E-Mail-Daten konnten nicht geladen werden.') },
  { title: 'a mail template that is saved', open: openTemplates, press: editLast('Speichern'), answer: text('Vorlage gespeichert.') },
  { title: 'a mail template that is reset', open: openTemplates, press: editLast(/Standard/), answer: text('Standardvorlage aktiviert.') },
  {
    title: 'mail templates that are still missing',
    open: async page => {
      await opened(openTemplates, 'GET', '/api/v1/admin/email/templates')(page)
      await page.reload()
    },
    press: click('Erneut laden'), answer: page => page.getByRole('alert'),
  },
  {
    title: 'a test mail',
    open: async page => {
      await openTemplates(page)
      // The window has drawn itself without the last answer before the next one is there.
      await page.route('**/api/v1/admin/email/templates/T8/test-send', async route => {
        await new Promise(resolve => setTimeout(resolve, 150))
        await route.fulfill({ json: {} })
      })
      await clickLast('Bearbeiten')(page)
    },
    press: async page => {
      await page.getByLabel('Empfänger der Testmail').fill('test@example.test')
      await click('Testmail senden')(page)
    },
    answer: text('Die Testmail wurde zur Versandwarteschlange hinzugefügt.'),
  },
  { title: 'a notice that is switched off', open: openNotices, press: clickLast('Deaktivieren'), answer: text('Mitteilung deaktiviert.'), once: true },
  {
    title: 'a notice that cannot be switched off',
    open: opened(openNotices, 'PATCH', '/api/v1/admin/notifications/n8/deactivate'), press: clickLast('Deaktivieren'), answer: page => page.getByRole('alert'),
  },
  { title: 'a notice that is saved', open: openNotices, press: editLast('Änderungen speichern'), answer: text('Mitteilung gespeichert.') },
  { title: 'a page of the footer', open: openPages, press: editLast(/speichern/i), answer: text('Seite wurde aktualisiert.') },
  { title: 'a page of the footer that is refused', open: opened(openPages, 'PUT', '/api/v1/admin/pages/p8'), press: editLast(/speichern/i), answer: page => page.getByRole('alert') },
  { title: 'two pages of the footer that are deleted', open: openPages, press: deleteLast, answer: text('Seite wurde gelöscht.') },
  { title: 'a link of the footer', open: openLinks, press: editLast(/speichern/i), answer: text('Footer-Link wurde aktualisiert.') },
  { title: 'a link of the footer that is refused', open: opened(openLinks, 'PUT', '/api/v1/admin/footer-links/f8'), press: editLast(/speichern/i), answer: page => page.getByRole('alert') },
  { title: 'two links of the footer that are deleted', open: openLinks, press: deleteLast, answer: text('Footer-Link wurde gelöscht.') },
  {
    title: 'details of two changes that are refused',
    open: opened(opened(page => openAsAdmin(page, '/admin/audit-logs', {
      '/api/v1/admin/audit-logs': {
        items: many({ timestampUtc: '2026-12-01T10:00:00Z', action: 'EMAIL_TEMPLATE_UPDATED', entityType: 'EmailTemplate', entityId: '3', initiativeName: 'Testinitiative', result: 'Success' }, index => ({ id: index })),
        page: 1, pageSize: 25, totalCount: 8,
      },
    }), 'GET', '/api/v1/admin/audit-logs/8'), 'GET', '/api/v1/admin/audit-logs/7'),
    press: oneAfterTheOther('Details öffnen'), answer: page => page.getByRole('alert'),
  },
  {
    title: 'a vehicle that is deleted',
    open: async page => {
      await openAsAdmin(page, '/fahrzeuginfos', { '/api/v1/initiatives/options': initiatives })
      await page.route(url => url.pathname === '/api/v1/vehicles/1', route => route.request().method() === 'DELETE' ? route.fulfill({ status: 204 }) : route.fallback())
    },
    press: async page => {
      await inList(page.getByRole('checkbox')).check()
      await click('Fahrzeug löschen')(page)
      await page.getByRole('dialog').getByRole('button', { name: 'Fahrzeug löschen' }).click()
    },
    answer: text('Fahrzeug wurde gelöscht.'), once: true,
  },
  {
    title: 'a vehicle that cannot be deleted',
    open: opened(page => openAsAdmin(page, '/fahrzeuginfos', { '/api/v1/initiatives/options': initiatives }), 'DELETE', '/api/v1/vehicles/1'),
    press: async page => {
      await inList(page.getByRole('checkbox')).check()
      await click('Fahrzeug löschen')(page)
      await page.getByRole('dialog').getByRole('button', { name: 'Fahrzeug löschen' }).click()
    },
    answer: page => page.getByRole('alert'),
  },
  {
    title: 'a passenger who is added',
    open: openPassengers,
    press: async page => {
      await click('Fahrgast hinzufügen')(page)
      await page.getByRole('dialog').getByLabel('Vorname').fill('Clara')
      await page.getByRole('dialog').getByLabel('Nachname').fill('Musterfrau')
      await page.getByRole('dialog').getByLabel('Initiative').selectOption('1')
      await inDialog(page, 'Fahrgast anlegen')
    },
    answer: text('Clara Musterfrau wurde als Fahrgast angelegt.'),
  },
  {
    title: 'a passenger who is saved',
    open: openPassengers,
    press: async page => {
      await click('Bearbeiten')(page)
      await inDialog(page, 'Änderungen speichern')
    },
    answer: text('Die Angaben zu Anna Musterfrau wurden gespeichert.'),
  },
  {
    title: 'a passenger who is deleted',
    open: openPassengers,
    press: async page => {
      await click('Fahrgast löschen')(page)
      await inDialog(page, 'Fahrgast löschen')
    },
    answer: text('Die Angaben zu Anna Musterfrau wurden gelöscht.'), once: true,
  },
  {
    title: 'a passenger who cannot be deleted',
    open: opened(openPassengers, 'DELETE', '/api/v1/passengers/1'),
    press: async page => {
      await click('Fahrgast löschen')(page)
      await inDialog(page, 'Fahrgast löschen')
    },
    answer: page => page.getByRole('alert'),
  },
  {
    title: 'a target address that is added',
    open: openTargetAddresses,
    press: async page => {
      await click('Zieladresse hinzufügen')(page)
      await page.getByRole('dialog').getByLabel('Bezeichnung').fill('Rathaus')
      await page.getByRole('dialog').getByLabel('Adresse').fill('Testplatz 1')
      await page.getByRole('dialog').getByLabel('Initiative').selectOption('1')
      await inDialog(page, 'Zieladresse anlegen')
    },
    answer: text('Zieladresse „Rathaus“ wurde angelegt.'),
  },
  {
    title: 'a target address that is saved',
    open: openTargetAddresses,
    press: async page => {
      await click('Bearbeiten')(page)
      await inDialog(page, 'Änderungen speichern')
    },
    answer: text('Zieladresse „Ärztehaus am Markt“ wurde gespeichert.'),
  },
  {
    title: 'a target address that is deleted',
    open: openTargetAddresses,
    press: async page => {
      await click('Zieladresse löschen')(page)
      await inDialog(page, 'Zieladresse löschen')
    },
    answer: text('Zieladresse „Ärztehaus am Markt“ wurde gelöscht.'), once: true,
  },
  {
    title: 'a target address that cannot be deleted',
    open: opened(openTargetAddresses, 'DELETE', '/api/v1/target-addresses/501'),
    press: async page => {
      await click('Zieladresse löschen')(page)
      await inDialog(page, 'Zieladresse löschen')
    },
    answer: page => page.getByRole('alert'),
  },
  {
    title: 'an initiative that is added',
    open: openInitiatives,
    press: async page => {
      await click('+ Initiative hinzufügen')(page)
      await page.getByRole('dialog').getByLabel('Name').fill('Neue Initiative')
      await inDialog(page, 'Speichern')
    },
    answer: text('Initiative wurde angelegt.'),
  },
  {
    title: 'an initiative that is changed',
    open: openInitiatives, press: editLast(/speichern/i), answer: text('Initiative wurde erfolgreich aktualisiert.'),
  },
  {
    title: 'the profile of a user',
    open: openUser,
    press: async page => {
      await click('Profil bearbeiten')(page)
      await click('Profil speichern')(page)
    },
    answer: text('Profil wurde gespeichert.'),
  },
  {
    title: 'the profile of a user that is deleted',
    open: async page => {
      await openUser(page)
      await page.route(url => url.pathname === '/api/v1/users', route => route.fulfill({ json: { items: many({ ...invited, isActive: true }, index => ({ id: 20 + index })), page: 1, pageSize: 25, totalItems: 8, totalPages: 1 } }))
    },
    press: async page => {
      await click('Profil löschen')(page)
      await inDialog(page, 'Profil löschen')
    },
    answer: text('Das Profil von Erika Beispiel wurde gelöscht.'), once: true,
  },
  {
    title: 'the profile of a user that cannot be deleted',
    open: opened(openUser, 'DELETE', `/api/v1/users/${invited.id}`),
    press: async page => {
      await click('Profil löschen')(page)
      await inDialog(page, 'Profil löschen')
    },
    answer: page => page.getByRole('alert'),
  },
  {
    title: 'the profile of a user with a wrong phone number',
    open: async page => {
      await openUser(page)
      await click('Profil bearbeiten')(page)
      await page.getByLabel('Telefonnummer').fill('0123 abc')
    },
    press: click('Profil speichern'), answer: text('Bitte prüfe die Telefonnummer.'),
  },
  { title: 'the own profile', open: openProfile, press: click('Speichern'), answer: text('Profil wurde gespeichert.') },
  { title: 'the own profile that is refused', open: opened(openProfile, 'PUT', `/api/v1/users/${driver.id}`), press: click('Speichern'), answer: page => page.getByRole('alert') },
  {
    title: 'the own profile with a wrong phone number',
    open: async page => {
      await openProfile(page)
      await page.getByLabel('Telefonnummer').fill('0123 abc')
    },
    press: click('Speichern'), answer: text('Bitte prüfe die Telefonnummer.'),
  },
  {
    title: 'a password that is changed',
    open: openProfile, press: page => changePassword(page),
    answer: text('Passwort wurde erfolgreich geändert.'),
  },
  { title: 'a password without the old one', open: openProfile, press: click('Passwort ändern'), answer: page => page.getByRole('alert') },
  {
    title: 'a duty time without a weekday',
    open: async page => {
      await openProfile(page)
      await click('Dienstzeit eintragen')(page)
    },
    press: click('Dienstzeit speichern'), answer: page => page.getByRole('form', { name: 'Dienstzeit eintragen' }).getByRole('alert'),
  },
  {
    title: 'a duty time that cannot be deleted',
    open: opened(openOwnTimes, 'DELETE', '/api/v1/duty-times/802'), press: deleteLastOf('Eingetragene Dienstzeiten'), answer: page => page.getByRole('alert'),
  },
  {
    title: 'an absence without a kind',
    open: async page => {
      await openProfile(page)
      await click('Abwesenheit eintragen')(page)
    },
    press: click('Abwesenheit speichern'), answer: page => page.getByRole('form', { name: 'Abwesenheit eintragen' }).getByRole('alert'),
  },
  { title: 'an absence that is deleted', open: openOwnTimes, press: deleteLastOf('Eingetragene Abwesenheiten'), answer: text('Die Abwesenheit wurde gelöscht.') },
  { title: 'a login without an address', open: openLogin, press: click('Login'), answer: text('Bitte E-Mail-Adresse eingeben.') },
  {
    title: 'a login that is refused',
    open: async page => {
      await openLogin(page)
      await page.getByLabel('E-Mail-Adresse').fill('niemand@example.test')
    },
    press: click('Login'), answer: text(loginRejected),
  },
  { title: 'a forgotten password without an address', open: openGuestPage('/passwort-vergessen'), press: click('Link anfordern'), answer: text('Bitte E-Mail-Adresse eingeben.') },
  {
    title: 'a forgotten password',
    open: async page => {
      await openGuestPage('/passwort-vergessen')(page)
      await page.route('**/api/v1/auth/forgot-password', route => route.fulfill({ json: { success: true, message: '' } }))
      await page.getByLabel('E-Mail-Adresse').fill('niemand@example.test')
    },
    press: click('Link anfordern'), answer: page => page.getByText(/^Falls ein Konto mit dieser E-Mail existiert/),
  },
  {
    title: 'an empty new password',
    open: openGuestPage('/reset-password?token=test'),
    press: click('Passwort speichern'), answer: page => page.getByRole('alert'),
  },
  {
    title: 'what the drivers may do',
    open: openDrivers, press: page => press(page.getByRole('checkbox', { name: /selbst übernehmen und wieder abgeben/ })), answer: page => page.getByText(/^Gespeichert\. Fahr/),
  },
  {
    title: 'what the drivers may do cannot be saved',
    open: opened(openDrivers, 'PUT', '/api/v1/initiatives/1/settings'), press: page => press(page.getByRole('checkbox', { name: /selbst übernehmen und wieder abgeben/ })), answer: page => page.getByRole('alert'),
  },
  {
    title: 'the details of a driver',
    open: async page => {
      await openDrivers(page)
      await inList(page.getByRole('checkbox', { name: /auswählen$/ })).check()
    },
    press: async page => {
      await click('Bearbeiten')(page)
      await page.getByRole('dialog').getByRole('button', { name: 'Speichern' }).click()
    },
    answer: text('Die Angaben zu Erika Beispiel wurden gespeichert.'),
  },
  {
    title: 'a kind of mail that cannot be chosen',
    open: opened(openProfile, 'PUT', '/api/v1/users/me/mail-settings'), press: page => press(mails(page).getByRole('checkbox').last()), answer: page => mails(page).getByRole('alert'),
  },
  {
    title: 'a new user without a role',
    open: async page => {
      await openAsAdmin(page, '/rollenverteilung', { '/api/v1/initiatives/options': initiatives, '/api/v1/roles': [{ id: 3, name: 'fahrer' }] })
      await page.getByRole('button', { name: '+ Benutzer anlegen' }).click()
      await page.getByRole('dialog').getByLabel('Name').fill('Max Mustermann')
      await page.getByRole('dialog').getByLabel('E-Mail').fill('max@example.test')
    },
    press: page => press(page.getByRole('dialog').getByRole('button', { name: 'Benutzer anlegen' })), answer: text('Bitte eine Rolle auswählen.'),
  },
  {
    title: 'a vehicle that is blocked',
    open: page => openVehicle(page, 'Sperrzeiten'),
    press: async page => {
      const form = page.getByRole('form', { name: 'Neue Sperrzeit' })
      const day = await page.getByRole('region', { name: 'Eingetragene Sperrzeiten' }).getByRole('listitem').count()
      await form.getByLabel('Gesperrt von').fill(dayFromToday(100 + day))
      await form.getByLabel('Letzter Tag').fill(dayFromToday(100 + day))
      await form.getByLabel('Grund').fill('Werkstatt')
      await click('Sperrzeit eintragen')(page)
    },
    answer: text('Die Sperrzeit wurde eingetragen.'),
  },
  {
    title: 'a vehicle that is not blocked any more',
    open: page => openVehicle(page, 'Sperrzeiten'),
    press: async page => {
      await clickLast(/^Löschen/)(page)
      await page.getByRole('dialog').last().getByRole('button', { name: /löschen$/i }).click()
    },
    answer: text('Die Sperrzeit wurde gelöscht.'),
  },
  {
    title: 'a vehicle that stays blocked',
    open: opened(page => openVehicle(page, 'Sperrzeiten'), 'DELETE', '/api/v1/blocked-periods/808'),
    press: async page => {
      await clickLast(/^Löschen/)(page)
      await page.getByRole('dialog').last().getByRole('button', { name: /löschen$/i }).click()
    },
    answer: page => page.getByRole('region', { name: 'Eingetragene Sperrzeiten' }).getByRole('alert'),
  },
  {
    title: 'a maintenance',
    open: async page => {
      await openVehicle(page, 'Wartungen')
      await page.route(url => url.pathname === '/api/v1/vehicles/1/maintenance', route => route.request().method() === 'POST' ? route.fulfill({ status: 201, json: { id: 99 } }) : route.fallback())
    },
    press: async page => {
      await page.getByLabel('Letzter Termin').fill(dayFromToday(-1))
      await page.getByRole('dialog').getByLabel('Ort').fill('Werkstatt Nord')
      await click('Wartung anlegen')(page)
    },
    answer: text('Wartung wurde erfolgreich angelegt.'),
  },
  {
    title: 'a damage',
    open: async page => {
      await openVehicle(page, 'Schäden')
      await page.route(url => url.pathname === '/api/v1/vehicles/1/damages', route => route.request().method() === 'POST' ? route.fulfill({ status: 201, json: { id: 99 } }) : route.fallback())
    },
    press: async page => {
      await page.getByRole('dialog').getByLabel('Beschreibung').fill('Kratzer an der Tür')
      await page.getByLabel('Entstanden am').fill(dayFromToday(-1))
      await page.getByLabel('Behoben am').focus()
      await click('Schaden anlegen')(page)
    },
    answer: text('Schaden wurde erfolgreich angelegt.'),
  },
]

// Screen readers tell what changes in a region they know already, not a region that comes with its text or right before
// it. An alert they always tell. Whatever they tell is marked here.
const markWhatIsTold = (page: Page) => page.addInitScript(() => {
  const known = new WeakSet<Element>()
  new MutationObserver(changes => {
    const added = changes.flatMap(({ addedNodes }) => [...addedNodes]).filter(node => node instanceof Element)
    for (const region of added.flatMap(element => [element, ...element.querySelectorAll('*')])) {
      if (region.getAttribute('role') === 'status') requestAnimationFrame(() => requestAnimationFrame(() => known.add(region)))
    }
    for (const { target } of changes) {
      const region = (target instanceof Element ? target : target.parentElement)?.closest('[role="status"]')
      if (region && known.has(region)) region.setAttribute('data-told', '')
    }
    for (const alert of added.flatMap(element => [element, ...element.querySelectorAll('*')])) alert.closest('[role="alert"]')?.setAttribute('data-told', '')
  }).observe(document, { childList: true, characterData: true, subtree: true })
})
const forgetWhatWasTold = (page: Page) => page.evaluate(() => document.querySelectorAll('[data-told]').forEach(region => region.removeAttribute('data-told')))
// Also what describes the field that gets the focus.
const isTold = (answer: Locator) => answer.evaluate(element =>
  element.closest('[data-told]') !== null
  || document.activeElement!.getAttribute('aria-describedby')?.split(' ').includes(element.id) === true)

// Scrolling to an answer takes a frame or two.
const settle = (page: Page) => page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(() => requestAnimationFrame(resolve)))))

for (const { percent, width, height } of sizes) {
  test.describe(`letters at ${percent} % on ${width}x${height}`, () => {
    test.beforeEach(async ({ page }) => {
      await page.setViewportSize({ width, height })
      await setBrowserFontSize(page, percent)
      await widenLetters(page)
      await markWhatIsTold(page)
    })

    for (const { title, open, press, answer, once } of answers) {
      test(`the answer is in sight: ${title}`, { tag: '@F20' }, async ({ page }) => {
        await open(page)
        for (const attempt of once ? ['first'] : ['first', 'second']) {
          await forgetWhatWasTold(page)
          await press(page)
          await expect(answer(page), `the ${attempt} answer`).toBeVisible()
          await settle(page)
          await expect(answer(page), `the ${attempt} answer`).toBeInViewport({ ratio: 1 })
          expect(await isTold(answer(page)), `a screen reader tells the ${attempt} answer`).toBe(true)
        }
      })
    }

    test('a long name is told to its end', { tag: '@F20' }, async ({ page }) => {
      const api = await openAsAdmin(page, '/zieladressen')
      api.targetAddresses.push(targetAddress(501, 'Seniorentagespflegeeinrichtung'))
      await page.reload()
      await inList(page.getByRole('checkbox').or(page.getByRole('button', { name: 'Seniorentagespflegeeinrichtung auswählen' }))).click()
      await click('Bearbeiten')(page)
      await inDialog(page, 'Änderungen speichern')
      const answer = page.getByText('Zieladresse „Seniorentagespflegeeinrichtung“ wurde gespeichert.')
      await expect(answer).toBeVisible()
      expect(await answer.evaluate(element => element.scrollWidth - element.clientWidth)).toBe(0)
    })

    // The first one arrives behind the form for the next, where nobody sees it.
    test('the second answer is in sight although the first one still stands there', { tag: '@F20' }, async ({ page }) => {
      await openTargetAddresses(page)
      const save = await hold(page, 'PUT', '/api/v1/target-addresses/501', { json: targetAddress(501, 'Ärztehaus am Markt') })
      await click('Bearbeiten')(page)
      await inDialog(page, 'Änderungen speichern')
      await inDialog(page, 'Abbrechen')
      await click('Zieladresse hinzufügen')(page)
      save()
      await expect(page.getByText('Zieladresse „Ärztehaus am Markt“ wurde gespeichert.')).toHaveCount(1)
      await page.getByRole('dialog').getByLabel('Bezeichnung').fill('Rathaus')
      await page.getByRole('dialog').getByLabel('Adresse').fill('Testplatz 1')
      await page.getByRole('dialog').getByLabel('Initiative').selectOption('1')
      await inDialog(page, 'Zieladresse anlegen')
      const second = page.getByText('Zieladresse „Rathaus“ wurde angelegt.')
      await expect(second).toBeVisible()
      await settle(page)
      await expect(second).toBeInViewport({ ratio: 1 })
    })

    test('the second answer is in sight and told although it says the same as the first one', { tag: '@F20' }, async ({ page }) => {
      await openTargetAddresses(page)
      const save = await hold(page, 'PUT', '/api/v1/target-addresses/501', { json: targetAddress(501, 'Ärztehaus am Markt') })
      await click('Bearbeiten')(page)
      await inDialog(page, 'Änderungen speichern')
      await inDialog(page, 'Abbrechen')
      await click('Bearbeiten')(page)
      save()
      const saved = page.getByText('Zieladresse „Ärztehaus am Markt“ wurde gespeichert.')
      await expect(saved).toHaveCount(1)
      await forgetWhatWasTold(page)
      await inDialog(page, 'Änderungen speichern')
      await expect(page.getByRole('dialog')).toHaveCount(0)
      await settle(page)
      await expect(saved).toBeInViewport({ ratio: 1 })
      expect(await isTold(saved)).toBe(true)
    })

    test('a number that is not one is explained where it stands', { tag: '@F20' }, async ({ page }) => {
      await openAsAdmin(page, '/admin/einstellungen', { '/api/v1/admin/settings': settings })
      for (const label of ['Standardfahrtdauer (Minuten)', 'Änderungsprotokoll (Tage)']) {
        const field = page.getByLabel(label)
        await field.fill('1.09')
        await click('Speichern')(page)
        await expect(field).toBeFocused()
        await expect(field).toHaveAccessibleDescription(/^Bitte eine ganze Zahl von \d+ bis \d+ eingeben\.$/)
        await settle(page)
        await expect(field).toBeInViewport({ ratio: 1 })
        await expect(page.getByText(/^Bitte eine ganze Zahl von/)).toBeInViewport({ ratio: 1 })
        await field.fill('60')
      }
    })
  })
}

const openToday = (page: Page) => page.getByRole('button', {
  name: new RegExp(new Intl.DateTimeFormat('de-DE', { day: 'numeric', month: 'long', year: 'numeric', timeZone: 'UTC' }).format(new Date(dayFromToday(0)))),
}).first().click()
const takeRide = (page: Page) =>
  page.getByRole('dialog').getByRole('article').filter({ hasText: 'Fahrt zur Tagespflege' }).getByRole('button', { name: 'Anmelden' }).click()
const closeDay = async (page: Page) => {
  await page.keyboard.press('Escape')
  await expect(page.getByRole('dialog')).toHaveCount(0)
}

// The answers in the calendar and in the open day come into view by themselves, see mobile.spec.ts.
test('a screen reader tells what the calendar answers', { tag: ['@F18', '@F20'] }, async ({ page }) => {
  await markWhatIsTold(page)
  await mockApi(page, { signedIn: true })
  await page.goto('/dashboard')
  const expectToBeTold = async (answer: Locator) => {
    await expect(answer).toBeVisible()
    expect(await isTold(answer)).toBe(true)
  }

  await page.getByRole('button', { name: 'Meine Fahrten in den Kalender' }).click()
  await expectToBeTold(page.getByText('Die Kalenderdatei mit deinen Fahrten ab heute ist heruntergeladen.'))

  // Refused after the day was closed.
  const refuseLate = await hold(page, 'POST', '/api/v1/rides/3/self-registration', { status: 500 })
  await openToday(page)
  await takeRide(page)
  await closeDay(page)
  refuseLate()
  await expectToBeTold(page.getByText(/^Fahrt zur Tagespflege: /))

  await openToday(page)
  await takeRide(page)
  await expectToBeTold(page.getByRole('dialog').getByText(/^Du fährst am/))
})

test('closing the day moves nothing when the refused ride is taken by then', { tag: ['@F18', '@F20'] }, async ({ page }) => {
  await page.setViewportSize({ width: 740, height: 360 })
  await mockApi(page, { signedIn: true })
  await page.goto('/dashboard')
  const refuseLate = await hold(page, 'POST', '/api/v1/rides/3/self-registration', { status: 500 })
  await openToday(page)
  await takeRide(page)
  await closeDay(page)
  await openToday(page)
  refuseLate()
  const refusal = page.getByText(/^Fahrt zur Tagespflege: /)
  await expect(refusal).toHaveCount(1)
  await takeRide(page)
  await expect(page.getByRole('dialog').getByText(/^Du fährst am/)).toBeVisible()
  await expect(refusal).toHaveCount(0)

  const before = await page.evaluate(() => scrollY)
  await closeDay(page)
  await settle(page)
  expect(await page.evaluate(() => scrollY)).toBe(before)
})

test('an empty history says so where the screen shows it', { tag: '@F20' }, async ({ page }) => {
  await openMails(page)
  await page.getByLabel('Suche', { exact: true }).fill('nichts davon')
  // The cell is as wide as the table, which scrolls sideways in its box.
  const beyondTheBox = await page.getByRole('cell', { name: 'Keine Versandereignisse gefunden.' }).evaluate(cell => {
    const words = document.createRange()
    words.selectNodeContents(cell)
    return words.getBoundingClientRect().right - cell.closest('table')!.parentElement!.getBoundingClientRect().right
  })
  expect(beyondTheBox).toBeLessThanOrEqual(0)
})

// Answers a request only when the test says so.
async function hold(page: Page, method: string, path: string, response: Parameters<Route['fulfill']>[0]) {
  let answer = () => {}
  const allowed = new Promise<void>(resolve => { answer = resolve })
  let isFirst = true
  await page.route(url => url.pathname === path, async route => {
    if (route.request().method() !== method || !isFirst) return route.fallback()
    isFirst = false
    await allowed
    return route.fulfill(response)
  })
  return answer
}
// Without the browser making up for what changes its height further up, only the page itself scrolls.
const scrolledTo = async (page: Page) => {
  await page.addStyleTag({ content: '* { overflow-anchor: none !important }' })
  await settle(page)
  return page.evaluate(() => window.scrollY)
}

type Meanwhile = { title: string; open: (page: Page) => Promise<unknown>; held: Parameters<typeof hold> extends [Page, ...infer Request] ? Request : never; press?: (page: Page) => Promise<void>; goOn: (page: Page) => Promise<unknown>; message: (page: Page) => Locator }

const fill = (label: string) => (page: Page) => page.getByRole('textbox', { name: label, exact: true }).fill('Neuer Text')

// Whoever goes on meanwhile waits for no answer.
const meanwhile: Meanwhile[] = [
  {
    title: 'a mail is searched, and another one is sent again',
    open: openMails, held: ['POST', '/api/v1/admin/email/outbox/m8/retry', { json: {} }], press: clickLast('Erneut senden'), goOn: fill('Suche'), message: text('E-Mail erneut in die Warteschlange eingereiht.'),
  },
  {
    title: 'another field is touched, and a mail is sent again',
    open: openMails, held: ['POST', '/api/v1/admin/email/outbox/m8/retry', { json: {} }], press: clickLast('Erneut senden'),
    goOn: page => page.getByRole('textbox', { name: 'Suche' }).click(), message: text('E-Mail erneut in die Warteschlange eingereiht.'),
  },
  {
    title: 'a box is ticked for a new link, and another one cannot be deleted',
    open: openLinks, held: ['DELETE', '/api/v1/admin/footer-links/f8', { status: 500 }], press: deleteLast,
    goOn: page => page.getByRole('checkbox', { name: 'Im neuen Tab öffnen' }).click(), message: page => page.getByRole('alert'),
  },
  {
    title: 'a kind of mail is chosen, and the profile above is saved',
    open: openProfile, held: ['PUT', `/api/v1/users/${driver.id}`, { json: driver }], press: click('Speichern'),
    goOn: page => mails(page).getByRole('checkbox').last().click(), message: text('Profil wurde gespeichert.'),
  },
  {
    title: 'a driver is chosen, and the setting above is saved',
    open: openDrivers, held: ['PUT', '/api/v1/initiatives/1/settings', { json: { fahrerDuerfenUebernehmen: true } }],
    press: page => press(page.getByRole('checkbox', { name: /selbst übernehmen und wieder abgeben/ })),
    goOn: page => inList(page.getByRole('checkbox', { name: /auswählen$/ })).click(), message: page => page.getByText(/^Gespeichert\. Fahr/),
  },
  {
    title: 'a mail is searched, and the mails cannot be loaded',
    open: openMails, held: ['GET', '/api/v1/admin/email/outbox', { status: 500 }], goOn: fill('Suche'), message: text('E-Mail-Daten konnten nicht geladen werden.'),
  },
  {
    title: 'a message is written, and older broadcasts cannot be loaded',
    open: openBroadcasts, held: ['GET', '/api/v1/admin/broadcast-emails', { status: 500 }], press: click('Ältere'), goOn: fill('Nachricht'), message: page => page.getByRole('alert'),
  },
  {
    title: 'a new link is written, and another one is deleted',
    open: openLinks, held: ['DELETE', '/api/v1/admin/footer-links/f8', { json: {} }], press: deleteLast, goOn: fill('Label'), message: text('Footer-Link wurde gelöscht.'),
  },
  {
    title: 'the Tab key goes on, and a notice is switched off',
    open: openNotices, held: ['PATCH', '/api/v1/admin/notifications/n8/deactivate', { json: {} }], press: clickLast('Deaktivieren'),
    goOn: page => page.keyboard.press('Shift+Tab'),
    message: text('Mitteilung deaktiviert.'),
  },
  {
    title: 'a dialog is opened, and a notice is switched off behind it',
    open: openNotices, held: ['PATCH', '/api/v1/admin/notifications/n8/deactivate', { json: {} }], press: clickLast('Deaktivieren'),
    goOn: page => page.getByRole('button', { name: 'Bearbeiten' }).last().click(), message: text('Mitteilung deaktiviert.'),
  },
  {
    title: 'a driver is searched, and the setting above is saved',
    open: openDrivers, held: ['PUT', '/api/v1/initiatives/1/settings', { json: { fahrerDuerfenUebernehmen: true } }],
    press: page => press(page.getByRole('checkbox', { name: /selbst übernehmen und wieder abgeben/ })), goOn: fill('Fahrer suchen'), message: page => page.getByText(/^Gespeichert\. Fahr/),
  },
  {
    title: 'the last kind of mail is chosen, and the first one is refused',
    open: openProfile, held: ['PUT', '/api/v1/users/me/mail-settings', { status: 500 }],
    press: page => press(mails(page).getByRole('checkbox').first()),
    goOn: page => mails(page).getByRole('checkbox').last().click(),
    message: page => mails(page).getByRole('alert'),
  },
]

for (const { percent, width, height } of sizes.slice(0, 2)) {
  test.describe(`nothing moves with letters at ${percent} % on ${width}x${height}`, () => {
    test.beforeEach(async ({ page }) => {
      await page.setViewportSize({ width, height })
      await setBrowserFontSize(page, percent)
      await widenLetters(page)
    })

    for (const { title, open, held, press, goOn, message } of meanwhile) {
      test(title, { tag: '@F20' }, async ({ page }) => {
        await open(page)
        const answer = await hold(page, ...held)
        // Without a button the page opens once more.
        if (press) await press(page)
        else await page.reload()
        await goOn(page)
        const before = await scrolledTo(page)
        answer()
        await expect(message(page)).toBeVisible()
        expect(await scrolledTo(page)).toBe(before)
      })
    }

    for (const { title, path, open } of [
      { title: 'mails', path: '/api/v1/admin/email/outbox', open: openMails },
      { title: 'broadcasts', path: '/api/v1/admin/broadcast-emails', open: openBroadcasts },
      { title: 'settings', path: '/api/v1/admin/settings', open: openSettings },
      { title: 'notices', path: '/api/v1/admin/notifications', open: openNotices },
      { title: 'links of the footer', path: '/api/v1/admin/footer-links', open: openLinks },
      { title: 'pages of the footer', path: '/api/v1/admin/pages', open: openPages },
      { title: 'mail templates', path: '/api/v1/admin/email/templates', open: openTemplates },
      { title: 'drivers', path: '/api/v1/initiatives/1/settings', open: openDrivers },
    ]) {
      test(`the page opens at its top although something is missing: ${title}`, { tag: '@F20' }, async ({ page }) => {
        await open(page)
        await refuse(page, 'GET', path)
        await page.reload()
        await expect(page.getByText(/konnten? nicht geladen werden|\b500\b/).first()).toBeAttached()
        expect(await scrolledTo(page)).toBe(0)
      })
    }

    test('a window with a test mail is closed', { tag: '@F20' }, async ({ page }) => {
      await openTemplates(page)
      await clickLast('Bearbeiten')(page)
      const dialog = page.getByRole('dialog')
      for (const status of [200, 500]) {
        await page.route('**/api/v1/admin/email/templates/T8/test-send', route => route.fulfill({ status, json: {} }))
        await dialog.getByLabel('Empfänger der Testmail').fill('test@example.test')
        await dialog.getByRole('button', { name: 'Testmail senden' }).click()
        await expect(status === 200 ? dialog.getByText('Die Testmail wurde zur Versandwarteschlange hinzugefügt.') : dialog.getByRole('alert')).toBeVisible()
        const before = await scrolledTo(page)
        await dialog.getByRole('button', { name: 'Schließen' }).click()
        await expect(dialog).toHaveCount(0)
        expect(await scrolledTo(page)).toBe(before)
        await clickLast('Bearbeiten')(page)
      }
    })

    test('a window with a saved vehicle is closed without the last changes', { tag: '@F20' }, async ({ page }) => {
      await openVehicle(page, 'Wartungen')
      await page.route(url => url.pathname === '/api/v1/vehicles/1', route => route.request().method() === 'PUT' ? route.fulfill({ json: { id: 1, ...route.request().postDataJSON() as object } }) : route.fallback())
      const dialog = page.getByRole('dialog')
      await dialog.getByLabel('Ort').fill('Werkstatt Nord')
      await dialog.getByRole('button', { name: 'Stammdaten', exact: true }).click()
      await dialog.getByRole('button', { name: 'Änderungen speichern' }).click()
      await expect(dialog.getByText('Das Fahrzeug ist gespeichert.')).toBeVisible()
      await dialog.getByRole('button', { name: 'Stammdaten', exact: true }).click()
      await dialog.getByLabel('Bezeichnung').fill('Anderer Name')
      const before = await scrolledTo(page)
      await dialog.getByRole('button', { name: 'Abbrechen' }).click()
      await expect(dialog).toHaveCount(0)
      expect(await scrolledTo(page)).toBe(before)
      // It would sound as if the last changes had been saved too.
      await expect(page.getByText('Fahrzeug wurde erfolgreich gespeichert.')).toHaveCount(0)
    })

    test('a date is typed, and the mails of the year so far cannot be loaded', { tag: '@F20' }, async ({ page }) => {
      await openMails(page)
      await refuse(page, 'GET', '/api/v1/admin/email/outbox')
      const from = page.getByLabel('Von', { exact: true })
      await from.click({ position: { x: 20, y: 20 } })
      const before = await scrolledTo(page)
      // The same day whether the browser expects the day or the month first.
      await page.keyboard.type('12122026')
      await expect(from).toHaveValue('2026-12-12')
      await expect(page.getByText('E-Mail-Daten konnten nicht geladen werden.')).toBeVisible()
      expect(await scrolledTo(page)).toBe(before)
    })

    test('the hint about a missing subject goes with the first letter and does not come back by itself', { tag: '@F20' }, async ({ page }) => {
      await openBroadcasts(page)
      const missing = page.getByText('Betreff und Nachricht sind erforderlich.')
      for (const name of ['Betreff', 'Nachricht']) {
        await click('Versand vorbereiten')(page)
        await expect(missing).toBeVisible()
        const field = page.getByRole('textbox', { name })
        await field.fill('Winterfahrplan')
        await expect(missing).toHaveCount(0)
        const before = await scrolledTo(page)
        await field.fill('')
        expect(await scrolledTo(page)).toBe(before)
        await expect(missing).toHaveCount(0)
      }
    })

    test('another page opens at its top, also after a button was pressed', { tag: '@F20' }, async ({ page }) => {
      await openSettings(page)
      await refuse(page, 'GET', '/api/v1/admin/footer-links')
      await click('Speichern')(page)
      await expect(page.getByText('Einstellungen gespeichert.')).toBeVisible()
      // As the back button of the browser does.
      await page.evaluate(() => {
        window.scrollTo(0, 0)
        history.pushState(null, '', '/admin/footer-links')
        dispatchEvent(new PopStateEvent('popstate'))
      })
      await expect(page.getByRole('alert')).toBeAttached()
      expect(await scrolledTo(page)).toBe(0)
    })
  })
}

test('the hint at a wrong number is in sight when the field is at the lower edge', { tag: '@F20' }, async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 740 })
  await openSettings(page)
  const field = page.getByLabel('Änderungsprotokoll (Tage)')
  await field.fill('1.09')
  await field.evaluate(element => element.scrollIntoView({ block: 'end' }))
  await page.getByRole('button', { name: 'Speichern', exact: true }).dispatchEvent('click')
  await expect(page.getByText(/^Bitte eine ganze Zahl von/)).toBeInViewport({ ratio: 1 })
})

test('whoever asks for older broadcasts again is not told the old message meanwhile', { tag: '@F20' }, async ({ page }) => {
  await openBroadcasts(page)
  const answerSecond = await hold(page, 'GET', '/api/v1/admin/broadcast-emails', { status: 500 })
  const answerFirst = await hold(page, 'GET', '/api/v1/admin/broadcast-emails', { status: 500 })
  answerFirst()
  await click('Ältere')(page)
  await expect(page.getByRole('alert')).toBeVisible()
  await click('Ältere')(page)
  await settle(page)
  await expect(page.getByRole('alert')).toHaveCount(0)
  answerSecond()
  await expect(page.getByRole('alert')).toBeInViewport()
})

for (const { title, path, focused } of [
  { title: 'broadcasts', path: '/api/v1/admin/broadcast-emails', focused: (page: Page) => page.getByRole('button', { name: 'Aktualisieren' }) },
  { title: 'recipients', path: '/api/v1/admin/broadcast-emails/recipients', focused: (page: Page) => page.getByRole('heading', { name: 'Neue Rundmail' }) },
]) {
  test(`whoever tries again to load the ${title} with the keyboard does not lose the place`, { tag: '@F20' }, async ({ page }) => {
    await openWithout(path)(page)
    const again = page.getByRole('button', { name: 'Erneut versuchen' })
    await again.press('Enter')
    await expect(again).toBeVisible()
    await expect(focused(page)).toBeFocused()
  })
}

test('broadcasts that cannot be loaded are not forgotten behind the summary', { tag: '@F20' }, async ({ page }) => {
  await openBroadcasts(page)
  const answer = await hold(page, 'GET', '/api/v1/admin/broadcast-emails', { status: 500 })
  await click('Aktualisieren')(page)
  await writeToEverybody(page)
  const dialog = page.getByRole('dialog')
  await expect(dialog).toBeVisible()
  answer()
  const message = page.locator('[role="alert"]')
  await expect(message).toHaveCount(1)
  await expect(dialog.getByRole('alert')).toHaveCount(0)
  await dialog.getByRole('button', { name: 'Abbrechen' }).click()
  await expect(message).toBeVisible()
})

test('a broadcast that is sent stays in sight although the list below cannot be loaded', { tag: '@F20' }, async ({ page }) => {
  // With small letters both have room on the screen.
  await page.setViewportSize({ width: 360, height: 740 })
  await setBrowserFontSize(page, 200)
  await widenLetters(page)
  await openBroadcasts(page)
  await refuse(page, 'GET', '/api/v1/admin/broadcast-emails')
  await writeToEverybody(page)
  await click('Jetzt senden')(page)
  await expect(page.getByRole('alert')).toBeVisible()
  await settle(page)
  await expect(page.getByText(/^Rundmail an \d+ Empfänger zur Zustellung eingereiht\.$/)).toBeInViewport({ ratio: 1 })
})

test('a refused mail to everybody is reported in the summary only, and not any more when that is closed', { tag: '@F20' }, async ({ page }) => {
  await openBroadcasts(page)
  await refuse(page, 'POST', '/api/v1/admin/broadcast-emails')
  await writeToEverybody(page)
  await click('Jetzt senden')(page)
  await expect(page.getByRole('dialog').getByRole('alert')).toBeVisible()
  await expect(page.locator('[role="alert"]')).toHaveCount(1)
  await page.getByRole('dialog').getByRole('button', { name: 'Abbrechen' }).click()
  await expect(page.locator('[role="alert"]')).toHaveCount(0)
  await click('Versand vorbereiten')(page)
  await expect(page.getByRole('dialog')).toBeVisible()
  await expect(page.locator('[role="alert"]')).toHaveCount(0)
})

test('the login explains what is missing the moment it goes to the field', { tag: '@F20' }, async ({ page }) => {
  await openLogin(page)
  // Later a screen reader would not tell it any more.
  await page.evaluate(() => document.addEventListener('focusin', ({ target }) => {
    const field = target as Element
    field.setAttribute('data-told', document.getElementById(field.getAttribute('aria-describedby') ?? '')?.textContent ?? '')
  }))
  await page.getByRole('button', { name: 'Login', exact: true }).click()
  await expect(page.getByLabel('E-Mail-Adresse')).toHaveAttribute('data-told', 'Bitte E-Mail-Adresse eingeben.')
})

test.describe('the login on a phone with letters at 200 %', () => {
  test.beforeEach(async ({ page }) => {
    await page.setViewportSize({ width: 360, height: 740 })
    await setBrowserFontSize(page, 200)
    await markWhatIsTold(page)
  })

  for (const { way, send } of [{ way: 'its button', send: click('Login') }, { way: 'the Enter key', send: (page: Page) => page.keyboard.press('Enter') }]) {
    test(`with ${way} what is wrong now takes the place of the last refusal`, { tag: '@F20' }, async ({ page }) => {
      await widenLetters(page)
      await openLogin(page)
      const address = page.getByLabel('E-Mail-Adresse')
      await address.fill('niemand@example.test')
      await click('Login')(page)
      await expect(page.getByText(loginRejected)).toBeVisible()
      await address.fill('niemand')
      await forgetWhatWasTold(page)
      await send(page)
      const hint = page.getByText('Bitte eine gültige E-Mail-Adresse eingeben.')
      await expect(hint).toBeVisible()
      await settle(page)
      await expect(hint).toBeInViewport({ ratio: 1 })
      expect(await isTold(hint)).toBe(true)
      await expect(page.getByText(loginRejected)).toHaveCount(0)
      // Nor does it come back with the next letter, only with the next refusal.
      await address.fill('niemand@example.test')
      await expect(hint).toHaveCount(0)
      await expect(page.getByText(loginRejected)).toHaveCount(0)
      await click('Login')(page)
      await expect(page.getByText(loginRejected)).toBeInViewport({ ratio: 1 })
    })
  }

  for (const { label, words } of [{ label: 'E-Mail-Adresse', words: 'Bitte eine gültige E-Mail-Adresse eingeben.' }, { label: 'Passwort', words: 'Bitte Passwort eingeben.' }]) {
    test(`the hint is in sight below the field at the lower edge: ${label}`, { tag: '@F20' }, async ({ page }) => {
      await openGuestPage('/')(page)
      await page.getByLabel('E-Mail-Adresse').fill(label === 'Passwort' ? 'niemand@example.test' : 'niemand')
      const field = page.getByLabel(label, { exact: true })
      await field.focus()
      await field.evaluate(element => element.scrollIntoView({ block: 'end' }))
      await page.keyboard.press('Enter')
      await expect(page.getByText(words)).toBeInViewport({ ratio: 1 })
      expect(await page.getByText(words).evaluate(element => element.closest('[data-told]') !== null), 'a screen reader tells it although the field had the focus already').toBe(true)
    })
  }
})

// It scrolls back to the field with the next frame.
test('after the Enter key the answer stays in sight in Safari too', { tag: '@F20' }, async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 600 })
  await setBrowserFontSize(page, 200)
  await openProfile(page)
  const field = page.locator('#currentPassword')
  await field.fill('nur-ein-alter-test')
  await field.evaluate(element => (element as HTMLInputElement).form!.addEventListener('submit', () => requestAnimationFrame(() => element.scrollIntoView({ block: 'start' }))))
  await field.press('Enter')
  const answer = page.getByText('Bitte alle Passwortfelder ausfüllen.')
  await expect(answer).toBeVisible()
  await settle(page)
  await expect(answer).toBeInViewport({ ratio: 1 })
})

test('an answer that is in sight already moves nothing', { tag: '@F20' }, async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 740 })
  await openProfile(page)
  const save = page.getByRole('button', { name: 'Speichern', exact: true })
  await save.evaluate(element => element.scrollIntoView({ block: 'end' }))
  await page.evaluate(() => window.scrollBy(0, 150))
  const before = await scrolledTo(page)
  await save.click()
  await expect(page.getByText('Profil wurde gespeichert.')).toBeInViewport({ ratio: 1 })
  expect(await scrolledTo(page)).toBe(before)
})

test('the hint about the phone number is in sight, also in place of a message that has moved nothing', { tag: '@F20' }, async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 740 })
  await openProfile(page)
  const answer = await hold(page, 'PUT', `/api/v1/users/${driver.id}`, { status: 500 })
  await click('Speichern')(page)
  await page.getByLabel('Telefonnummer').fill('0123 abc')
  answer()
  await expect(page.getByRole('alert')).toBeVisible()
  await click('Speichern')(page)
  await settle(page)
  await expect(page.getByText('Bitte prüfe die Telefonnummer.')).toBeInViewport({ ratio: 1 })
})

test('the hint about the phone number of a user is in sight, also in place of another message', { tag: '@F20' }, async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 740 })
  await opened(openUser, 'DELETE', `/api/v1/users/${invited.id}`)(page)
  await click('Profil bearbeiten')(page)
  await click('Profil löschen')(page)
  await page.getByRole('dialog').getByRole('button', { name: /löschen$/i }).click()
  await expect(page.getByRole('alert')).toBeVisible()
  await page.getByLabel('Telefonnummer').fill('0123 abc')
  await click('Profil speichern')(page)
  await settle(page)
  await expect(page.getByText('Bitte prüfe die Telefonnummer.')).toBeInViewport({ ratio: 1 })
})

// Two answers next to each other would leave open which one counts.
test.describe('the last answer goes when the next one comes', () => {
  const last = (page: Page, words: string) => expect(page.getByText(words, { exact: true })).toHaveCount(0)

  test('the own profile', { tag: '@F20' }, async ({ page }) => {
    await openProfile(page)
    await click('Speichern')(page)
    await expect(page.getByText('Profil wurde gespeichert.')).toBeVisible()
    await page.getByLabel('Telefonnummer').fill('0123 abc')
    await click('Speichern')(page)
    await expect(page.getByText('Bitte prüfe die Telefonnummer.')).toBeVisible()
    await last(page, 'Profil wurde gespeichert.')
  })

  test('the own password', { tag: '@F20' }, async ({ page }) => {
    await openProfile(page)
    await changePassword(page)
    await expect(page.getByText('Passwort wurde erfolgreich geändert.')).toBeVisible()
    await click('Passwort ändern')(page)
    await expect(page.getByText('Bitte alle Passwortfelder ausfüllen.')).toBeVisible()
    await last(page, 'Passwort wurde erfolgreich geändert.')
  })

  test('mails that are sent again', { tag: '@F20' }, async ({ page }) => {
    await opened(openMails, 'POST', '/api/v1/admin/email/outbox/m7/retry')(page)
    const again = page.getByRole('button', { name: 'Erneut senden' })
    await again.nth(7).click()
    await expect(page.getByText('E-Mail erneut in die Warteschlange eingereiht.')).toBeVisible()
    await again.nth(6).click()
    await expect(page.getByRole('alert')).toBeVisible()
    await last(page, 'E-Mail erneut in die Warteschlange eingereiht.')
  })

  test('links of the footer', { tag: '@F20' }, async ({ page }) => {
    await openLinks(page)
    const answer = await hold(page, 'DELETE', '/api/v1/admin/footer-links/f8', { status: 500 })
    answer()
    await deleteLast(page)
    await expect(page.getByRole('alert')).toBeVisible()
    await deleteLast(page)
    await expect(page.getByText('Footer-Link wurde gelöscht.')).toBeVisible()
    await expect(page.getByRole('alert')).toHaveCount(0)
  })
})

test('an old message comes back with its tab, and the tab stays in sight', { tag: '@F20' }, async ({ page }) => {
  await page.setViewportSize({ width: 740, height: 360 })
  await setBrowserFontSize(page, 200)
  await widenLetters(page)
  await openVehicle(page, 'Sperrzeiten')
  const tab = (name: string) => page.getByRole('dialog').getByRole('button', { name, exact: true })
  await tab('Wartungen').click()
  await page.route(url => url.pathname === '/api/v1/vehicles/1/maintenance', route => route.request().method() === 'POST' ? route.fulfill({ status: 201, json: { id: 99 } }) : route.fallback())
  await page.getByLabel('Letzter Termin').fill(dayFromToday(-1))
  await page.getByRole('dialog').getByLabel('Ort').fill('Werkstatt Nord')
  await click('Wartung anlegen')(page)
  const message = page.getByText('Wartung wurde erfolgreich angelegt.')
  await expect(message).toBeInViewport({ ratio: 1 })
  await tab('Schäden').click()
  await tab('Wartungen').click()
  await expect(message).toBeVisible()
  await settle(page)
  await expect(tab('Wartungen')).toBeInViewport({ ratio: 1 })
})
