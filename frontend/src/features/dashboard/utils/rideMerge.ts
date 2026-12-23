import type { PassengerForm, PassengerTimeField } from '../../../types/DashboardRide'
import type { Fahrzeug } from '../../../types/Fahrzeug'
import type { FollowingDayTarget, RentalFormState, RideFormState, RideFormType } from '../types/rideFormTypes'
import { splitName } from './rideEditing.ts'
import {
  applyThemeDestinationToPassengers,
  chooseFollowingDay,
  createEmptyPassenger,
  getDepartureTime,
  getEarliestPickupTime,
  hasPassengerDraftContent,
  isPassengerTimeOnFollowingDay,
  isRideEndOnFollowingDay,
} from './rideFormUtils.ts'
import { formatGermanDate } from './rideSeries.ts'

// Somebody else saved the ride while it was open in the form (F13). The own changes are then applied to the
// current ride, as if they had been made there. That takes three states of the form: as it was opened (base),
// as it is now (own), and as it would open for the ride of now (current).

export type RideMerge<T> = {
  form: T
  // Saving would still change something.
  hasOwnChanges: boolean
  // What was changed here and by somebody else, with what the ride has: "Telefon (Anna Test): 0123". The form has
  // the own value.
  changedByBoth: string[]
  // Passengers changed here whom somebody else has removed or replaced.
  removedPassengers: string[]
  // New passengers of the form with the name of somebody who was added by somebody else.
  addedTwice: string[]
  // Changed here, but already the same in the ride.
  alreadyThere: string[]
}

export type NamedVehicle = Pick<Fahrzeug, 'id' | 'kennzeichen' | 'bezeichnung'>

type Field<T> = {
  label: string
  // Everything that belongs to the field, so that it is never taken over in part.
  keys: Array<keyof T>
  // What counts when two states are compared, as the server would store it.
  value: (form: T) => unknown
  // The value for people. Empty means that there is none.
  text: (form: T) => string
}

const plain = (value: unknown) => typeof value === 'string' ? value.trim() : value || ''

function field<T>(
  label: string,
  keys: Array<keyof T>,
  value: Field<T>['value'] = form => keys.map(key => plain(form[key])),
  text: Field<T>['text'] = form => String(plain(form[keys[0]])),
): Field<T> {
  return { label, keys, value, text }
}

const isSame = <T>({ value }: Field<T>, left: T, right: T) => JSON.stringify(value(left)) === JSON.stringify(value(right))

/**
 * The current state with every field that was changed here and is not already the same there. Where a field counts
 * as a whole with others (isOwn), it is taken over although it was not changed itself.
 */
function mergeFields<T>(fields: Field<T>[], base: T, own: T, current: T, isOwn: (item: Field<T>) => boolean = () => false) {
  const isChanged = (item: Field<T>) => !isSame(item, own, base)
  const taken = fields.filter(item => (isOwn(item) || isChanged(item)) && !isSame(item, own, current))
  const keys = taken.flatMap(item => item.keys)
  const form = { ...current }
  for (const key of keys) form[key] = own[key]

  return {
    form,
    keys,
    changedByBoth: taken.filter(item => !isOwn(item) && !isSame(item, current, base)).map((item): Both => [item.label, item.text(current)]),
    alreadyThere: fields.filter(item => isChanged(item) && isSame(item, own, current)).map(item => item.label),
  }
}

// The name of a field, and what the ride has there.
type Both = [label: string, saved: string]
const describe = ([label, saved]: Both) => `${label}: ${saved || 'leer'}`

const timeText = (time: string | null | undefined, onFollowingDay?: boolean | null) =>
  time ? `${time} Uhr${onFollowingDay ? ' am Folgetag' : ''}` : ''

const vehicleField = <T>(key: keyof T, vehicles: NamedVehicle[]) => field<T>('Fahrzeug', [key], undefined, form => {
  if (form[key] == null) return ''
  const vehicle = vehicles.find(({ id }) => id === form[key])
  return vehicle ? `${vehicle.kennzeichen} – ${vehicle.bezeichnung}` : 'anderes Fahrzeug'
})

