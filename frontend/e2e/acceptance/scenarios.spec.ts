import { createRegularPassenger, mailPageUrl, uniqueSuffix, waitForMail } from './api'
import { frontendUrl } from './environment'
import { expect, test } from './fixtures'
import {
  addPassengers, chooseDriver, closeForm, editRide, expectPassengers, expectRefused, expectTime, fillPassenger,
  openMenu, openRideDay, removePassenger, save, seatSections, setTime, signIn, signOut, startNewRide,
  type Passenger, type StoredRide,
} from './planner'

// The five scenarios of the acceptance test that run automatically. The numbers are those of the test concept.

// Synthetic passengers; no real person.
const anna: Passenger = {
  name: 'Anna Testgast', phone: '0170 0000001', from: 'Testweg 1, 00000 Testort', to: 'Testpraxis, 00000 Testort',
  pickup: '08:45', appointment: '09:15', returnTrip: { pickup: '11:00' },
}
const bernd: Passenger = {
  name: 'Bernd Testgast', phone: '0170 0000002', notes: 'Klingel defekt, bitte anrufen.',
  from: 'Testweg 2, 00000 Testort', to: 'Testmarkt, 00000 Testort', pickup: '09:00', dropOff: '09:30', aid: 'Rollator',
}
const clara: Passenger = {
  name: 'Clara Testgast', phone: '0170 0000003', from: 'Testweg 3, 00000 Testort', to: 'Testmarkt, 00000 Testort',
  pickup: '09:10', dropOff: '09:30', companion: true,
}

test.describe('Scenario 1: account from the invitation to the first login', () => {
  test('an invited person sets a password and signs in', { tag: '@F01' }, async ({ page, browser, initiative }) => {
    const suffix = uniqueSuffix()
    const invited = { name: `Test Einladung ${suffix}`, email: `einladung.${suffix}@example.invalid`, password: 'Eigenes-Passwort-1' }

    await test.step('the planner invites a new driver', async () => {
      await signIn(page, initiative.disposition)
      await openMenu(page)
      await page.getByRole('button', { name: 'Rollenverteilung' }).click()
      await page.getByRole('button', { name: 'Benutzer anlegen' }).click()

      const form = page.getByRole('region', { name: 'Benutzer anlegen' })
      await form.getByRole('combobox').first().selectOption({ label: 'Fahrer' })
      await form.getByRole('textbox').first().fill(invited.name)
      await form.getByRole('textbox').nth(1).fill(invited.email)
      await form.getByRole('button', { name: 'Benutzer anlegen', exact: true }).click()
      await expect(page.getByText('Benutzer wurde angelegt. Die Einladung wird per E-Mail verschickt.')).toBeVisible()
    })

    // The invited person sits at another device, without the login of the planner.
    const context = await browser.newContext()
    const guest = await context.newPage()

    const link = await test.step('the invitation arrives with a link', async () => {
      await waitForMail(invited.email)
      await guest.goto(mailPageUrl(invited.email))
      const href = await guest.getByRole('link').first().getAttribute('href')
      expect(href).toContain(`${frontendUrl}/konto-aktivieren#token=`)
      return href!
    })

    const setPassword = async (password: string) => {
      await guest.goto(link)
      await guest.getByLabel('Neues Passwort', { exact: true }).fill(password)
      await guest.getByLabel('Passwort wiederholen', { exact: true }).fill(password)
      await guest.getByRole('button', { name: 'Konto aktivieren' }).click()
    }

    await test.step('the person sets a password and activates the account', async () => {
      await setPassword(invited.password)
      await expect(guest.getByText('Dein Konto ist jetzt aktiv.')).toBeVisible()
      await expect(guest.getByRole('heading', { name: 'Login' })).toBeVisible()
    })

    await test.step('a wrong password is refused with a clear message', async () => {
      await signIn(guest, { ...invited, password: 'Falsches-Passwort-1' })
      await expect(guest.getByRole('alert')).toHaveText('Anmeldung nicht möglich. Bitte prüfe E-Mail-Adresse und Passwort.')
    })

    await test.step('the person signs in and out', async () => {
      await signIn(guest, invited)
      await expect(guest).toHaveURL(/\/dashboard$/)
      await signOut(guest)
    })

    await test.step('the link does not work a second time', async () => {
      await setPassword('Anderes-Passwort-1')
      await expect(guest.getByText('Das Passwort wurde schon gesetzt, der Link gilt nicht mehr.')).toBeVisible()
      await signIn(guest, invited)
      await expect(guest).toHaveURL(/\/dashboard$/)
    })

    await context.close()
  })
})

