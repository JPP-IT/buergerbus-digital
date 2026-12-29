import assert from 'node:assert/strict'
import { test } from 'node:test'

import type { CalendarRide, PassengerForm } from '../../../types/DashboardRide'
import type { Fahrzeug } from '../../../types/Fahrzeug'
import { buildDayPlan, countDrafts, describeDayPlan, getPrintChoices, getRidesOfDay, withoutPersonalData } from './dayPlan.ts'
import { buildDayTimelineRideLayout } from './rideTimelineLayout.ts'

// F10: the plan of a day says everything about its rides without opening them, on the screen and on paper.
const today = new Date(2027, 2, 10)
const vehicles = [{ id: 3, bezeichnung: 'Testbus', kennzeichen: 'XX-BB 101' }] as Fahrzeug[]

const passenger = (changes: Partial<PassengerForm> = {}): PassengerForm => ({
  id: 21, name: 'Anna Testperson', phone: '', pickupAddress: 'Startweg 1', destinationAddress: 'Zielweg 2', time: '09:10', ...changes,
})

const ride = (id: number, changes: Partial<CalendarRide> = {}): CalendarRide => ({
  id, version: '1.0', date: today, dateBis: null, type: 'standard', status: 'assigned', title: 'Arztfahrt', time: '09:00', endTime: '11:00', endOnFollowingDay: null, plannedEnd: '2027-03-10T11:00:00',
  fahrerId: 7, fahrzeugId: 3, driverName: 'Erika Beispiel', createdByName: '', changedAt: null, changedByName: null, passengers: [], occupancy: null, remarks: '', tour: null, series: null,
  passengerCount: 0, hasDriver: true, isOverview: false, ...changes,
})

const planOf = (changes: Partial<CalendarRide> = {}, day = today) => buildDayPlan([ride(1, changes)], vehicles, [], day)[0]

test('a ride tells time, type, driver, vehicle, tour, seats and remarks', () => {
  const plan = planOf({
    tour: 'Nord', remarks: ' Bitte klingeln. ', passengerCount: 2,
    occupancy: { kapazitaet: 8, maximaleBelegung: 3, abschnitte: [{ startzeit: '2027-03-10T09:00:00', endzeit: '2027-03-10T11:00:00', belegt: 3, frei: 5 }] },
  })
  assert.deepEqual(
    [plan.timeRange, plan.timeNote, plan.title, plan.typeLabel, plan.driver, plan.isWithoutDriver, plan.vehicle, plan.tour, plan.remarks, plan.passengerCount],
    ['09:00 – 11:00 Uhr', '', 'Arztfahrt', 'Standardfahrt', 'Erika Beispiel', false, 'Testbus (XX-BB 101)', 'Nord', 'Bitte klingeln.', 2],
  )
  assert.equal(plan.seats, 'höchstens 3 von 8 Plätzen belegt, mindestens 5 frei')
  assert.match(planOf({ occupancy: { kapazitaet: 2, maximaleBelegung: 3, abschnitte: [{ startzeit: '', endzeit: '', belegt: 3, frei: 0 }] } }).seats, /3 von 2 Plätzen belegt, 1 überbucht/)
})

test('what is missing is said', () => {
  const plan = planOf({ driverName: '', fahrerId: null, hasDriver: false, status: 'open', fahrzeugId: null, time: '', endTime: null, plannedEnd: null })
  assert.deepEqual([plan.driver, plan.isWithoutDriver, plan.vehicle, plan.timeRange, plan.seats], ['noch keiner', true, 'Kein Fahrzeug', 'Ohne Uhrzeit', ''])
  const completed = planOf({ driverName: '', fahrerId: null, hasDriver: false, status: 'completed' })
  assert.deepEqual([completed.driver, completed.isWithoutDriver], ['', false])
  // A vehicle that is not in the list, for example because that could not be loaded, is not a missing one.
  assert.equal(planOf({ fahrzeugId: 99 }).vehicle, 'eingetragen')
  // Of the ride of another driver only that there is one.
  assert.deepEqual([planOf({ driverName: '', fahrerId: null, isOverview: true }).driver, planOf({ driverName: '', fahrerId: null, isOverview: true }).isWithoutDriver], ['eingetragen', false])
})

// The ride keeps the driver, but somebody else has to be found for it.
test('a ride whose driver is not active any more counts as one without a driver', () => {
  const inactive = ride(2, { fahrerId: 8, driverName: '', hasDriver: false, hasInactiveDriver: true, status: 'open' })
  const [plan] = buildDayPlan([inactive], vehicles, [], today)
  assert.deepEqual([plan.driver, plan.isWithoutDriver], ['nicht mehr aktiv', true])
  // What is known of an account is only for planning.
  assert.equal(withoutPersonalData(plan).driver, 'noch keiner')
  assert.deepEqual(outline(getPrintChoices([ride(1), inactive], true)).slice(1), [['driver-7', 'Fahrer: Erika Beispiel', [1]], ['without-driver', 'Ohne Fahrer', [2]]])
})