const rideFields = (base: RideFormState, vehicles: NamedVehicle[]): Field<RideFormState>[] => [
  field('Datum', ['date'], undefined, ({ date }) => date && formatGermanDate(date)),
  field('Thema / Titel', ['themeTitle'], ({ themeTitle }) => themeTitle.trim() || 'Themenfahrt'),
  field('Zieladresse', ['themeDestination']),
  vehicleField('fahrzeugId', vehicles),
  field('Fahrzeugtour', ['tour']),
  field('Fahrer', ['fahrerId', 'driverName'], ({ fahrerId, driverName }) => fahrerId ?? driverName.trim(), ({ driverName }) => driverName.trim()),
  // Entered as the first pickup it means the same as an empty field, see toRideForm.
  field('Abfahrt', ['departureTime'], ({ departureTime, passengers }) =>
    departureTime !== base.departureTime && departureTime === getEarliestPickupTime(passengers) ? '' : departureTime, form => timeText(getDepartureTime(form))),
  field('Endzeit', ['endTime'], ({ endTime, endOnFollowingDay }) => endTime ? [endTime, endOnFollowingDay] : '', form => timeText(form.endTime, isRideEndOnFollowingDay(form))),
  field('Bemerkungen', ['remarks']),
]

const rentalFields = (vehicles: NamedVehicle[]): Field<RentalFormState>[] => [
  field('Name', ['name'], ({ name }) => name.trim() || 'Vermietung'),
  vehicleField('vehicleId', vehicles),
  // Together, or the start of one side could lie after the end of the other.
  field('Zeitraum', ['dateFrom', 'dateTo'], undefined, ({ dateFrom, dateTo }) => `${formatGermanDate(dateFrom)} bis ${formatGermanDate(dateTo)}`),
  field('Uhrzeit von', ['timeFrom'], ({ timeFrom }) => timeFrom || '00:00', ({ timeFrom }) => timeText(timeFrom)),
  field('Uhrzeit bis', ['timeTo'], undefined, ({ timeTo }) => timeText(timeTo)),
  field('Bemerkungen', ['remarks']),
]

export function mergeRentalForms(
  base: RentalFormState,
  own: RentalFormState,
  current: RentalFormState,
  vehicles: NamedVehicle[] = [],
): RideMerge<RentalFormState> {
  const { form, keys, changedByBoth, alreadyThere } = mergeFields(rentalFields(vehicles), base, own, current)
  return { form, hasOwnChanges: keys.length > 0, changedByBoth: changedByBoth.map(describe), removedPassengers: [], addedTwice: [], alreadyThere }
}

const timeField = (label: string, key: PassengerTimeField): Field<PassengerForm> => field(
  label,
  [key],
  passenger => passenger[key] ? [passenger[key], passenger.followingDay?.[key] ?? null] : '',
  passenger => timeText(passenger[key], passenger.followingDay?.[key]),
)

// The form has one field for the name, the server first and last name: "Cora" comes back as "Cora Cora".
const fullName = (passenger: PassengerForm) => {
  const { vorname, nachname } = splitName(passenger)
  return `${vorname} ${nachname}`.trim()
}

/** The name the server gives a passenger whose data has been deleted. */
const deletedPassenger = 'Gelöschter Fahrgast'

/** Whether another person has taken the place of a passenger, as on the server: a corrected first or last name is the same person. */
function isSomebodyElse(earlier: PassengerForm, now: PassengerForm) {
  const [was, is] = [earlier, now].map(passenger => {
    const { vorname, nachname } = splitName(passenger)
    return { vorname: vorname.toLowerCase(), nachname: nachname.toLowerCase() }
  })
  if (earlier.sourceGuestId == null && !was.vorname && !was.nachname) return false
  if (earlier.sourceGuestId != null && now.sourceGuestId != null) return earlier.sourceGuestId !== now.sourceGuestId
  if (now.sourceGuestId != null) return was.vorname !== is.vorname || was.nachname !== is.nachname
  return was.vorname !== is.vorname && was.nachname !== is.nachname && !(was.vorname === is.nachname && was.nachname === is.vorname)
}

const destinationField = field<PassengerForm>('Ziel', ['destinationAddress'])
const passengerFields: Field<PassengerForm>[] = [
  field('Name', ['name', 'sourceGuestId'], passenger => [fullName(passenger), passenger.sourceGuestId ?? null]),
  field('Als Stammgast speichern', ['saveAsGuest']),
  field('Telefon', ['phone']),
  field('Festnetznummer', ['festnetznummer']),
  field('Handynummer', ['handynummer']),
  field('Abholort', ['pickupAddress']),
  destinationField,
  field('Hinweise', ['hinweise']),
  timeField('Abholung', 'time'),
  timeField('Termin/Ankunft', 'appointmentTime'),
  timeField('Ausstieg', 'endTime'),
  field('Begleitperson', ['hatBegleitperson'], undefined, ({ hatBegleitperson }) => hatBegleitperson ? 'ja' : 'nein'),
  field('Hilfsmittel', ['hilfsmittel']),
]
const returnFields: Field<PassengerForm>[] = [
  field('Abholort Rückfahrt', ['returnPickupAddress']),
  field('Ziel Rückfahrt', ['returnDestinationAddress']),
  timeField('Abholung Rückfahrt', 'returnTime'),
  timeField('Ankunft Rückfahrt', 'returnEndTime'),
]
const returnKeys = returnFields.flatMap(item => item.keys)
const timeKeys: PassengerTimeField[] = ['time', 'appointmentTime', 'endTime', 'returnTime', 'returnEndTime']
const isTimeKey = (key: keyof PassengerForm): key is PassengerTimeField => (timeKeys as string[]).includes(key)

