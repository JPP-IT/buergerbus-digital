import { API_BASE_URL } from '../config/apiConfig'
import { apiFetch } from './httpClient'
import type {
  CalendarRide,
  CalendarRideDraft,
  PassengerForm,
  PassengerTimeField,
  RideOccupancy,
  RideStatus,
  RideType,
} from '../types/DashboardRide'
import type { FahrerListItem } from '../types/FahrerListItem'
import { getDepartureTime, getPassengerTimestamps, hasPassengerDraftContent } from '../features/dashboard/utils/rideFormUtils'
import { dateOfTimestamp, getExplicitDay, toRideTimestamp } from '../features/dashboard/utils/rideTimes'

type DashboardStateSnapshot = {
  rides: CalendarRide[]
  completedPassengerKeys: string[]
  nextRideId: number
}

export type BackendFahrtDto = {
  id: number
  titel: string
  datum: string
  datumBis: string | null
  fahrttyp: string
  startzeit: string
  endzeit?: string | null
  geplantesEnde?: string | null
  bemerkung?: string | null
  status: string
  angelegtVonUserName?: string | null
  fahrerId?: number | null
  fahrzeugId?: number | null
  teilnehmer?: BackendFahrtTeilnehmerDto[] | null
  belegung?: RideOccupancy | null
  anzahlFahrgaeste: number
  fahrerEingetragen: boolean
  nurUebersicht: boolean
}

type BackendFahrgastDto = {
  id: number
  vorname: string
  nachname: string
  telefonnummer?: string | null
}

type BackendTeilstreckeDto = {
  id: number
  fahrtTeilnehmerId: number
  abholadresse: string
  zieladresse: string
  startzeit?: string | null
  terminzeit?: string | null
  endzeit?: string | null
  // Hinfahrt or Rueckfahrt; missing on servers before F08.
  art?: string | null
  status?: string | null
  fahrgastId?: number | null
  fahrgast?: BackendFahrgastDto | null
}

type BackendFahrtTeilnehmerDto = {
  id: number
  fahrtId: number
  fahrgastId?: number | null
  vorname: string
  nachname: string
  adresse?: string | null
  telefonnummer?: string | null
  istAbgehakt: boolean
  abgehaktAm?: string | null
  istTemporaer: boolean
  alsStammgastGespeichert: boolean
  hatBegleitperson?: boolean
  hilfsmittel?: string | null
  teilstrecken?: BackendTeilstreckeDto[] | null
}

export type BackendFahrtWriteDto = {
  fahrt: {
    titel: string
    datum: string
    datumBis: string | null
    zielort: string
    fahrttyp: string
    // Left out for a ride without departure: the server keeps a draft without it and refuses any other ride.
    startzeit?: string
    endzeit: string | null
    bemerkung: string | null
    status: string
    fahrerId: number | null
    fahrzeugId: number | null
    initiativeId: number | null
  }
  teilnehmer: Array<{
    fahrgastId: number | null
    vorname: string
    nachname: string
    adresse: string | null
    telefonnummer: string | null
    alsStammgastSpeichern: boolean
    hatBegleitperson: boolean
    hilfsmittel: string | null
    abholadresse: string
    zieladresse: string
    startzeit: string | null
    terminzeit: string | null
    endzeit: string | null
    rueckfahrt: {
      abholadresse: string
      zieladresse: string
      startzeit: string | null
      endzeit: string | null
    } | null
    reihenfolge: number | null
    status: string | null
  }>
}

const DASHBOARD_STORAGE_KEY = 'bb.dashboard.state.v1'

function safeText(value?: string | null) {
  return value ?? ''
}

function parseLocalDate(value: string): Date {
  const match = value.match(/^(\d{4})-(\d{2})-(\d{2})/)
  if (!match) return new Date(value)
  return new Date(Number(match[1]), Number(match[2]) - 1, Number(match[3]))
}

function extractHourMinute(value?: string | null) {
  if (!value) return ''
  const match = value.match(/(\d{2}:\d{2})/)
  return match ? match[1] : ''
}

function buildRentalTimeRange(startTime?: string | null, endTime?: string | null) {
  const rentalStart = extractHourMinute(startTime)
  const rentalEnd = extractHourMinute(endTime)

  if (rentalStart && rentalEnd) {
    return `${rentalStart}-${rentalEnd}`
  }

  return rentalStart || rentalEnd
}

