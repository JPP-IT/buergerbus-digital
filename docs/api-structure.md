# API-Struktur

## Inventur und Zielbild

Die Inventur umfasste 80 registrierte Minimal-API-Mappings in den Dateien unter `backend/Endpoints`. Es gibt keine Controller-Routen. Die produktiven Routen folgen jetzt durchgehend dem Präfix `/api/v1` und verwenden englische Ressourcenbezeichnungen. Der Entwicklungsendpunkt `/api/v1/test` wird ausschließlich in der Development-Umgebung registriert.

| Bereich | Kanonische Route(n) | Backend-Datei | Zugriff |
| --- | --- | --- | --- |
| Authentifizierung | `/api/v1/auth/*` | `AuthEndpoints.cs` | Login, Refresh, Abmelden und Passwort-Reset öffentlich; Passwortwechsel angemeldet |
| Benutzer und Rollen | `/api/v1/users`, `/api/v1/users/me`, `/api/v1/users/{id}`, `/api/v1/users/{id}/invitation`, `/api/v1/roles` | `UserEndpoints.cs`, `RoleEndpoints.cs` | abhängig von Eigentümer-, Disponenten- und Admin-Prüfung |
| Initiativen | `/api/v1/admin/initiatives`, `/api/v1/initiatives/options` | `InitiativeEndpoints.cs` | Verwaltung AdminOnly; Optionsliste Admin/Disponent |
| Fahrten und Teilnehmer | `/api/v1/rides`, `/api/v1/rides/{fahrtId}/participants`, `/api/v1/participants/{id}`, `/api/v1/participants/{id}/completion`, `/api/v1/vehicles/occupancy` | `FahrtenEndpoints.cs` | Rollen- und Eigentümerprüfungen, siehe `role-permissions.md` |
| Fahrer und Fahrgäste | `/api/v1/drivers`, `/api/v1/passengers` | `FahrerEndpoints.cs`, `FahrgastEndpoints.cs` | Rollen- und Initiativenprüfungen, siehe `role-permissions.md` |
| Fahrzeuge | `/api/v1/vehicles`, `/api/v1/vehicles/{vehicleId}/maintenance`, `/api/v1/maintenance/{id}`, `/api/v1/vehicles/{vehicleId}/damages`, `/api/v1/damages/{id}` | `FahrzeugServiceEndpoints.cs` | bestehende Berechtigungsprüfungen |
| Mitteilungen | `/api/v1/notifications/active`, `/api/v1/admin/notifications` | `NotificationEndpoints.cs`, `AdminNotificationEndpoints.cs` | aktive für alle angemeldeten, Verwaltung AdminOnly |
| Rundmails | `/api/v1/admin/broadcast-emails` | `AdminNotificationEndpoints.cs` | AdminOnly |
| Administration | `/api/v1/admin/audit-logs`, `/api/v1/admin/settings`, `/api/v1/admin/pages`, `/api/v1/admin/footer-links`, `/api/v1/admin/cleanup/temporary-participants` | jeweilige `Admin*Endpoints.cs` | AdminOnly |
| Öffentliche Inhalte | `/api/v1/public/pages/{slug}`, `/api/v1/public/footer` | `Public*Endpoints.cs` | öffentlich |
| Anzeigeeinstellungen | `/api/v1/app-settings` | `NotificationEndpoints.cs` | angemeldet |

## Fahrgäste einer Fahrt

Ein einzelner Fahrgast lässt sich ohne die übrige Fahrt speichern. Die Antwort ist immer die ganze Fahrt.

| Aufruf | Wirkung |
| --- | --- |
| `POST /api/v1/rides/{fahrtId}/participants` | Fahrgast hinzufügen |
| `PUT /api/v1/participants/{id}` | Fahrgast ändern |
| `DELETE /api/v1/participants/{id}` | Fahrgast entfernen, außer dem letzten einer veröffentlichten Fahrt |
| `PUT /api/v1/rides/{id}` | Fahrt mit allen Fahrgästen speichern |