// What is typed for a way back that is not chosen stays in the row, but means nothing.
const withoutUnusedReturnTrip = (passenger: PassengerForm): PassengerForm => passenger.hasReturnTrip
  ? passenger
  : { ...passenger, hasReturnTrip: false, returnPickupAddress: '', returnDestinationAddress: '', returnTime: '', returnEndTime: '' }

const hasOtherReturnTrip = (left: PassengerForm, right: PassengerForm) =>
  left.hasReturnTrip !== right.hasReturnTrip || returnFields.some(item => !isSame(item, left, right))

const describeReturnTrip = ({ hasReturnTrip, returnTime, returnPickupAddress, returnDestinationAddress }: PassengerForm) => hasReturnTrip
  ? [timeText(returnTime), returnPickupAddress && `von ${returnPickupAddress}`, returnDestinationAddress && `nach ${returnDestinationAddress}`].filter(Boolean).join(' ') || 'ja'
  : 'nein'

function mergeReturnTrip(base: PassengerForm, own: PassengerForm, current: PassengerForm, isOwn?: (item: Field<PassengerForm>) => boolean) {
  if (own.hasReturnTrip === current.hasReturnTrip) return mergeFields(returnFields, base, own, current, isOwn)
  if (!isOwn && !hasOtherReturnTrip(own, base)) return { form: current, keys: [], changedByBoth: [], alreadyThere: [] }

  // Only one of the two has a way back: the own choice counts as a whole.
  const form = { ...current, hasReturnTrip: own.hasReturnTrip }
  for (const key of returnKeys) Object.assign(form, { [key]: own[key] })
  const saved: Both = ['Rückfahrt', describeReturnTrip(current)]
  return { form, keys: returnKeys, changedByBoth: !isOwn && hasOtherReturnTrip(current, base) ? [saved] : [], alreadyThere: [] }
}

function mergePassenger(
  fields: Field<PassengerForm>[],
  states: [base: PassengerForm, own: PassengerForm, current: PassengerForm],
  isReplaced: boolean,
) {
  const [base, typed, current] = states.map(withoutUnusedReturnTrip)
  // Saved as a regular passenger meanwhile: the same person must not be saved as another one.
  const own = typed.sourceGuestId == null && fullName(typed) === fullName(current)
    ? { ...typed, sourceGuestId: current.sourceGuestId }
    : typed
  // Everything about the person who was put in this row here, or the phone number of one would end up with the
  // other. The times belong to the ride.
  const isOwn = isReplaced ? (item: Field<PassengerForm>) => !item.keys.some(isTimeKey) : undefined
  const wayThere = mergeFields(fields, base, own, current, isOwn)
  const wayBack = mergeReturnTrip(base, own, wayThere.form, isOwn)
  const form = wayBack.form
  if (form.sourceGuestId != null) form.saveAsGuest = false
  const keys = [...wayThere.keys, ...wayBack.keys]

  return {
    form,
    isTaken: keys.some(key => key !== 'saveAsGuest' || form.saveAsGuest),
    changedByBoth: [...wayThere.changedByBoth, ...wayBack.changedByBoth],
    alreadyThere: [...wayThere.alreadyThere, ...wayBack.alreadyThere],
    // They keep their day. The others are on the day the ride has them on by now.
    ownTimes: keys.filter(isTimeKey),
  }
}

const nameOf = (passenger: PassengerForm) => passenger.name.trim() || 'Fahrgast ohne Namen'