test.describe('Scenario 4: a ride with several passengers', () => {
  test('nothing of what was entered is lost', { tag: ['@F06', '@F07'] }, async ({ page, browser, initiative }) => {
    // Anna is a regular passenger: name, address, number and notes come from the passenger list.
    const regular = { ...anna, notes: 'Wartet im Hausflur.' }
    await createRegularPassenger(initiative.id, {
      vorname: 'Anna', nachname: 'Testgast', adresse: anna.from!, telefonnummer: anna.phone!, hinweise: regular.notes,
    })

    await test.step('the planner enters the ride', async () => {
      await signIn(page, initiative.disposition)
      const form = await startNewRide(page)
      await form.getByLabel('Fahrzeug', { exact: true }).selectOption(String(initiative.bus.id))
      await chooseDriver(form, initiative.fahrer)
      await setTime(form, 'Abfahrt', '08:30')
      await setTime(form, 'Endzeit', '12:00')
      await addPassengers(form, [
        { name: anna.name, regular: true, to: anna.to, pickup: anna.pickup, appointment: anna.appointment, returnTrip: anna.returnTrip },
        bernd,
        clara,
      ])
      await form.getByLabel('Bemerkungen').fill('Bitte vollgetankt zurückgeben.')
      await save(form, 'Fahrt erstellen')
    })

    await test.step('the day shows the ride', async () => {
      const day = await openRideDay(page)
      const ride = day.getByRole('article')
      await expect(ride).toHaveCount(1)
      await expect(ride).toContainText('Abfahrt 08:30 Uhr · Ende 12:00 Uhr')
      await expect(ride).toContainText('Fahrgäste: 3')
      await expect(ride).toContainText(`Fahrer: ${initiative.fahrer.name}`)
      await day.getByRole('button', { name: 'Dialog schließen' }).click()
    })

    await test.step('opened again, every entry is still there', async () => {
      await page.reload()
      const { form } = await editRide(page)
      await expect(form.getByLabel('Fahrzeug', { exact: true })).toHaveValue(String(initiative.bus.id))
      await expect(form.getByPlaceholder('Name des Fahrers')).toHaveValue(initiative.fahrer.name)
      await expectTime(form, 'Abfahrt', '08:30')
      await expectTime(form, 'Endzeit', '12:00')
      await expect(form.getByLabel('Bemerkungen')).toHaveValue('Bitte vollgetankt zurückgeben.')
      await expectPassengers(form, [
        // The way back starts where the way there ends, unless the planner enters something else.
        { ...regular, returnTrip: { from: anna.to, to: anna.from, pickup: '11:00' } },
        bernd,
        clara,
      ])
    })

    await test.step('the driver sees the ride with its passengers', async () => {
      const context = await browser.newContext()
      const phone = await context.newPage()
      await signIn(phone, initiative.fahrer)
      const ride = (await openRideDay(phone)).getByRole('article')
      await expect(ride).toContainText(`${initiative.bus.bezeichnung} (${initiative.bus.kennzeichen})`)
      await ride.getByRole('button', { name: 'Fahrgäste anzeigen' }).click()
      const passengers = ride.getByRole('list', { name: 'Fahrgäste' }).getByRole('listitem').filter({ has: phone.getByRole('checkbox') })
      await expect(passengers).toHaveCount(3)
      await expect(passengers.nth(0)).toContainText('Wartet im Hausflur.')
      await expect(passengers.nth(1)).toContainText('Klingel defekt, bitte anrufen.')
      await expect(passengers.nth(2)).toContainText('Mit Begleitperson')
      await context.close()
    })
  })
})