test('an end that is only planned or lies on the following day is marked', () => {
  assert.equal(planOf({ endTime: null }).timeNote, 'Ende geplant')
  assert.equal(planOf({ time: '23:30', endTime: '00:30' }).timeNote, 'Ende am Folgetag')
  assert.equal(planOf({ time: '23:30', endTime: null, plannedEnd: '2027-03-11T00:30:00' }).timeNote, 'Ende geplant, Ende am Folgetag')
})

test('a passenger has where to get in and out, the way back and what to prepare for', () => {
  const [anna, second] = planOf({
    passengers: [
      passenger({
        appointmentTime: '09:40', endTime: '09:35', hasReturnTrip: true, returnPickupAddress: 'Zielweg 2', returnDestinationAddress: 'Startweg 1', returnTime: '10:30', returnEndTime: '10:50',
        hilfsmittel: 'Rollator', hatBegleitperson: true, phone: ' 0170 1 ', handynummer: '0151 2', hinweise: ' Klingel defekt ', istAbgehakt: true,
      }),
      passenger({ id: 22, name: ' ', time: '', destinationAddress: '' }),
    ],
  }).passengers
  assert.deepEqual(anna, {
    id: 21, name: 'Anna Testperson', isDone: true, notes: 'Klingel defekt',
    pickup: { address: 'Startweg 1', time: '09:10 Uhr' },
    destination: { address: 'Zielweg 2', time: 'Termin/Ankunft 09:40 Uhr · Ausstieg 09:35 Uhr' },
    returnTrip: { from: 'Zielweg 2', to: 'Startweg 1', time: 'Abholung 10:30 Uhr · Ankunft 10:50 Uhr' },
    phones: [{ label: 'Telefon', number: '0170 1' }, { label: 'Handy', number: '0151 2' }],
    needs: ['Rollator', 'Mit Begleitperson'],
  })
  assert.deepEqual([second.name, second.pickup.time, second.destination, second.returnTrip, second.needs], ['Fahrgast 2', '', { address: '', time: '' }, null, []])
})

test('the passengers keep the order of the ride', () => {
  const { passengers } = planOf({ passengers: [passenger({ id: 3, name: 'Zoe', time: '10:00' }), passenger({ id: 1, name: 'Ada', time: '09:00' }), passenger({ id: 2, name: 'Emil', time: '09:30' })] })
  assert.deepEqual(passengers.map(item => item.name), ['Zoe', 'Ada', 'Emil'])
})

const rental = ride(5, { type: 'rental', status: 'rental', title: 'Testverein', time: '08:00-18:00', endTime: '18:00', dateBis: new Date(2027, 2, 12), fahrerId: null, driverName: '', hasDriver: false, passengerCount: 0 })

test('a rental over several days is in the plan of each of them, with its part of the day', () => {
  const on = (day: number) => getRidesOfDay([ride(1), rental], new Date(2027, 2, day)).map(item => item.id)
  assert.deepEqual([on(9), on(10), on(11), on(12), on(13)], [[], [5, 1], [5], [5], []])

  const [plan] = buildDayPlan([rental], vehicles, [], new Date(2027, 2, 12))
  assert.deepEqual([plan.timeRange, plan.timeNote, plan.driver, plan.isWithoutDriver], ['00:00 – 18:00 Uhr', '10.03.2027, 08:00 Uhr bis 12.03.2027, 18:00 Uhr', '', false])
})

test('a rental until midnight is not in the plan of the day that starts then', () => {
  const untilMidnight = { ...rental, time: '18:00-00:00', endTime: '00:00' }
  const on = (item: CalendarRide, day: number) => getRidesOfDay([item], new Date(2027, 2, day)).length
  assert.deepEqual([9, 10, 11, 12].map(day => on(untilMidnight, day)), [0, 1, 1, 0])
  assert.equal(buildDayPlan([untilMidnight], vehicles, [], new Date(2027, 2, 11))[0].timeRange, '00:00 – 24:00 Uhr')
  // A rental without an end keeps its last day, and so does one the server would not accept.
  assert.deepEqual([on({ ...rental, time: '18:00', endTime: null }, 12), on({ ...untilMidnight, dateBis: rental.date }, 10)], [1, 1])
})

test('the plan is summed up', () => {
  assert.equal(describeDayPlan(buildDayPlan([ride(1, { passengerCount: 1 })], vehicles, [], today)), '1 Fahrt · 1 Fahrgast')
  assert.equal(describeDayPlan(buildDayPlan([ride(1, { passengerCount: 1 }), ride(2, { passengerCount: 4 }), rental], vehicles, [], today)), '3 Fahrten · 5 Fahrgäste')
})