/** Applies the own changes in the form of a standard or theme ride to the current state of the ride. */
export function mergeRideForms(
  base: RideFormState,
  own: RideFormState,
  current: RideFormState,
  type: RideFormType,
  vehicles: NamedVehicle[] = [],
): RideMerge<RideFormState> {
  const ride = mergeFields(rideFields(base, vehicles), base, own, current)
  // In a theme ride the destination belongs to the ride and is in every row.
  const fields = type === 'theme' ? passengerFields.filter(item => item !== destinationField) : passengerFields
  const isChanged = (left: PassengerForm, right: PassengerForm, compared = fields) =>
    compared.some(item => !isSame(item, left, right)) || hasOtherReturnTrip(withoutUnusedReturnTrip(left), withoutUnusedReturnTrip(right))
  const withId = (form: RideFormState, id: number) => form.passengers.find(passenger => passenger.stored?.id === id)

  // Whether a new row is somebody who is in the ride by now: saved here, without the answer arriving. Two regular
  // passengers are two people, and without a name everything has to be the same.
  const isSamePerson = (left: PassengerForm, right: PassengerForm) =>
    fullName(left) === fullName(right)
    && (fullName(left) !== '' || !isChanged(left, right))
    && !(left.sourceGuestId != null && right.sourceGuestId != null && left.sourceGuestId !== right.sourceGuestId)
    && plain(left.pickupAddress) === plain(right.pickupAddress)
    && left.time === right.time

  // Somebody else has given the place of a passenger to another person than the form has there, or removed it.
  // What was entered for somebody whose data has been deleted must not come back.
  const isGone = (before: PassengerForm, row: PassengerForm | undefined, mine?: PassengerForm) =>
    !row || (isSomebodyElse(before, row) && !(mine && !isSomebodyElse(mine, row)))
    || Boolean(mine && !isSomebodyElse(before, mine) && fullName(row) === deletedPassenger && fullName(before) !== deletedPassenger)
  // Whom the form has in that place instead is then a new passenger of the ride, as somebody in a new row.
  const isNewRow = (mine: PassengerForm) => {
    if (!mine.stored) return true

    const before = withId(base, mine.stored.id)
    return !before || (isSomebodyElse(before, mine) && isGone(before, withId(current, mine.stored.id), mine))
  }

  const passengers: PassengerForm[] = []
  // Where a row of the merged form was in the own one.
  const ownIndex = new Map<number, number>()
  const changedByBoth = [...ride.changedByBoth]
  const removedPassengers: string[] = []
  const alreadyThere = [...ride.alreadyThere]
  let hasOwnChanges = ride.keys.length > 0
  // Times entered here stay on the day they had in the own form, also with another departure.
  const ownTimes: Array<{ target: FollowingDayTarget; time: string; onFollowingDay: boolean; isChosen: boolean }> = []
  const keepDays = (id: number, passenger: PassengerForm, times: PassengerTimeField[]) => {
    for (const key of times) {
      ownTimes.push({
        target: { passengerId: id, field: key },
        time: passenger[key] ?? '',
        onFollowingDay: isPassengerTimeOnFollowingDay(passenger, key, getDepartureTime(own)),
        isChosen: passenger.followingDay?.[key] !== undefined,
      })
    }
  }

  let newRows = own.passengers.filter(isNewRow)
  const keptRow = (id: number) => own.passengers.find(passenger => passenger.stored?.id === id && !newRows.includes(passenger))

  for (const before of base.passengers) {
    if (!before.stored) continue

    const mine = keptRow(before.stored.id)
    if (!isGone(before, withId(current, before.stored.id), mine)) continue
    if (!mine) alreadyThere.push(`Fahrgast ${nameOf(before)} entfernt`)
    else if (isChanged(mine, before)) removedPassengers.push(nameOf(before))
  }

  for (const row of current.passengers) {
    if (!row.stored) continue

    const before = withId(base, row.stored.id)
    const mine = before ? keptRow(row.stored.id) : newRows.find(passenger => isSamePerson(passenger, row))
    if (before && isGone(before, row, mine)) {
      passengers.push(row)
      // Another person has that place now, it has not become a new one.
      if (mine) ownIndex.set(row.id, own.passengers.indexOf(mine))
      continue
    }

    const isReplaced = Boolean(before && mine && isSomebodyElse(before, mine) && isSomebodyElse(row, mine))
    if (before && (!mine || isReplaced)) {
      hasOwnChanges = true
      // A check mark would be lost with the passenger.
      const isChecked = row.istAbgehakt && !before.istAbgehakt
      const isOther = isChanged(row, before, isReplaced ? fields.filter(item => !item.keys.some(isTimeKey)) : fields)
      if (isChecked || isOther) changedByBoth.push([`Fahrgast ${nameOf(before)}`, isChecked ? 'inzwischen abgehakt' : 'inzwischen geändert'])
    }
    if (!mine) {
      if (!before) passengers.push(row)
      continue
    }

    newRows = newRows.filter(passenger => passenger !== mine)
    const merged = mergePassenger(fields, [before ?? createEmptyPassenger(mine.id), mine, row], isReplaced)
    const labelled = (label: string) => `${label} (${nameOf(merged.form)})`
    passengers.push(merged.form)
    ownIndex.set(merged.form.id, own.passengers.indexOf(mine))
    hasOwnChanges ||= merged.isTaken
    changedByBoth.push(...merged.changedByBoth.map(([label, saved]): Both => [labelled(label), saved]))
    alreadyThere.push(...before ? merged.alreadyThere.map(labelled) : [`Fahrgast ${nameOf(row)}`])
    keepDays(row.id, mine, merged.ownTimes)
  }

  // The empty row a ride without passengers opens with is nobody, once there is somebody else.
  const isUntouchedRow = (passenger: PassengerForm) =>
    !hasPassengerDraftContent(passenger, type) && base.passengers.some(row => !row.stored && row.id === passenger.id)
  const addedHere = newRows.filter(passenger => !isUntouchedRow(passenger))
  hasOwnChanges ||= addedHere.length > 0
  const addedThere = current.passengers.filter(row => {
    const before = row.stored && withId(base, row.stored.id)
    return row.stored && (!before || isSomebodyElse(before, row))
  })
  const isNamesake = (left: PassengerForm, right: PassengerForm) =>
    fullName(left) !== '' && fullName(left) === fullName(right)
    && (left.sourceGuestId == null || right.sourceGuestId == null || left.sourceGuestId === right.sourceGuestId)
  // Local ids of new rows: above every id of the ride, so that no two rows have the same.
  let lastId = Math.max(0, ...[...own.passengers, ...current.passengers].map(passenger => passenger.id))
  for (const passenger of passengers.length + addedHere.length > 0 ? addedHere : newRows) {
    lastId += 1
    ownIndex.set(lastId, own.passengers.indexOf(passenger))
    passengers.push({
      ...passenger,
      id: lastId,
      stored: undefined,
      istAbgehakt: false,
      abgehaktAm: null,
      ...(type === 'theme' ? { destinationAddress: current.themeDestination } : {}),
    })
    keepDays(lastId, passenger, timeKeys)
  }

  // Moved here: the own order counts as a whole (F07). Whoever is only in the current ride comes last, as it was not seen here.
  const storedIds = (rows: PassengerForm[]) => rows.flatMap(row => row.stored?.id ?? [])
  const ownPlace = (row: PassengerForm) => ownIndex.get(row.id) ?? own.passengers.length
  const isMovedHere = own.passengerOrder === 'changed'
  const inOwnOrder = isMovedHere ? passengers.toSorted((left, right) => ownPlace(left) - ownPlace(right)) : passengers
  const isOwnOrder = isMovedHere && (current.passengerOrder !== 'fixed' || inOwnOrder.some((row, index) => row !== passengers[index]))
  if (isOwnOrder) {
    hasOwnChanges = true
    const common = storedIds(current.passengers).filter(id => withId(base, id))
    const before = storedIds(base.passengers).filter(id => common.includes(id))
    const isMovedThere = common.some((id, index) => id !== before[index])
      // Somebody new who is not last was put there.
      || (current.passengerOrder === 'fixed' && storedIds(current.passengers).some((id, index) => index < common.length && !common.includes(id)))
    if (isMovedThere) changedByBoth.push(['Reihenfolge der Fahrgäste', current.passengers.map(nameOf).join(', ')])
  } else if (isMovedHere) {
    alreadyThere.push('Reihenfolge der Fahrgäste')
  }

  if (ride.keys.includes('endTime')) {
    ownTimes.push({ target: 'rideEnd', time: own.endTime, onFollowingDay: isRideEndOnFollowingDay(own), isChosen: own.endOnFollowingDay !== null })
  }

  return {
    form: ownTimes.reduce((form, { target, time, onFollowingDay, isChosen }) => chooseFollowingDay(
      form,
      target,
      // After midnight only because the ride went past it. Once the ride departs after midnight too, both are on the same day.
      onFollowingDay && (isChosen || time < getDepartureTime(form)),
    ), {
      ...ride.form,
      passengers: ride.keys.includes('themeDestination')
        ? applyThemeDestinationToPassengers(inOwnOrder, own.themeDestination)
        : inOwnOrder,
      passengerOrder: isOwnOrder ? 'changed' : current.passengerOrder,
      // What a change of a series covers is a choice of the planner, not a part of the ride.
      series: own.series,
      seriesScope: own.seriesScope,
      includeChangedDates: own.includeChangedDates,
    }),
    hasOwnChanges,
    changedByBoth: changedByBoth.map(describe),
    removedPassengers,
    addedTwice: [...new Set(addedHere.filter(passenger => addedThere.some(row => isNamesake(passenger, row))).map(nameOf))],
    alreadyThere,
  }
}