function mapBackendTypeToRideType(fahrttyp: string): RideType {
  const normalized = safeText(fahrttyp).trim().toLowerCase()

  if (normalized.includes('theme')) return 'theme'

  if (
    normalized.includes('vermiet') ||
    normalized === 'rental'
  ) {
    return 'rental'
  }

  return 'standard'
}

function mapBackendStatusToRideStatus(
  status: string,
  type: RideType,
  hasDriver: boolean,
): RideStatus {
  const normalized = safeText(status).trim().toLowerCase()

  if (normalized.includes('abgeschlossen') || normalized.includes('completed')) return 'completed'
  if (normalized.includes('gespeichert') || normalized.includes('saved')) return 'saved'

  if (type === 'theme') return hasDriver ? 'theme' : 'open'
  if (normalized.includes('zugewiesen') || normalized.includes('assigned')) return 'assigned'
  if (type === 'rental') return 'rental'

  return 'open'
}

function mapRideStatusToBackendStatus(status: RideStatus): string {
  const mapping: Record<RideStatus, string> = {
    open: 'Offen',
    assigned: 'Zugewiesen',
    completed: 'Abgeschlossen',
    theme: 'Themenfahrt',
    rental: 'Vermietung',
    saved: 'Gespeichert',
  }

  return mapping[status]
}

type ExplicitDayOf = (timestamp: string | null | undefined) => boolean | undefined

// The days of the times that the departure does not imply, see getExplicitDay.
function explicitDaysOf(entries: Array<[PassengerTimeField, string | null | undefined]>, explicitDayOf: ExplicitDayOf) {
  const days: Partial<Record<PassengerTimeField, boolean>> = {}
  for (const [field, timestamp] of entries) {
    const day = explicitDayOf(timestamp)
    if (day !== undefined) days[field] = day
  }
  return Object.keys(days).length > 0 ? days : undefined
}

function mapTeilnehmerToPassengers(
  teilnehmer?: BackendFahrtTeilnehmerDto[] | null,
  explicitDayOf: ExplicitDayOf = () => undefined,
): PassengerForm[] {
  if (!teilnehmer) return []

  return teilnehmer.map((item) => {
    const segments = item.teilstrecken ?? []
    const wayThere = segments.find(segment => (segment.art ?? 'Hinfahrt') === 'Hinfahrt') ?? segments[0]
    const wayBack = segments.find(segment => segment.art === 'Rueckfahrt')
    const fullName = `${safeText(item.vorname)} ${safeText(item.nachname)}`.trim()
    const passenger: PassengerForm = {
      id: item.id,
      sourceGuestId: item.fahrgastId ?? null,
      saveAsGuest: item.alsStammgastGespeichert,
      name: fullName,
      phone: safeText(item.telefonnummer),
      pickupAddress: safeText(wayThere?.abholadresse ?? item.adresse),
      destinationAddress: safeText(wayThere?.zieladresse),
      time: extractHourMinute(wayThere?.startzeit),
      appointmentTime: extractHourMinute(wayThere?.terminzeit) || null,
      endTime: extractHourMinute(wayThere?.endzeit) || null,
      hasReturnTrip: Boolean(wayBack),
      returnPickupAddress: safeText(wayBack?.abholadresse),
      returnDestinationAddress: safeText(wayBack?.zieladresse),
      returnTime: extractHourMinute(wayBack?.startzeit),
      returnEndTime: extractHourMinute(wayBack?.endzeit),
      followingDay: explicitDaysOf([
        ['time', wayThere?.startzeit],
        ['appointmentTime', wayThere?.terminzeit],
        ['endTime', wayThere?.endzeit],
        ['returnTime', wayBack?.startzeit],
        ['returnEndTime', wayBack?.endzeit],
      ], explicitDayOf),
      hatBegleitperson: item.hatBegleitperson ?? false,
      hilfsmittel: item.hilfsmittel ?? null,
      istAbgehakt: item.istAbgehakt,
      abgehaktAm: item.abgehaktAm ?? null,
    }

    // By the whole pickup time, so that 00:10 comes after 23:50 of the day before.
    return { passenger, sortKey: wayThere?.startzeit || '9999' }
  }).sort((left, right) =>
    left.sortKey.localeCompare(right.sortKey)
    || left.passenger.name.localeCompare(right.passenger.name, 'de')
    || left.passenger.id - right.passenger.id,
  ).map(entry => entry.passenger)
}