test.describe('Scenario 5: one passenger changes, the rest of the ride stays', () => {
  // Everything about the ride that a change of one passenger must not touch.
  const rideFields = ['datum', 'datumBis', 'startzeit', 'endzeit', 'fahrerId', 'fahrzeugId', 'status', 'titel', 'zielort', 'bemerkung', 'tour']
  const rideOf = (stored: StoredRide) => Object.fromEntries(rideFields.map(field => [field, stored[field]]))
  const passengerOf = (stored: StoredRide, vorname: string) => stored.teilnehmer.find(entry => entry.vorname === vorname)

  test('changing and removing a passenger leaves the others alone', { tag: '@F07' }, async ({ page, initiative }) => {
    await signIn(page, initiative.disposition)
    const form = await startNewRide(page)
    await chooseDriver(form, initiative.fahrer)
    await setTime(form, 'Abfahrt', '08:30')
    await setTime(form, 'Endzeit', '12:00')
    await addPassengers(form, [anna, bernd, clara])
    await save(form, 'Fahrt erstellen')

    const changedBernd = { ...bernd, phone: '0170 0000099', pickup: '09:05' }
    const before = await test.step('change the second of three passengers', async () => {
      const { form, stored } = await editRide(page)
      for (const field of rideFields) expect(stored, 'the answer has the compared fields').toHaveProperty(field)
      await fillPassenger(form, 2, { phone: changedBernd.phone, pickup: changedBernd.pickup })
      await save(form, 'Änderungen übernehmen')
      return stored
    })

    const changed = await test.step('only this passenger is different', async () => {
      const { form, stored } = await editRide(page)
      await expectPassengers(form, [anna, changedBernd, clara])
      expect(rideOf(stored)).toEqual(rideOf(before))
      expect(passengerOf(stored, 'Anna')).toEqual(passengerOf(before, 'Anna'))
      expect(passengerOf(stored, 'Clara')).toEqual(passengerOf(before, 'Clara'))
      expect(passengerOf(stored, 'Bernd')?.id).toBe(passengerOf(before, 'Bernd')?.id)

      await removePassenger(form, 1)
      await save(form, 'Änderungen übernehmen')
      return stored
    })

    await test.step('after removing the first passenger the other two are unchanged', async () => {
      const { form, stored } = await editRide(page)
      await expectPassengers(form, [changedBernd, clara])
      // The destination of the ride is that of its passengers, and nobody goes to the first one any more.
      expect(rideOf(stored)).toEqual({ ...rideOf(before), zielort: bernd.to })
      expect(passengerOf(stored, 'Bernd')).toEqual(passengerOf(changed, 'Bernd'))
      expect(passengerOf(stored, 'Clara')).toEqual(passengerOf(before, 'Clara'))
    })
  })
})

test.describe('Scenario 6: pickup, appointment and way back', () => {
  test('every time is saved, changed and shown under its own name', { tag: '@F08' }, async ({ page, initiative }) => {
    // Shows the passengers of the only ride of the day.
    const openPassengers = async () => {
      const day = await openRideDay(page)
      const ride = day.getByRole('article')
      await ride.getByRole('button', { name: 'Alle Gäste anzeigen' }).click()
      const passenger = (name: string) => ride.getByRole('listitem').filter({ hasText: name }).filter({ hasText: 'Abholort:' })
      return { day, ride, passenger }
    }

    await signIn(page, initiative.disposition)

    await test.step('the ride is saved without an end', async () => {
      const form = await startNewRide(page)
      await setTime(form, 'Abfahrt', '08:30')
      await addPassengers(form, [
        { ...anna, appointment: '09:30', returnTrip: { from: 'Testpraxis Hintereingang', to: 'Testweg 9, 00000 Testort', pickup: '11:00' } },
        bernd,
      ])
      await save(form, 'Fahrt erstellen')
    })

    await test.step('the day names each time', async () => {
      const { day, ride, passenger } = await openPassengers()
      // The way back has no end: the usual hour counts from its pickup.
      await expect(ride).toContainText('Abfahrt 08:30 Uhr · Ende ca. 12:00 Uhr, geplant')
      await expect(ride.getByText('Mit Rückfahrt')).toBeVisible()
      await expect(passenger('Anna Testgast')).toContainText('Abholung 08:45 Uhr · Termin/Ankunft 09:30 Uhr')
      await expect(passenger('Anna Testgast'))
        .toContainText('Rückfahrt: Testpraxis Hintereingang → Testweg 9, 00000 Testort, Abholung Rückfahrt 11:00 Uhr')
      await expect(passenger('Bernd Testgast')).toContainText('Abholung 09:00 Uhr · Ausstieg 09:30 Uhr')
      await expect(passenger('Bernd Testgast')).not.toContainText('Rückfahrt')
      await day.getByRole('button', { name: 'Dialog schließen' }).click()
    })

    await test.step('all times of the passenger are changed', async () => {
      const { form } = await editRide(page)
      // Still without an end, so that the planner did not have to enter one.
      await expect(form.getByLabel('Endzeit: Stunde')).toHaveValue('')
      await setTime(form, 'Abfahrt', '08:40')
      await fillPassenger(form, 1, {
        pickup: '08:50', appointment: '09:45', returnTrip: { from: 'Testpraxis Haupteingang', pickup: '11:30' },
      })
      await save(form, 'Änderungen übernehmen')
    })

    await test.step('the day shows the new times, the other passenger is unchanged', async () => {
      await page.reload()
      const { ride, passenger } = await openPassengers()
      await expect(ride).toContainText('Abfahrt 08:40 Uhr · Ende ca. 12:30 Uhr, geplant')
      await expect(passenger('Anna Testgast')).toContainText('Abholung 08:50 Uhr · Termin/Ankunft 09:45 Uhr')
      await expect(passenger('Anna Testgast'))
        .toContainText('Rückfahrt: Testpraxis Haupteingang → Testweg 9, 00000 Testort, Abholung Rückfahrt 11:30 Uhr')
      await expect(passenger('Bernd Testgast')).toContainText('Abholung 09:00 Uhr · Ausstieg 09:30 Uhr')
    })
  })
})

