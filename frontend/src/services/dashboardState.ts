import { API_BASE_URL } from '../config/apiConfig'
import { apiFetch } from './httpClient'
import type { CalendarRide, CalendarRideDraft, PassengerForm, RideOccupancy, RideStatus, RideType } from '../types/DashboardRide'
import type { FahrerListItem } from '../types/FahrerListItem'
import { getNextDayLimit, getRideStart, toPassengerWriteDto } from '../features/dashboard/utils/rideEditing'
import { hasPassengerDraftContent } from '../features/dashboard/utils/rideFormUtils'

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
  zielort: string
  fahrttyp: string
  startzeit: string
  endzeit?: string | null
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
  endzeit?: string | null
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
    startzeit: string
    endzeit: string | null
    bemerkung: string | null
    status: string
    fahrerId: number | null
    fahrzeugId: number | null
    initiativeId: number | null
  }
  teilnehmer: Array<ReturnType<typeof toPassengerWriteDto>>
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

function mapTeilnehmerToPassengers(rideDate: string, teilnehmer?: BackendFahrtTeilnehmerDto[] | null): PassengerForm[] {
  if (!teilnehmer) return []

  return teilnehmer.map((item) => {
    const segments = item.teilstrecken ?? []
    const firstSegment = segments[0]
    const lastSegment = segments.at(-1)
    const fullName = `${safeText(item.vorname)} ${safeText(item.nachname)}`.trim()
    const time = extractHourMinute(firstSegment?.startzeit)
    const endTime = extractHourMinute(lastSegment?.endzeit) || null
    const endsOnRideEndDate = Boolean(lastSegment?.endzeit && lastSegment.endzeit.slice(0, 10) !== rideDate.slice(0, 10))

    return {
      id: item.id,
      sourceGuestId: item.fahrgastId ?? null,
      saveAsGuest: false,
      name: fullName,
      phone: safeText(item.telefonnummer),
      pickupAddress: safeText(firstSegment?.abholadresse ?? item.adresse),
      destinationAddress: safeText(firstSegment?.zieladresse),
      time,
      endTime,
      endsOnRideEndDate,
      hatBegleitperson: item.hatBegleitperson ?? false,
      hilfsmittel: item.hilfsmittel ?? null,
      istAbgehakt: item.istAbgehakt,
      abgehaktAm: item.abgehaktAm ?? null,
      stored: {
        id: item.id,
        fahrgastId: item.fahrgastId ?? null,
        vorname: safeText(item.vorname),
        nachname: safeText(item.nachname),
        name: fullName,
        time,
        endTime,
        endsOnRideEndDate,
        startzeit: firstSegment?.startzeit ?? null,
        endzeit: firstSegment?.endzeit ?? null,
      },
    }
  }).sort((left, right) => {
    // With the day, because a pickup after midnight comes last.
    const leftStart = left.stored.startzeit ?? '9999'
    const rightStart = right.stored.startzeit ?? '9999'
    return leftStart.localeCompare(rightStart) || left.name.localeCompare(right.name, 'de') || left.id - right.id
  })
}

function toLocalDateString(date: Date) {
  const yyyy = date.getFullYear()
  const mm = String(date.getMonth() + 1).padStart(2, '0')
  const dd = String(date.getDate()).padStart(2, '0')
  return `${yyyy}-${mm}-${dd}`
}

export function mapBackendRideToCalendarRide(dto: BackendFahrtDto, fahrerListe: FahrerListItem[] = []): CalendarRide {
  const type = mapBackendTypeToRideType(dto.fahrttyp)
  const safeFahrerListe = Array.isArray(fahrerListe) ? fahrerListe : []
  const normalizedEndTime = extractHourMinute(dto.endzeit)

  const fahrer = safeFahrerListe.find(
    (f) => f.fahrerId === dto.fahrerId,
  )

  return {  
    id: dto.id,
    date: parseLocalDate(dto.datum),
    dateBis: dto.datumBis ? parseLocalDate(dto.datumBis) : null,
    type,
    status: mapBackendStatusToRideStatus(dto.status, type, dto.fahrerEingetragen),
    title: dto.titel,
    time: type === 'rental'
      ? buildRentalTimeRange(dto.startzeit, dto.endzeit)
      : extractHourMinute(dto.startzeit),
    endTime: normalizedEndTime || null,
    driverName: fahrer?.name ?? '',
    createdByName: safeText(dto.angelegtVonUserName),
    fahrerId: dto.fahrerId ?? null,
    fahrzeugId: dto.fahrzeugId ?? null,
    passengers: mapTeilnehmerToPassengers(dto.datum, dto.teilnehmer),
    occupancy: dto.nurUebersicht ? null : dto.belegung ?? null,
    remarks: dto.bemerkung ?? '',
    passengerCount: dto.anzahlFahrgaeste,
    hasDriver: dto.fahrerEingetragen,
    isOverview: dto.nurUebersicht,
    stored: { start: dto.startzeit, destination: dto.zielort },
  }
}

export function mapCalendarRideToBackendWriteDto(
  ride: CalendarRideDraft,
  initiativeId?: number | null,
  loadedRide: CalendarRide | null = null,
): BackendFahrtWriteDto {
  const writablePassengers = ride.status === 'saved'
    ? ride.passengers.filter((passenger) => hasPassengerDraftContent(passenger, ride.type))
    : ride.passengers
  const date = toLocalDateString(ride.date)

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

  const endDate = toLocalDateString(ride.dateBis ?? ride.date)
  const endzeit = ride.endTime ? `${endDate}T${ride.endTime}:00` : null
  const nextDayLimit = getNextDayLimit(writablePassengers, date, endzeit, loadedRide)

  return {
    fahrt: {
      titel: ride.title,
      datum: date,
      datumBis: ride.dateBis ? toLocalDateString(ride.dateBis) : null,
      zielort: ride.destination,
      fahrttyp: ride.type,
      startzeit: getRideStart(writablePassengers, date, loadedRide, nextDayLimit),
      endzeit,
      bemerkung: safeText(ride.remarks).trim() || null,
      status: mapRideStatusToBackendStatus(ride.status),
      fahrerId: ride.fahrerId,
      fahrzeugId: ride.fahrzeugId,
      initiativeId: initiativeId ?? null,
    },
    teilnehmer: writablePassengers.map((passenger) => toPassengerWriteDto(passenger, date, endDate, loadedRide, nextDayLimit)),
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