function toLocalDateString(date: Date) {
  const yyyy = date.getFullYear()
  const mm = String(date.getMonth() + 1).padStart(2, '0')
  const dd = String(date.getDate()).padStart(2, '0')
  return `${yyyy}-${mm}-${dd}`
}

export function mapBackendRideToCalendarRide(dto: BackendFahrtDto, fahrerListe: FahrerListItem[] = []): CalendarRide {
  const type = mapBackendTypeToRideType(dto.fahrttyp)
  const status = mapBackendStatusToRideStatus(dto.status, type, dto.fahrerEingetragen)
  const safeFahrerListe = Array.isArray(fahrerListe) ? fahrerListe : []
  const normalizedEndTime = extractHourMinute(dto.endzeit)
  const startTime = extractHourMinute(dto.startzeit)
  // The server keeps a draft without departure at midnight of its day: such a draft has no departure yet, and
  // its planned end and seats, counted from midnight, mean nothing.
  const departure = status === 'saved' && startTime === '00:00' ? '' : startTime
  const hasDeparture = type === 'rental' || Boolean(departure)
  // Days that the departure does not imply are kept, so that saving the ride unchanged keeps them.
  const rideDate = dateOfTimestamp(dto.datum)
  const departureTime = getDepartureTime({ departureTime: departure, passengers: mapTeilnehmerToPassengers(dto.teilnehmer) })
  const explicitDayOf: ExplicitDayOf = timestamp =>
    type === 'rental' ? undefined : getExplicitDay(rideDate, departureTime, timestamp)

  const fahrer = safeFahrerListe.find(
    (f) => f.fahrerId === dto.fahrerId,
  )

  return {  
    id: dto.id,
    date: parseLocalDate(dto.datum),
    dateBis: dto.datumBis ? parseLocalDate(dto.datumBis) : null,
    type,
    status,
    title: dto.titel,
    time: type === 'rental'
      ? buildRentalTimeRange(dto.startzeit, dto.endzeit)
      : departure,
    endTime: normalizedEndTime || null,
    endOnFollowingDay: explicitDayOf(dto.endzeit) ?? null,
    plannedEnd: hasDeparture ? dto.geplantesEnde ?? null : null,
    driverName: fahrer?.name ?? '',
    createdByName: safeText(dto.angelegtVonUserName),
    fahrerId: dto.fahrerId ?? null,
    fahrzeugId: dto.fahrzeugId ?? null,
    passengers: mapTeilnehmerToPassengers(dto.teilnehmer, explicitDayOf),
    occupancy: dto.nurUebersicht || !hasDeparture ? null : dto.belegung ?? null,
    remarks: dto.bemerkung ?? '',
    passengerCount: dto.anzahlFahrgaeste,
    hasDriver: dto.fahrerEingetragen,
    isOverview: dto.nurUebersicht,
  }
}

