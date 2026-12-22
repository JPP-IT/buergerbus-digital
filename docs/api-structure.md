# API-Struktur

## Inventur und Zielbild

Die Inventur umfasste 80 registrierte Minimal-API-Mappings in den Dateien unter `backend/Endpoints`. Es gibt keine Controller-Routen. Die produktiven Routen folgen jetzt durchgehend dem Präfix `/api/v1` und verwenden englische Ressourcenbezeichnungen. Der Entwicklungsendpunkt `/api/v1/test` wird ausschließlich in der Development-Umgebung registriert.

| Bereich | Kanonische Route(n) | Backend-Datei | Zugriff |
| --- | --- | --- | --- |
| Authentifizierung | `/api/v1/auth/*` | `AuthEndpoints.cs` | Login, Refresh, Abmelden und Passwort-Reset öffentlich; Passwortwechsel angemeldet |
| Benutzer und Rollen | `/api/v1/users`, `/api/v1/users/me`, `/api/v1/users/{id}`, `/api/v1/users/{id}/invitation`, `/api/v1/roles` | `UserEndpoints.cs`, `RoleEndpoints.cs` | abhängig von Eigentümer-, Disponenten- und Admin-Prüfung |
| Initiativen | `/api/v1/admin/initiatives`, `/api/v1/initiatives/options` | `InitiativeEndpoints.cs` | Verwaltung AdminOnly; Optionsliste Admin/Disponent |
| Fahrten und Teilnehmer | `/api/v1/rides`, `/api/v1/ride-series`, `/api/v1/rides/{id}/series`, `/api/v1/rides/{fahrtId}/participants`, `/api/v1/participants/{id}`, `/api/v1/participants/{id}/completion`, `/api/v1/vehicles/occupancy` | `FahrtenEndpoints.cs` | Rollen- und Eigentümerprüfungen, siehe `role-permissions.md` |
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

## Serien und Überschneidungen (F09)

Eine Serie ist eine Regel, nach der eine Fahrt wiederkehrt. Jeder Termin ist eine eigene Fahrt mit `serieId` und lässt sich mit den bekannten Aufrufen einzeln ändern, zuweisen, abhaken oder löschen.

| Aufruf | Wirkung |
| --- | --- |
| `POST /api/v1/ride-series` | Fahrt wie bei `POST /api/v1/rides` mit `regel`; legt alle Termine an |
| `PUT /api/v1/rides/{id}/series` | Fahrt wie bei `PUT /api/v1/rides/{id}`; ändert diesen und die folgenden Termine |
| `DELETE /api/v1/rides/{id}/series` | löscht diesen und die folgenden Termine, mit `?all=true` die ganze Serie |

- `regel`: `Taeglich`, `Woechentlich` oder `Monatlich`, `intervall` 1 bis 99, Ende entweder mit `ende` (Datum, einschließlich) oder `anzahl`. Eine Serie hat 2 bis 366 Termine und beginnt am Datum der Fahrt. Wöchentlich mit `wochentage` (ISO, Montag = 1); ohne sie am Wochentag des Datums. Monatlich am selben Tag, in kürzeren Monaten am letzten Tag. Vermietungen können keine Serie sein.
- Die Uhrzeiten bleiben über die Zeitumstellung gleich. Fällt ein Termin in die übersprungene Stunde, lehnt der Server die Serie mit dem Datum des Termins ab.
- Ein Stammgast wird für die ganze Serie nur einmal angelegt. Die Mail an den Fahrer geht bei Serien nicht.
- Wird ein Termin über `PUT /api/v1/rides/{id}` oder die Fahrzeugzuweisung geändert, merkt sich der Server das (`serieEinzelnGeaendert`). Haken, der Fahrer und das Eintragen als Fahrer zählen nicht.
- `PUT …/series` übernimmt nur, was sich gegenüber dem gespeicherten Termin ändert, auf die folgenden Termine, Feld für Feld, auch bei den Fahrgästen. Uhrzeiten gelten am Tag des jeweiligen Termins. Fahrgäste werden über den Stammgast oder den Namen zugeordnet (auch Stammgast in einem Termin, frei eingegeben im anderen), bei gleichem Namen zusätzlich über Abholort und Abholzeit. Wer in einem späteren Termin fehlt, kommt nicht zurück; nur neue Fahrgäste werden hinzugefügt. Ein neues Ziel einer Themenfahrt gilt für alle Fahrgäste. Den Fahrer übernimmt ein Termin, wenn dort noch der bisherige Fahrer oder kein Fahrer steht; steht dort jemand anderes, behält er ihn (`fahrerBehalten`). Das Datum lässt sich so nicht ändern. Abgeschlossene, stornierte und abgehakte Termine bleiben, einzeln geänderte nur ohne `einzelnGeaenderteEinbeziehen`; mit ihm übernehmen alle Termine auch den Fahrer. Die Antwort nennt die Zahl der unveränderten Termine (`unveraendert`). Die Regel selbst lässt sich nicht ändern.
- `DELETE …/series` behält abgeschlossene Termine und Termine mit abgehaktem Fahrgast, mit `?all=true` auch vergangene Termine. Die Antwort nennt `geloescht` und `behalten`. Bleibt kein Termin übrig, entfällt die Serie.