const outline = (choices: ReturnType<typeof getPrintChoices>) => choices.map(({ value, label, rides }) => [value, label, rides.map(item => item.id)])

test('a ride says that its vehicle is blocked, also without personal data, but never why', () => {
  const blocks = [{ id: 1, fahrzeugId: 3, von: '2027-03-10T10:00:00', bis: '2027-03-11T00:00:00', grund: 'Werkstatt' }]
  const day = [ride(1), ride(2, { time: '08:00', plannedEnd: '2027-03-10T10:00:00' }), ride(3, { status: 'completed' }), ride(4, { fahrzeugId: 5 }), ride(5, { isOverview: true })]
  const plan = buildDayPlan(day, vehicles, blocks, today)
  assert.deepEqual(plan.map(item => item.isVehicleBlocked), [true, false, false, false, true])
  assert.deepEqual(plan.map(withoutPersonalData).map(item => item.isVehicleBlocked), [true, false, false, false, true])
  assert.ok(!JSON.stringify(plan).includes('Werkstatt'))
})

test('the disposition prints the whole day, the rides of one driver or those without a driver, never a draft', () => {
  const day = [
    ride(1), ride(2, { fahrerId: 8, driverName: 'Anton Muster' }), ride(3), ride(4, { status: 'saved' }), rental,
    ride(6, { fahrerId: null, driverName: '', hasDriver: false, status: 'open' }),
  ]
  assert.deepEqual(outline(getPrintChoices(day, true)), [
    ['all', 'Alle Fahrten', [1, 2, 3, 5, 6]],
    ['driver-8', 'Fahrer: Anton Muster', [2]],
    ['driver-7', 'Fahrer: Erika Beispiel', [1, 3]],
    ['without-driver', 'Ohne Fahrer', [6]],
  ])
  assert.equal(countDrafts(day), 1)
  assert.deepEqual(outline(getPrintChoices([], true)), [['all', 'Alle Fahrten', []]])
})

test('two drivers of the same name are told apart by when they start', () => {
  const day = [ride(1, { time: '06:30' }), ride(2, { fahrerId: 8, time: '12:15' }), ride(3, { time: '14:00' }), ride(4, { fahrerId: 9, driverName: 'Anton Muster' })]
  assert.deepEqual(getPrintChoices(day, true).slice(1).map(({ label, rides }) => [label, rides.length]), [
    ['Fahrer: Anton Muster', 1], ['Fahrer: Erika Beispiel, ab 06:30 Uhr', 2], ['Fahrer: Erika Beispiel, ab 12:15 Uhr', 1],
  ])
})

test('a driver prints the own rides, and all of them only when asked to', () => {
  const others = ride(2, { isOverview: true, fahrerId: null, driverName: '' })
  assert.deepEqual(outline(getPrintChoices([ride(1), others], false)), [['own', 'Meine Fahrten', [1]], ['all', 'Alle Fahrten', [1, 2]]])
  assert.deepEqual(outline(getPrintChoices([others], false)), [['all', 'Alle Fahrten', [2]]])
})

test('without personal data nobody is named', () => {
  const day = [
    ride(1, { title: 'Arztfahrt Testperson', remarks: 'Bei Testperson klingeln', passengers: [passenger({ phone: '0170 1' })], passengerCount: 1, tour: 'Nord' }),
    ride(2, { type: 'theme', status: 'open', title: 'Weihnachtsmarkt', hasDriver: false, driverName: '', fahrerId: null }),
    { ...rental, title: 'Verein Testperson' },
  ]
  const plan = buildDayPlan(day, vehicles, [], today).map(withoutPersonalData)
  assert.doesNotMatch(JSON.stringify(plan), /Testperson|Beispiel|0170|Startweg|Zielweg/)
  assert.deepEqual(plan.map(item => [item.title, item.driver, item.passengerCount, item.tour]), [
    ['Standardfahrt', 'eingetragen', 1, 'Nord'], ['Weihnachtsmarkt', 'noch keiner', 0, ''], ['Vermietung', '', 0, ''],
  ])
})

test('short rides one after the other do not cover each other in the timeline', () => {
  const columns = (entries: Array<[number, number]>) =>
    buildDayTimelineRideLayout(entries.map(([startMinutes, endMinutes], index) => ({ ride: ride(index), startMinutes, endMinutes })), 55)
      .map(({ column, columnCount }) => [column, columnCount])
  assert.deepEqual(columns([[720, 750], [750, 780]]), [[0, 2], [1, 2]])
  assert.deepEqual(columns([[720, 780], [780, 840]]), [[0, 1], [0, 1]])
})