export function mapCalendarRideToBackendWriteDto(ride: CalendarRideDraft, initiativeId?: number | null): BackendFahrtWriteDto {
  const rideDate = toLocalDateString(ride.date)
  const writablePassengers = ride.status === 'saved'
    ? ride.passengers.filter(hasPassengerDraftContent)
    : ride.passengers
  const firstPassenger = writablePassengers[0]
  // Abfahrt: as entered, otherwise the first pickup. A time before it may be on the following day.
  const departureTime = getDepartureTime({ departureTime: ride.time, passengers: writablePassengers })
  const rideEnd = toRideTimestamp(rideDate, departureTime, ride.endTime, ride.endOnFollowingDay)
  const rideEndDate = dateOfTimestamp(rideEnd)

  if (ride.type === 'rental') {
    const [timeFrom, timeTo] = (ride.time ?? '').split('-')

    return {
      fahrt: {
        titel: ride.title,

        datum: toLocalDateString(ride.date),

        datumBis: ride.dateBis
          ? toLocalDateString(ride.dateBis)
          : null,

        zielort: '',

        fahrttyp: ride.type,

        startzeit: `${toLocalDateString(ride.date)}T${timeFrom || '00:00'}:00`,

        endzeit: timeTo
          ? `${toLocalDateString(
              ride.dateBis ?? ride.date
            )}T${timeTo}:00`
          : null,

        bemerkung: safeText(ride.remarks).trim() || null,

        status: mapRideStatusToBackendStatus(ride.status),

        fahrerId: ride.fahrerId,
        fahrzeugId: ride.fahrzeugId,

        initiativeId: initiativeId ?? null,
      },

      teilnehmer: [],
    }
  }

  return {
    fahrt: {
      titel: ride.title,
      datum: toLocalDateString(ride.date),
      datumBis: rideEndDate && rideEndDate !== rideDate ? rideEndDate : null,
      zielort: firstPassenger?.destinationAddress || '',
      fahrttyp: ride.type,
      // Never midnight in place of a missing departure: that would block the vehicle from 00:00.
      ...(departureTime ? { startzeit: `${rideDate}T${departureTime}:00` } : {}),
      endzeit: rideEnd,
      bemerkung: safeText(ride.remarks).trim() || null,
      status: mapRideStatusToBackendStatus(ride.status),
      fahrerId: ride.fahrerId,
      fahrzeugId: ride.fahrzeugId,
      initiativeId: initiativeId ?? null,
    },
    teilnehmer: writablePassengers.map((p, index) => {
      const times = getPassengerTimestamps(p, rideDate, departureTime)

      return {
      fahrgastId: p.sourceGuestId ?? null,
      vorname: safeText(p.name).trim().split(/\s+/)[0] ?? '',
      nachname: safeText(p.name).trim().split(/\s+/).slice(1).join(' ') || safeText(p.name).trim(),
      adresse: p.saveAsGuest ? (safeText(p.pickupAddress).trim() || null) : null,
      telefonnummer: safeText(p.phone).trim() ? safeText(p.phone).trim() : null,
      alsStammgastSpeichern: Boolean(p.saveAsGuest),
      hatBegleitperson: Boolean(p.hatBegleitperson),
      hilfsmittel: p.hilfsmittel?.trim() || null,
      abholadresse: safeText(p.pickupAddress),
      zieladresse: safeText(p.destinationAddress),
      startzeit: times.pickup,
      terminzeit: times.appointment,
      endzeit: times.dropOff,
      rueckfahrt: p.hasReturnTrip
        ? {
            abholadresse: safeText(p.returnPickupAddress).trim(),
            zieladresse: safeText(p.returnDestinationAddress).trim(),
            startzeit: times.returnPickup,
            endzeit: times.returnArrival,
          }
        : null,
      reihenfolge: index + 1,
      status: null,
      }
    }),
  }
}

async function tryLoadFromBackend(
  fahrerListe: FahrerListItem[],
  initiativeId?: number | null,
): Promise<CalendarRide[] | null> {
  try {
    const query = initiativeId ? `?initiativeId=${initiativeId}` : ''
    const res = await apiFetch(`${API_BASE_URL}/api/v1/rides${query}`)
    if (!res.ok) return null

    const data: BackendFahrtDto[] = await res.json()

    return data.map((dto) =>
      mapBackendRideToCalendarRide(dto, fahrerListe)
    )
  } catch {
    return null
  }
}

/* =========================
   PUBLIC API (FRONTEND)
========================= */

export async function loadDashboardState(
  fahrerListe: FahrerListItem[],
  initiativeId?: number | null,
): Promise<DashboardStateSnapshot> {
  const backend = await tryLoadFromBackend(fahrerListe, initiativeId)

  if (!backend) return { rides: [], completedPassengerKeys: [], nextRideId: 1 }

  return {
    rides: backend,
    completedPassengerKeys: [],
    nextRideId:
      backend.reduce((m, r) => Math.max(m, r.id), 0) + 1,
  }
}

export async function saveDashboardState(state: DashboardStateSnapshot): Promise<void> {
  void state
}

export function removeLegacyDashboardStorage(): void {
  localStorage.removeItem(DASHBOARD_STORAGE_KEY)
}