- Beim Speichern der ganzen Fahrt gehört zu jedem vorhandenen Fahrgast seine `id`. Ohne `id` ist er neu, und wer in der Liste fehlt, wird entfernt. Haken und Reihenfolge bleiben, wenn sie nicht in der Anfrage stehen.
- Sitzt unter derselben `id` danach jemand anderes, ist der Haken weg. Eine Korrektur am Vor- oder Nachnamen behält ihn. Wird ein Stammgast gewählt, behält er ihn nur, wenn der ganze Name gleich ist.
- Telefonnummer, Abholzeit, Termin- bzw. Ankunftszeit (`terminzeit`), Ausstiegszeit, `rueckfahrt`, `hatBegleitperson` und `hilfsmittel` immer mitsenden, leer heißt gelöscht. Ohne `rueckfahrt` entfällt also eine gespeicherte Rückfahrt. `adresse` ist nur die Anschrift für einen neuen Stammgast.
- Kommt dieselbe Änderung nach einem Verbindungsabbruch noch einmal, legt `alsStammgastSpeichern` keinen zweiten Stammgast an. Dafür müssen Name, Anschrift und Telefonnummer genau gleich sein.
- Eine `id`, die nicht zur Fahrt gehört, lehnt der Server mit `409` ab. Dann hat jemand die Fahrt inzwischen geändert. Dasselbe gilt für einen anderen Namen bei einem Fahrgast, dessen Daten schon anonymisiert sind.
- Bei einer veröffentlichten Fahrt verhindert ein inzwischen stillgelegtes Fahrzeug, ein gesperrter Fahrer oder ein gelöschter Stammgast nicht, dass eine andere Angabe gespeichert wird. Titel, Ziel und Zeiten prüft der Server dagegen immer, wenn die ganze Fahrt gespeichert wird.
- Die Zeiten eines einzelnen Fahrgasts prüft der Server nach denselben Regeln wie beim Speichern der ganzen Fahrt, mit den Zeiten der übrigen Fahrgäste. Ohne Endzeit verlängert ein späterer Fahrgast die geplante Fahrt (`geplantesEnde`), höchstens bis zum Ende des Folgetags. Wächst dabei eine veröffentlichte Fahrt, prüft der Server auch Fahrer und Fahrzeug auf Überschneidungen.
- Die Fahrgastplätze prüft der Server je Fahrtabschnitt, auch wenn nur ein Fahrgast hinzukommt oder geändert wird. Eine Begleitperson belegt einen eigenen Platz. Eine Fahrt, die schon vorher überbelegt war, lässt sich weiter ändern, solange zu keiner Zeit mehr Personen mitfahren als bisher. Ein überbelegter Entwurf lässt sich erst veröffentlichen, wenn die Plätze reichen.
- Jeder Aufruf speichert alles oder nichts, auch den Eintrag im Protokoll. Zwei Änderungen derselben Fahrt laufen nacheinander, die zweite wird gegen den neuen Stand geprüft. Das gilt auch für Haken, Fahrer- und Fahrzeugzuweisung und das Löschen der Fahrt.
- Den Status leitet der Server aus der Fahrt ab (`ResolveStatus`). Entwürfe behalten ihren, stornierte Fahrten ebenso, bis die ganze Fahrt gespeichert wird. Wird eine Fahrt dabei `Abgeschlossen`, merkt sich der Server den Zeitpunkt in `AbgeschlossenAm`. Verliert sie den Status wieder, etwa durch einen neuen Fahrgast oder einen entfernten Haken, wird er geleert.

## Bereinigungen

- Entfernt: die fünf unversionierten `/api/initiatives`-Aliasse. Die Verwaltungsoperationen liegen ausschließlich unter `/api/v1/admin/initiatives`.
- Getrennt: Dashboard-Mitteilungen bleiben unter `/api/v1/admin/notifications`; SMTP-Rundmails liegen unter `/api/v1/admin/broadcast-emails`.
- Versioniert: Passwort vergessen und Passwort zurücksetzen sind jetzt `/api/v1/auth/forgot-password` und `/api/v1/auth/reset-password`.
- Vereinheitlicht: deutsche Ressourcenpfade wurden für die interne Anwendung auf die englischen kanonischen Namen migriert. Alle Frontend-Aufrufe verwenden diese Pfade.
- Konsolidiert: `GET /api/v1/users/{id}` ist der alleinige Profil-Endpunkt; der frühere Zusatz `/profile` entfällt.

Es wurden keine Legacy-Aliasse beibehalten, weil im Repository keine externen Clients, mobilen Apps oder Integrationen dokumentiert sind. Für externe Clients ist dies ein kontrollierter Breaking Change von v1; sie müssen auf die oben genannten Routen migrieren.

## Nicht verändert

Passwortregeln, Authentifizierungs- und Autorisierungslogik, CORS, Security Headers, Forwarded-Header-Verhalten, Datenbankschema und fachliche Handlerlogik bleiben unverändert.

## Prüfschritte

- projektweite Suche nach alten produktiven API-Pfaden
- `dotnet build backend/BuergerbusAPI.sln --no-restore`
- `npm.cmd run build` und `npm.cmd run lint` in `frontend`
- `git diff --check`