test.describe('Scenario 9: seats with several stops', () => {
  test.use({ seats: 2 })

  test('a seat that becomes free is given to the next passenger', { tag: '@F05' }, async ({ page, initiative }) => {
    const tooMany = 'Auf mindestens einem Fahrtabschnitt sind mehr als 2 Fahrgastplätze belegt.'
    const passenger = (name: string, pickup: string, dropOff: string): Passenger =>
      ({ name, from: 'Testweg 1, 00000 Testort', to: 'Testmarkt, 00000 Testort', pickup, dropOff })
    const riders = [
      passenger('Anna Testgast', '09:00', '09:30'),
      passenger('Bernd Testgast', '09:00', '10:00'),
      passenger('Clara Testgast', '09:30', '10:00'),
    ]
    const seats = ['09:00 – 09:30 Uhr2 belegt · 0 frei', '09:30 – 10:00 Uhr2 belegt · 0 frei', '10:00 – 10:30 Uhr0 belegt · 2 frei']

    await signIn(page, initiative.disposition)

    await test.step('three passengers share two seats', async () => {
      const form = await startNewRide(page)
      await setTime(form, 'Abfahrt', '09:00')
      await setTime(form, 'Endzeit', '10:30')
      await addPassengers(form, riders)
      await expect(seatSections(form)).toHaveText(seats)
      await save(form, 'Fahrt erstellen')

      const day = await openRideDay(page)
      await expect(day.getByRole('article')).toContainText('Fahrgäste: 3')
      await expect(seatSections(day)).toHaveText(seats)
      await day.getByRole('button', { name: 'Dialog schließen' }).click()
    })

    await test.step('three at the same time are refused', async () => {
      const { form } = await editRide(page)
      await fillPassenger(form, 3, { pickup: '09:15' })
      await expect(seatSections(form).filter({ hasText: '09:15 – 09:30' })).toContainText('3 belegt · 0 frei · 1 überbucht')
      await expectRefused(form, 'Änderungen übernehmen', tooMany)

      // A companion takes a seat as well.
      await fillPassenger(form, 3, { pickup: '09:30', companion: true })
      await expectRefused(form, 'Änderungen übernehmen', tooMany)
      await closeForm(form)
    })

    await test.step('getting out before getting in is refused', async () => {
      const { form } = await editRide(page)
      await fillPassenger(form, 2, { pickup: '09:40', dropOff: '09:20' })
      await expectRefused(form, 'Änderungen übernehmen', 'Die Ausstiegszeit von Bernd Testgast darf nicht vor der Abholzeit liegen.')
      await closeForm(form)
    })

    await test.step('the saved ride is still the first one', async () => {
      await page.reload()
      const { form } = await editRide(page)
      await expectPassengers(form, riders)
      await expect(seatSections(form)).toHaveText(seats)
    })
  })
})
