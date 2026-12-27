# Frontend-Berechtigungen für Datenabrufe

## Ursache

Der Dashboard-Hook `useDashboardData` lud die Fahrgastliste bei jeder Anmeldung. Dadurch wurde `GET /api/v1/passengers` auch für Fahrer ausgelöst, obwohl der Backend-Endpunkt ausschließlich für die Fahrgastverwaltung durch Admins und Disponenten vorgesehen ist. Die Fahrzeugseite lud außerdem die Initiativen-Optionsliste unabhängig von der Rolle. Geschützte Fahrgast- und Rollenverwaltungsseiten waren per Direkt-URL erreichbar und konnten beim Mounten ebenfalls Datenabrufe auslösen.

## Zentrale Berechtigungen

`useRoleVisibility` stellt nun neben den bestehenden Sichtbarkeitswerten diese zentralen Abfrageberechtigungen bereit:

| Berechtigung | Rollen | Geschützte Daten |
| --- | --- | --- |
| `canManagePassengers` | Admin, Disponent | Fahrgäste |
| `canManageTargetAddresses` | Admin, Disponent | Zieladressen |
| `canViewRides` | Admin, Disponent, Fahrer | Fahrten, Sperrzeiten der Fahrzeuge (Fahrer ohne Grund) |
| `canViewDrivers` | Admin, Disponent, Fahrer (nur eigener Eintrag) | Fahrerliste |
| `canViewRentalRequests` | Admin, Disponent (alle der Initiative), Gast (nur eigene) | Mietanfragen |
| `canViewInitiativeOptions` | Admin, Disponent | Initiativen-Optionsliste |
| `canManageUsers` | Admin, Disponent | Benutzerliste |
| `canManageRoles` | Admin, Disponent | Rollenverwaltung |
| `canManageInitiatives` | Admin | vollständige Initiativenverwaltung |
| `canSendBroadcasts` | Admin, Disponent (nur eigene Initiative) | Rundmails und mögliche Empfänger |
| `canManageNotifications` / `canManageSettings` | Admin | Admin-Bereiche |

Die Werte werden erst nach abgeschlossener Authentifizierungsinitialisierung aus dem geladenen Benutzerprofil bestimmt.

## Verhinderten Abrufe

- Fahrer laden auf dem Dashboard keine Fahrgäste mehr.
- Fahrer laden auf der Fahrzeugseite keine Initiativen-Optionsliste mehr.
- Fahrer laden auf der Fahrzeugseite keine Wartungen und Schäden.
- Gäste laden auf dem Dashboard weder Fahrten noch Sperrzeiten noch die Fahrerliste, sondern die Belegung der Fahrzeuge.
- Gäste erreichen neben dem Kalender nur „Meine Mietanfragen“, Fahrer diese Seite nicht.
- Die Seite „Fahrerinfos“ ist nur für Admins und Disponenten erreichbar, auch per Direkt-URL. Dort ändern sie Telefonnummer, Anschrift, Bemerkung, Abwesenheiten und Dienstzeiten der aktiven Fahrer; inaktive sehen sie nur. Dort steht auch, ob Fahrer offene Fahrten selbst übernehmen dürfen (F18). Das Dashboard fragt das nur mit der Rolle Fahrer ab. Die Seite mit dem ganzen Profil (`/users/{id}/profile`) bleibt für Disponenten zum Lesen.
- Abwesenheiten (F04) lädt das eigene Profil nur mit der Rolle Fahrer. Die der anderen Fahrer sehen nur Admins und Disponenten: unter „Fahrerinfos“, in der Fahrerauswahl, im Kalender und im Tagesdialog. Fahrer bekommen im Kalender und im Tagesdialog nur die eigenen, Gäste keine.
- Die Seite „Rundmail“ (F17) ist nur für Admins und Disponenten erreichbar, auch per Direkt-URL.
- Dienstzeiten (F04) lädt das eigene Profil ebenfalls nur mit der Rolle Fahrer. Die der anderen Fahrer stehen nur unter „Fahrerinfos“.
- Fahrer können Fahrgast- und Rollenverwaltungsseiten nicht mehr per Direkt-URL mounten; daher erfolgen weder Fahrgast-, Benutzer-, Rollen- noch Initiativenabrufe.
- Admin-/Disponenten-Requests bleiben über bestehende geschützte Routen begrenzt; es gibt keine Retry- oder pauschale 403-Unterdrückung.

## Betroffene Komponenten

- `useDashboardData`: Fahrgastabruf wird vor dem Service-Aufruf gegated.
- `FahrzeuginfosPage`: `Promise.all` wurde auf einen rollenabhängigen Ladevorgang aufgeteilt.
- `FahrgastinfosPage` und `RollenverteilungPage`: zusätzliche Guards für direkte Einbindung.
- `App`: geschützte Routen für Fahrgast- und Rollenverwaltung.