Überschneidungen von Fahrzeug und Fahrer sind ein Hinweis, keine Sperre. Der Server antwortet mit `409`, Titel „Mögliche Überschneidung“, und listet sie in `ueberschneidungen` (`art`, `hinweis`, `fahrtId`, `startzeit`, `ende`, bei Serien `termin`). Mit `?confirmOverlaps=true` speichert er trotzdem. Das gilt für Fahrten, Serien, Fahrgäste und die Fahrzeugzuweisung, auch für Vermietungen. Zeiträume sind halboffen: Eine Fahrt darf beginnen, wenn die vorige endet. Die Fahrerzuweisung und das Eintragen als Fahrer prüfen den Fahrer weiterhin nicht.

`tour` (höchstens 60 Zeichen) fasst Fahrten eines Fahrzeugs am selben Tag zusammen. Sie dürfen sich überschneiden, außer sie haben verschiedene Fahrer. Ihre Plätze zählen zusammen: Sind gleichzeitig mehr belegt, als das Fahrzeug hat, kommt ein Hinweis mit `art` „Plätze“, der sich ebenso bestätigen lässt. Fahrer sehen die Tour.

## Höchstlängen

Fehlt eine Pflichtangabe oder ist ein Text zu lang, antwortet die API mit `400` und nennt den Grund. Die Längen stehen in `InputRules` und für die Eingabefelder in `frontend/src/config/inputLimits.ts`. Beim Ändern gelten sie nur für geänderte Angaben, ältere Einträge mit längeren Texten lassen sich also weiter speichern.

| Bereich | Pflichtangaben | Höchstens Zeichen |
| --- | --- | --- |
| Konto anlegen | Name, E-Mail, Rolle, Initiative | Name 100, E-Mail 254 |
| Profil ändern | Benutzername | Benutzername 100; Bemerkung 1000; Postleitzahl, Telefonnummer und Führerscheinklasse 50; Vorname, Nachname, Straße und Ort 200 |
| Mitteilung auf der Startseite | Titel, Nachricht; Zielgruppe und Priorität nur mit bekanntem Wert | Titel 150, Nachricht 4000 |
| Rundmail | Betreff, Nachricht, Typ | Betreff 150, Nachricht 4000, Typ 50 |
| Mailvorlage | alles außer dem Abschluss | Betreff 250, jeder andere Text 4000 |
| Seite | Slug, Titel, Inhalt | Slug und Titel 200, Inhalt 100000 |
| Footer-Link | Label, Link-Typ, dazu die interne Seite oder die externe URL | Label 200, externe URL 2000 |

Als E-Mail gilt nur die Adresse selbst, ohne Namen davor und ohne spitze Klammern. Eine Testmail nennt ihre Adresse im Anfragetext, nicht in der Aufrufadresse.

Eine Rundmail ohne Initiative geht an alle Initiativen, eine ohne Rollen an alle Rollen. Angaben, die die API bei einer Rundmail nicht kennt, lehnt sie mit `400` ab, damit eine gedachte Einschränkung der Empfänger nicht unbemerkt wegfällt.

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
