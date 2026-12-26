# API-Struktur

## Inventur und Zielbild

Die Inventur umfasste 80 registrierte Minimal-API-Mappings in den Dateien unter `backend/Endpoints`. Es gibt keine Controller-Routen. Die produktiven Routen folgen jetzt durchgehend dem Präfix `/api/v1` und verwenden englische Ressourcenbezeichnungen. Der Entwicklungsendpunkt `/api/v1/test` wird ausschließlich in der Development-Umgebung registriert.

| Bereich | Kanonische Route(n) | Backend-Datei | Zugriff |
| --- | --- | --- | --- |
| Authentifizierung | `/api/v1/auth/*` | `AuthEndpoints.cs` | Login, Refresh, Abmelden und Passwort-Reset öffentlich; Passwortwechsel angemeldet |
| Benutzer und Rollen | `/api/v1/users`, `/api/v1/users/me`, `/api/v1/users/{id}`, `/api/v1/users/{id}/invitation`, `/api/v1/roles` | `UserEndpoints.cs`, `RoleEndpoints.cs` | abhängig von Eigentümer-, Disponenten- und Admin-Prüfung |
| Initiativen | `/api/v1/admin/initiatives`, `/api/v1/initiatives/options`, `/api/v1/initiatives/{id}/settings` | `InitiativeEndpoints.cs` | Verwaltung AdminOnly; Optionsliste Admin/Disponent; Einstellungen lesen auch Fahrer, ändern nur Admin/Disponent, siehe [Offene Fahrten selbst übernehmen](#offene-fahrten-selbst-übernehmen) |
| Fahrten und Teilnehmer | `/api/v1/rides`, `/api/v1/rides/{id}/history`, `/api/v1/rides/{id}/calendar`, `/api/v1/rides/mine/calendar`, `/api/v1/ride-series`, `/api/v1/rides/{id}/series`, `/api/v1/rides/{fahrtId}/participants`, `/api/v1/participants/{id}`, `/api/v1/participants/{id}/completion`, `/api/v1/vehicles/occupancy` | `FahrtenEndpoints.cs` | Rollen- und Eigentümerprüfungen, siehe `role-permissions.md` |
| Mietanfragen | `/api/v1/rental-requests`, `/api/v1/rental-requests/mine`, `/api/v1/rental-requests/{id}/accept`, `/api/v1/rental-requests/{id}/reject` | `FahrtenEndpoints.RentalRequests.cs` | stellen und eigene lesen alle angemeldeten; Liste und Entscheidung Admin/Disponent |
| Abwesenheiten | `/api/v1/absences`, `/api/v1/absences/{id}`, `/api/v1/drivers/{driverId}/absences` | `AbwesenheitEndpoints.cs` | Fahrer nur die eigenen, Admin/Disponent alle der Initiative |
| Dienstzeiten | `/api/v1/drivers/{driverId}/duty-times`, `/api/v1/duty-times/{id}` | `DienstzeitEndpoints.cs` | Fahrer nur die eigenen, Admin/Disponent alle der Initiative |
| Sperrzeiten | `/api/v1/blocked-periods`, `/api/v1/blocked-periods/{id}`, `/api/v1/vehicles/{fahrzeugId}/blocked-periods` | `FahrtenEndpoints.BlockedPeriods.cs` | lesen Admin/Disponent, Fahrer ohne Grund; eintragen, ändern und löschen Admin/Disponent |
| Fahrer und Fahrgäste | `/api/v1/drivers`, `/api/v1/drivers/{driverId}`, `/api/v1/passengers` | `FahrerEndpoints.cs`, `FahrgastEndpoints.cs` | Rollen- und Initiativenprüfungen, siehe `role-permissions.md` |
| Zieladressen | `/api/v1/target-addresses`, `/api/v1/target-addresses/{id}` | `ZieladresseEndpoints.cs` | Admin/Disponent; die Initiative wählt nur ein Admin |
| Fahrzeuge | `/api/v1/vehicles`, `/api/v1/vehicles/{vehicleId}/maintenance`, `/api/v1/maintenance/{id}`, `/api/v1/vehicles/{vehicleId}/damages`, `/api/v1/damages/{id}` | `FahrzeugServiceEndpoints.cs` | bestehende Berechtigungsprüfungen |
| Mitteilungen | `/api/v1/notifications/active`, `/api/v1/admin/notifications` | `NotificationEndpoints.cs`, `AdminNotificationEndpoints.cs` | aktive für alle angemeldeten, Verwaltung AdminOnly |
| Rundmails | `/api/v1/admin/broadcast-emails` | `AdminNotificationEndpoints.cs` | AdminOnly |
| Administration | `/api/v1/admin/audit-logs`, `/api/v1/admin/settings`, `/api/v1/admin/version`, `/api/v1/admin/pages`, `/api/v1/admin/footer-links`, `/api/v1/admin/cleanup/temporary-participants` | jeweilige `Admin*Endpoints.cs` | AdminOnly |
| Öffentliche Inhalte | `/api/v1/public/pages/{slug}`, `/api/v1/public/footer` | `Public*Endpoints.cs` | öffentlich |
| Anzeigeeinstellungen | `/api/v1/app-settings` | `NotificationEndpoints.cs` | angemeldet |

## Zeiten in den Antworten (F08)

Es gibt zwei Arten von Zeiten:

| Art | Beispiel | Bedeutung |
| --- | --- | --- |
| Zeitpunkt | `2027-07-01T08:00:00Z` | Wann etwas geschehen ist oder ab wann eine Mitteilung gilt. Immer UTC, immer mit `Z`. |
| Geplante Zeit oder Datum | `2027-07-01T10:00:00` | Uhrzeit in Europe/Berlin, ohne Zeitzone, so wie sie eingegeben wurde: Fahrten, Mietanfragen, Sperrzeiten, Abwesenheiten, Serien, Wartungen, Schäden. |

- MariaDB speichert keine Zeitzone. Welche Spalten Zeitpunkte sind, steht nur in `AppDbContext.Times.cs`. Eine neue Spalte gilt als Zeitpunkt, wenn sie dort nicht als Uhrzeit genannt ist. `StoredTimesApiTests` prüft die Liste.
- Die Oberfläche rechnet Zeitpunkte nur in `src/utils/berlinTime.ts` um, immer nach Europe/Berlin, auch auf einem Gerät mit anderer Zeitzone. Für geplante Zeiten sind `RideTimes.cs` und `rideTimes.ts` zuständig.

## Zeitraum des Kalenders (F10)

Der Kalender lädt nur die Tage, die er zeigt. Wie viel der Server liest und antwortet, hängt deshalb nicht davon ab, wie viele Fahrten eine Initiative schon hatte.

| Aufruf | Zeitraum |
| --- | --- |
| `GET /api/v1/rides?from=2027-03-01&to=2027-04-04` | `from` und `to` sind Pflicht |
| `GET /api/v1/vehicles/occupancy?from=2027-03-01&to=2027-04-04` | `from` ist Pflicht, ohne `to` kommt alles ab diesem Tag |

- `from` und `to` sind Kalendertage (`JJJJ-MM-TT`), beide gehören dazu. Der Zeitraum ist höchstens 366 Tage lang. Fehlt er, ist er zu lang oder endet er vor dem Beginn, antwortet der Server mit `400`.
- Eine Vermietung über mehrere Tage kommt, sobald einer ihrer Tage im Zeitraum liegt. Jede andere Fahrt gehört zu dem Tag, an dem sie beginnt, auch wenn sie nach Mitternacht endet.
- Die Belegung enthält jede Zeit, die in den Zeitraum hineinreicht, auch die einer Fahrt vom Vorabend und eine Sperrzeit.
- Einen Aufruf ohne Zeitraum gibt es nicht. Wer Fahrten auswerten will, braucht dafür einen eigenen Endpunkt, der zählt statt alles zu laden.
- Die Regeln stehen in `CalendarPeriod` (`backend/Services`), die gezeigten Tage in `getVisiblePeriod` (`calendarViewUtils.ts`). Der Monat zeigt vier bis sechs ganze Wochen, jede mit mindestens einem eigenen Tag.

## Kalenderdatei (F11)

Fahrten lassen sich als iCalendar-Datei (RFC 5545, `text/calendar`) in den Kalender auf dem Handy oder Computer übernehmen.

| Aufruf | Inhalt |
| --- | --- |
| `GET /api/v1/rides/{id}/calendar` | eine Fahrt. Admins und Disponenten bekommen jede, die sie sehen, Fahrer nur die eigenen, sonst `403`. Entwürfe und abgesagte Fahrten: `400`. Einen Entwurf gibt es für Fahrer hier nicht: `404` |
| `GET /api/v1/rides/mine/calendar` | alle Fahrten ab heute, bei denen das eigene Konto als Fahrer eingetragen ist, ohne Entwürfe und abgesagte Fahrten. Gibt es keine: `204` |

- Kalender liegen oft bei Google, Apple oder Microsoft. Die Datei enthält deshalb für alle Rollen nur, was Fahrer von fremden Fahrten sehen (`ToOverview`): Zeiten, Fahrzeug, Tour, Zahl der Fahrgäste und bei Themenfahrten den Titel. Namen, Telefonnummern, Hinweise, Adressen, Ziel und Bemerkungen fehlen.
- Alle Zeiten sind Ortszeiten in Europe/Berlin (`TZID`). Die Regeln zur Zeitumstellung stehen in der Datei. Ohne Endzeit gilt das geplante Ende, und der Termin sagt, dass es geschätzt ist. Eine Endzeit vor der Abfahrt, die ältere Fahrten haben können, zählt wie eine fehlende.
- Die Datei ist eine Momentaufnahme. Spätere Änderungen kommen nicht im Kalender an, darauf weist jeder Termin hin. `UID` bleibt je Fahrt gleich, `SEQUENCE` steigt mit jeder Änderung. Ob ein Kalender beim erneuten Import den alten Termin ersetzt, entscheidet er selbst.
- Lehnt der Server eine einzelne Fahrt ab, zeigt die Oberfläche den Grund und lädt die Fahrten neu, denn dann haben sie sich inzwischen geändert.
- In der `UID` steht der Rechnername aus `FRONTEND_URL`, damit sich zwei Installationen nicht in die Quere kommen.
- Die Datei schreibt `CalendarFile` (`backend/Services`), was darin steht, legt `FahrtenEndpoints.Calendar.cs` fest.

## Fahrgäste einer Fahrt

Ein einzelner Fahrgast lässt sich ohne die übrige Fahrt speichern. Die Antwort ist immer die ganze Fahrt.

| Aufruf | Wirkung |
| --- | --- |
| `POST /api/v1/rides/{fahrtId}/participants` | Fahrgast hinzufügen |
| `PUT /api/v1/participants/{id}` | Fahrgast ändern |
| `DELETE /api/v1/participants/{id}` | Fahrgast entfernen, außer dem letzten einer veröffentlichten Fahrt |
| `PUT /api/v1/rides/{id}` | Fahrt mit allen Fahrgästen speichern |

- Eine Fahrt hat höchstens 50 Fahrgäste, auch als Entwurf und an jedem Termin einer Serie, sonst antwortet der Server mit `400`. Ältere Fahrten mit mehr Fahrgästen lassen sich weiter lesen und ändern, nur nicht vergrößern.
- Beim Speichern der ganzen Fahrt gehört zu jedem vorhandenen Fahrgast seine `id`. Ohne `id` ist er neu, und wer in der Liste fehlt, wird entfernt. Der Haken bleibt, wenn er nicht in der Anfrage steht, für die Reihenfolge gilt der nächste Punkt.
- Die Fahrgäste stehen in jeder Antwort in der Reihenfolge der Fahrt, auch für Fahrer. Es entscheidet die Abholzeit, bei gleicher Zeit der Name; wer keine hat, steht am Ende. Dann ist `reihenfolge` leer. Wer Fahrgäste verschiebt, schickt für alle `reihenfolge` ab 1 mit. Diese Reihenfolge gilt, bis sich eine Abholzeit ändert oder jemand dazukommt. Dann leert der Server alle Nummern, und die Abholzeit entscheidet wieder, außer die Anfrage nummeriert die Fahrgäste selbst. Nur das Datum der Fahrt zu ändern, zählt nicht als andere Abholzeit. Wer entfernt wird, ändert an der Reihenfolge der übrigen nichts. Die Rückfahrt behält denselben Platz.
- Bei einer Serie gilt eine neue Reihenfolge für diesen und die folgenden Termine. Wer nur an einem anderen Termin mitfährt, steht dort hinter den übrigen. Nummeriert die Anfrage die Fahrgäste, ohne die Reihenfolge zu ändern, liegt an jedem dieser Termine die fest, die er gerade hat. Nummeriert sie niemanden, behält jeder Termin seine Reihenfolge, solange dort alle Abholzeiten bleiben und niemand dazukommt. Eine andere Reihenfolge an einem einzelnen Termin zählt als Änderung dieses Termins (`serieEinzelnGeaendert`). Wird dort nur die gezeigte Reihenfolge festgelegt, zählt das nicht.
- Sitzt unter derselben `id` danach jemand anderes, ist der Haken weg. Eine Korrektur am Vor- oder Nachnamen behält ihn. Wird ein Stammgast gewählt, behält er ihn nur, wenn der ganze Name gleich ist.
- Telefonnummer, Abholzeit, Termin- bzw. Ankunftszeit (`terminzeit`), Ausstiegszeit, `rueckfahrt`, `hatBegleitperson` und `hilfsmittel` immer mitsenden, leer heißt gelöscht. Ohne `rueckfahrt` entfällt also eine gespeicherte Rückfahrt. `adresse` ist nur die Anschrift für einen neuen Stammgast.
- Kommt dieselbe Änderung nach einem Verbindungsabbruch noch einmal, legt `alsStammgastSpeichern` keinen zweiten Stammgast an. Dafür müssen Name, Anschrift und Telefonnummer genau gleich sein.
- Eine `id`, die nicht zur Fahrt gehört, lehnt der Server mit `409` ab. Dann hat jemand die Fahrt inzwischen geändert. Dasselbe gilt für einen anderen Namen bei einem Fahrgast, dessen Daten schon anonymisiert sind.
- Bei einer veröffentlichten Fahrt verhindert ein inzwischen stillgelegtes Fahrzeug, ein gesperrter Fahrer oder ein gelöschter Stammgast nicht, dass eine andere Angabe gespeichert wird. Titel, Ziel und Zeiten prüft der Server dagegen immer, wenn die ganze Fahrt gespeichert wird.
- Die Zeiten eines einzelnen Fahrgasts prüft der Server nach denselben Regeln wie beim Speichern der ganzen Fahrt, mit den Zeiten der übrigen Fahrgäste. Ohne Endzeit verlängert ein späterer Fahrgast die geplante Fahrt (`geplantesEnde`), höchstens bis zum Ende des Folgetags. Wächst dabei eine veröffentlichte Fahrt, prüft der Server auch Fahrer und Fahrzeug auf Überschneidungen.
- Die Fahrgastplätze prüft der Server je Fahrtabschnitt, auch wenn nur ein Fahrgast hinzukommt oder geändert wird. Eine Begleitperson belegt einen eigenen Platz. Eine Fahrt, die schon vorher überbelegt war, lässt sich weiter ändern, solange zu keiner Zeit mehr Personen mitfahren als bisher. Ein überbelegter Entwurf lässt sich erst veröffentlichen, wenn die Plätze reichen.
- Jeder Aufruf speichert alles oder nichts, auch den Eintrag im Protokoll. Was bei zwei Änderungen derselben Fahrt geschieht, steht unter „Mehrere Personen gleichzeitig“.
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

Überschneidungen von Fahrzeug und Fahrer sind ein Hinweis, keine Sperre. Der Server antwortet mit `409`, Titel „Mögliche Überschneidung“, und listet sie in `ueberschneidungen` (`art`, `hinweis`, `fahrtId`, `startzeit`, `ende`, bei Serien `termin`). Eine Sperrzeit des Fahrzeugs steht mit `art` „Sperrzeit“ und ohne `fahrtId` darin, siehe [Sperrzeiten](#sperrzeiten). Ist der Fahrer in der Zeit abwesend, steht das ebenfalls dort, mit `art` „Abwesenheit“ und ohne `fahrtId`, siehe [Abwesenheiten](#abwesenheiten). Mit `?confirmOverlaps=true` speichert er trotzdem. Das gilt für Fahrten, Serien, Fahrgäste und die Fahrzeugzuweisung, auch für Vermietungen, und außer bei Vermietungen für die Fahrerzuweisung und das Eintragen als Fahrer. Zeiträume sind halboffen: Eine Fahrt darf beginnen, wenn die vorige endet.

Die Fahrerzuweisung und das Eintragen als Fahrer (`POST /api/v1/rides/{id}/self-registration`, F18) nennen nur, was am Fahrer liegt: andere Fahrten und Abwesenheiten in dieser Zeit und einen anderen Fahrer in derselben Tour. Was das Fahrzeug sonst noch vorhat, wurde schon beim Planen der Fahrt gefragt. Wer sich selbst einträgt, wird mit „Du“ angesprochen und bestätigt mit „Trotzdem anmelden“.

`tour` (höchstens 60 Zeichen) fasst Fahrten eines Fahrzeugs am selben Tag zusammen. Sie dürfen sich überschneiden, außer sie haben verschiedene Fahrer. Ihre Plätze zählen zusammen: Sind gleichzeitig mehr belegt, als das Fahrzeug hat, kommt ein Hinweis mit `art` „Plätze“, der sich ebenso bestätigen lässt. Fahrer sehen die Tour.

## Pflichtangaben und Höchstlängen

Was fehlt, zu lang ist oder ein unmögliches Datum hat, lehnt der Server mit `400` und einem Satz ab, den die Oberfläche anzeigt. Die Grenzen stehen in `InputRules`, für die Eingabefelder in `frontend/src/config/inputLimits.ts`. Beim Ändern gelten sie nur für geänderte Angaben: Ältere Einträge mit längeren Texten lassen sich weiter speichern.

### Fahrten, Stammgäste, Zieladressen und Fahrzeuge

| Angabe | Pflicht | Datum |
| --- | --- | --- |
| Fahrt als Entwurf | Titel und Datum | 2020 bis 2100, auch alle Zeiten der Fahrgäste |
| veröffentlichte Fahrt | zusätzlich Fahrttyp, Abfahrt, Ziel, Fahrzeug und mindestens ein Fahrgast mit Vorname, Nachname, Abhol- und Zieladresse | wie beim Entwurf |
| Vermietung | Titel, Datum, Beginn und Fahrzeug, keine Fahrgäste | wie beim Entwurf |
| Serie | wie die Fahrt, dazu die Regel | alle Termine 2020 bis 2100 |
| Stammgast | Vorname und Nachname, die Adresse darf fehlen | |
| Zieladresse | Bezeichnung und Adresse, bei Admins auch die Initiative | |
| Fahrzeug | Kennzeichen, Bezeichnung, 1 bis 8 Plätze, Betriebsaufnahme, Initiative | Betriebsaufnahme 1990 bis 2100 |
| Wartung | letzter Termin und Ort | 2020 bis 2100 |
| Schaden | Beschreibung, Status und wann er entstanden ist | 2020 bis 2100 |
| Sperrzeit | Beginn, Ende und Grund | 2020 bis 2100 |

- Einzeilige Texte wie Namen, Adressen, Telefonnummern, Titel und Ziel haben höchstens 200 Zeichen. Bemerkungen, Hinweise, der Grund einer Wartung und die Beschreibung eines Schadens haben höchstens 1000, das Hilfsmittel und der Grund einer Sperrzeit 200 und die Tour 60.
- An einer Fahrt mit älterem Datum lassen sich auch die Zeiten dieses Tages noch ändern.

### Verwaltung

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

## Änderungsprotokoll

`GET /api/v1/admin/audit-logs` nennt zu jeder Änderung Zeitpunkt, Konto, Aktion, Art und Nummer des Eintrags und die Initiative. Bei manchen Einträgen fehlt das Konto, die Oberfläche zeigt dann „Ohne Konto“. Dafür gibt es drei Gründe:

- **System:** Die Anwendung hat selbst gehandelt, zum Beispiel bei einem Löschlauf.
- **Gelöschtes Konto:** Das Konto wurde später gelöscht. Das gilt für alle seine Einträge.
- **Unbekannter Name:** Jemand wollte sich mit einem Namen oder einer E-Mail-Adresse anmelden, zu der es kein Konto gibt (`login`, `failed`).

| Art (`entityType`) | Aktionen | Zusätzlich |
| --- | --- | --- |
| `Passenger` | `Created`, `Updated`, `Deleted` | geänderte Felder; `reason: period_without_ride`, wenn die Anwendung den Stammgast inaktiv gesetzt hat |
| `TargetAddress` | `Created`, `Updated`, `Deleted` | geänderte Felder |
| `Vehicle` | `Created`, `Updated`, `Deleted` | Bezeichnung, beim Anlegen und Löschen auch das Kennzeichen, geänderte Felder |
| `Maintenance`, `Damage` | `Created`, `Updated`, `Deleted` | Nummer des Fahrzeugs, geänderte Felder |
| `Initiative` | `Created`, `Updated`, `Deleted` | Name, geänderte Felder |
| `User`, `Driver` | `Created`, `InvitationSentAgain`, `Updated`, `DriverUpdated`, `RolesChanged`, `InitiativeAssigned`, `Deleted` | Benutzername, geänderte Felder, Rollen, Status |
| `DriverAbsence` | `Created`, `Updated`, `Deleted` | Nummer des Fahrers, Zeitraum, geänderte Felder |
| `DriverDutyTime` | `Created`, `Deleted` | Nummer des Fahrers, Wochentage und Uhrzeiten; die Nummer des Eintrags ist auch die des Fahrers |
| `SitePage`, `FooterLink` | `Created`, `Updated`, `Deleted` | Titel oder Label, geänderte Felder |
| `Retention` | `RETENTION_CLEANUP` | Anzahl je Datenart, siehe [data-retention.md](data-retention.md#ablauf) |

- `changes` nennt bei diesen Arten nur die Namen der Felder, nie den alten oder neuen Inhalt, denn das Protokoll bleibt länger als manche Daten. Stammgäste und Zieladressen stehen deshalb nur mit ihrer Nummer da.
- Bei Konten steht der Benutzername im Eintrag. Er bleibt bis zum Ende der Protokollfrist, auch wenn das Konto vorher gelöscht wird.
- Bei diesen Arten wird ein Eintrag zusammen mit der Änderung gespeichert. Scheitert er, bleibt alles, wie es war. Speichern ohne Änderung schreibt keinen. Die Ausnahme sind Löschläufe (`Retention`): Ihr Nachweis entsteht am Ende des Laufs und nicht zusammen mit der einzelnen Löschung.
- Wer im Fahrtformular als Stammgast gespeichert wird, hat denselben Eintrag `Created` wie unter `/api/v1/passengers`, bei einer Serie nur einmal.
- Was zusammen mit einem Fahrzeug oder einer Initiative gelöscht wird, hat keinen eigenen Eintrag, zum Beispiel Wartungen und Schäden. Das gilt auch für Admin-Konten, die dabei zur Initiative „Default“ wechseln. Abwesenheiten und Dienstzeiten haben auch dann keinen eigenen Eintrag, wenn das Konto des Fahrers gelöscht wird oder die Initiative wechselt.
- Ein neues Feld erscheint von selbst, zunächst unter seinem technischen Namen. Die Bezeichnung dafür steht in `FieldNames` (`AuditService`). `ChangeLogApiTests` geht alle Arten durch.
- `result` ist bei Erfolg `success`, bei einem Fehler `failed` oder `failure`, jeweils ohne feste Großschreibung. Die Oberfläche zeigt Erfolg grün, Fehler rot und alles andere gelb, zum Beispiel `retry` (Mail wird noch einmal versucht) oder `cancelled` (Löschlauf abgebrochen).
- Fahrten haben zusätzlich einen Verlauf mit Werten, siehe nächster Abschnitt.

## Mehrere Personen gleichzeitig (F13)

**Fahrten.** Jede Fahrt hat einen Stand (`version`). Wer sie ändert, schickt den Stand mit, den er gesehen hat. Hat inzwischen jemand anderes gespeichert, wird nichts überschrieben, sondern abgelehnt.

- `version` steht in jeder Antwort mit einer Fahrt und geht unverändert als `?version=…` zurück. Der Inhalt ist nur für den Server bestimmt. Das gilt für alle Aufrufe, die eine bestehende Fahrt ändern: speichern, löschen, Serie, Fahrgäste, Haken, Fahrer- und Fahrzeugzuweisung, übernehmen und abgeben.
- Der Server sperrt die Fahrt, vergleicht dann den Stand und speichert in derselben Transaktion. Von zwei gleichzeitigen Änderungen gelingt deshalb genau eine.

| Antwort | Bedeutung |
| --- | --- |
| `409` mit `inzwischenGeaendert: true` | Die Fahrt hat einen neueren Stand. `detail` ist der Hinweis für die Person. `vonDir: true` heißt: Es fehlt nur die eigene letzte Änderung, etwa nach einem Verbindungsabbruch. |
| `409` mit `ueberschneidungen` | Hinweis auf eine Überschneidung. Er kommt erst, wenn der Stand der Fahrt stimmt. |
| `428` | `version` fehlt oder ist unlesbar, meist bei einer Seite, die vor einem Update geöffnet wurde. Neu laden hilft. |

- Speichern ohne Änderung erhöht den Stand nicht und schreibt keinen Eintrag.
- Ein Haken erhöht den Stand der Fahrt nicht, damit Fahrer die Planung nicht stören. Nur wer einen Haken entfernen würde, den er nicht gesehen hat, wird abgelehnt.
- Bei einer Serie zählt zusätzlich der Stand aller Termine, die geändert oder gelöscht werden. Der Hinweis nennt diese Termine.
- Zwei Fahrer übernehmen dieselbe Fahrt: Der erste bekommt sie, der zweite einen Hinweis. Wer die Fahrt schon hat, bekommt noch einmal dieselbe Antwort.
- Wird ein Fahrzeug, ein Fahrerkonto oder ein Stammgast gelöscht, zählt das als Änderung jeder betroffenen Fahrt. Verliert eine Fahrt dabei ihren Fahrer, ist sie wieder offen. Das gilt auch für Fahrten einer anderen Initiative, aus der das Fahrzeug oder der Stammgast stammt. Ihr Eintrag im Protokoll gehört zur Initiative der Fahrt.
- Das Löschen eines Stammgasts steht immer auch selbst im Änderungsprotokoll (`Deleted`, `Passenger`), mit seiner Nummer und ohne Namen, auch wenn er in keiner Fahrt war.
- Ohne neuen Stand bleibt die nächtliche Anonymisierung. Ältere Formulare lehnt der Server hier am Fahrgast ab.
- Sperren immer in dieser Reihenfolge: Fahrten nach `id`, Stammgast, Fahrzeuge nach `id`, Serie. Wer einen Fahrer einplant, sperrt vor der Serie dessen Konto gegen Änderungen, damit es nicht gleichzeitig die Initiative wechselt. Wer ein Konto löscht, sperrt nach den Fahrten Rollen, Benutzer und Fahrer. Wer eine Mietanfrage annimmt, sperrt zuerst das Fahrzeug und dann die Anfrage. Wer eine Initiative löscht, sperrt nach den Fahrzeugen ihre Zieladressen, die Rollen, ihre Mietanfragen, ihre Konten und zuletzt die Initiative, alles einzeln nach `id`. Ist die Initiative gerade belegt, wartet das Löschen nicht, sondern gibt alles frei und beginnt von vorn, denn wer etwas Neues anlegt, braucht erst die Initiative und dann das eigene Konto. Nach zehn Sekunden gibt es auf und antwortet mit `409`. Sonst können zwei Anfragen aufeinander warten.
- Jeder Eintrag im Protokoll braucht auch das eigene Konto und die Initiative. Wer Profil, Rollen oder Initiative eines Kontos ändert, sperrt deshalb zuerst die Rollen. Bei Abwesenheiten und Dienstzeiten folgt danach das Konto des Fahrers. Wer eine Initiative ändert, sperrt zuerst das eigene Konto und dann die Initiative. Wer sein Passwort ändert, sperrt zuerst das eigene Konto und vergleicht dann noch einmal: Wurde das Passwort inzwischen ersetzt, gilt das alte als falsch. Ist die Anmeldung inzwischen ungültig, antwortet der Server mit `401`.

**Stammdaten.** Fahrgäste, Zieladressen, Fahrzeuge und Fahrer haben ebenfalls eine `version`. Wer sie mit `PUT` speichert, schickt sie im Formular mit.

- Die Antworten sind dieselben: `409` mit `inzwischenGeaendert: true`, wenn inzwischen etwas geändert wurde, und `428`, wenn `version` fehlt.
- `version` ist eine Prüfsumme über alle Angaben, die das Formular speichert (`DataVersion.cs`). So zählt auch, was die Anwendung selbst ändert, etwa wenn sie einen Fahrgast inaktiv setzt. Was nicht im Formular steht, zählt nicht, zum Beispiel die letzte Nutzung oder ein neuer Schaden.
- Bei Fahrern steht sie im Profil (`GET /api/v1/users/{id}`, `fahrer.version`), denn dort holt das Formular die Angaben. Fahrer selbst bekommen bei Fahrzeugen keine `version`.
- Die Oberfläche lädt nach einer Ablehnung den aktuellen Stand, behält die eigenen Eingaben und sagt, was sich geändert hat. Gespeichert wird erst mit dem nächsten Klick (`useOpenedEntry.ts`).
- Alle anderen Formulare prüfen das nicht. Das eigene Profil und die Benutzerverwaltung können deshalb überschreiben, was die Disposition an einem Fahrer geändert hat. Auch das Löschen von Stammdaten verlangt keine `version`.

**Verlauf.** `GET /api/v1/rides/{id}/history` zeigt Admins und Disponenten die letzten 200 Änderungen, neueste zuerst: `zeitpunkt`, `person`, `art` (`Angelegt`, `Geaendert`) und je Angabe `feld`, `alt`, `neu` und `fahrgast`. Mit `?since=<version>` kommt nur, was seit diesem Stand geschehen ist. `geaendertAm` und `geaendertVon` an der Fahrt nennen die letzte Änderung ohne Haken.

- Grundlage ist das Änderungsprotokoll. Der Verlauf reicht deshalb nur so weit zurück wie dessen Frist, siehe [data-retention.md](data-retention.md). Einträge von vor F13 fehlen, außer dem Anlegen.
- Alte und neue Werte stehen im Protokoll für Datum, Zeiten, Fahrtart, Status, Fahrzeug, Tour und Fahrer, bei einem Fahrgast nur für seine Zeiten und ob er zurückfährt, jeweils mit seiner Nummer statt des Namens. Alles andere kann etwas über Personen verraten, auch Titel, Ziel und Bemerkungen. Dort steht nur, dass es geändert wurde.
- Namen setzt der Server erst beim Lesen ein. `person` ist leer, wenn das Konto gelöscht ist.
- Einzelne Haken stehen nicht im Verlauf, nur wenn einer entfernt oder die Fahrt dadurch abgeschlossen oder wieder geöffnet wird.
- Eine neue Angabe an der Fahrt gehört in `ChangesOf` (`FahrtenEndpoints.Changes.cs`). Was dort fehlt, gilt nicht als Änderung. `RideHistoryApiTests` geht alle Angaben durch und schlägt sonst fehl.

## Mietanfragen

Gäste fragen ein Fahrzeug an, die Disposition entscheidet (F16).

| Aufruf | Wirkung |
| --- | --- |
| `POST /api/v1/rental-requests` | Anfrage stellen |
| `GET /api/v1/rental-requests/mine` | eigene Anfragen |
| `GET /api/v1/rental-requests` | alle Anfragen der Initiative, für die Disposition |
| `POST /api/v1/rental-requests/{id}/accept` | annehmen, legt die Vermietung im Kalender an |
| `POST /api/v1/rental-requests/{id}/reject` | ablehnen |

- Pflicht sind `fahrzeugId`, `von`, `bis`, `zweck`, `personenzahl` (1 bis 100), `mieter` und `telefon`. `ansprechperson` und `bemerkung` sind freiwillig. Die Bemerkung hat höchstens 600 Zeichen, weil sie mit Zweck, Personenzahl und Kontakt zur Bemerkung der Vermietung wird. Die Antwort geht an die E-Mail-Adresse des Kontos.
- **Freie Zeiten:** Der Gast gibt den genauen Zeitraum mit Uhrzeit an. Ist das Fahrzeug darin eingeplant, antwortet der Server mit `409` und nennt die belegten Zeiten. Der Rest des Tages bleibt frei. Grundlage ist dieselbe Belegung wie im Kalender. Zeiträume sind halboffen: Eine Miete darf beginnen, wenn die vorige Fahrt endet.
- Belegt ist das Fahrzeug erst mit dem Annehmen, genau für den angenommenen Zeitraum. Offene Anfragen belegen es nicht, sonst könnte jeder Gast ohne Freigabe Zeiten sperren. Mehrere Gäste können dieselbe Zeit anfragen, die Disposition wählt aus.
- Der Beginn liegt in der Zukunft und höchstens zwei Jahre voraus. Je Konto sind höchstens zehn Anfragen offen, dieselbe nur einmal.
- **Annehmen:** Vermietung und Entscheidung werden zusammen gespeichert oder gar nicht. Es gelten die Prüfungen einer Fahrt, also auch der Hinweis auf Überschneidungen mit `409` und `?confirmOverlaps=true`. Mit `fahrzeugId`, `von` und `bis` ändert die Disposition Fahrzeug und Zeitraum, ohne sie gilt, was der Gast angefragt hat. Geprüft wird der geänderte Zeitraum. Er steht danach an der Anfrage, und die Mail an den Gast nennt auch den angefragten. Mieter wird der Titel, Zweck, Personenzahl und Kontakt stehen in den Bemerkungen.
- Entschieden wird einmal. Kommt eine zweite Entscheidung, antwortet der Server mit `409`.
- **Spätere Änderungen im Kalender:** Die angenommene Anfrage übernimmt Zeitraum und Fahrzeug der Vermietung, sobald die Disposition sie im Kalender ändert. Gast und Disposition sehen also den neuen Stand. Wird die Vermietung vor ihrem Ende gelöscht, zum Entwurf oder zu einer anderen Fahrt, ist der Status `Entfallen`, und die Anfrage behält, was zuletzt geplant war. Aus einem Entwurf lässt sie sich wieder einplanen, dann ist die Anfrage wieder `Angenommen`. Eine Vermietung, die schon vorbei ist, darf aus dem Kalender gelöscht werden, die Anfrage bleibt `Angenommen`. Der Gast bekommt zu späteren Änderungen keine Mail, die Disposition gibt selbst Bescheid.
- Wird die Vermietung gelöscht, ist `fahrtId` leer. Wird das Fahrzeug gelöscht, bleibt die Anfrage ohne Fahrzeug stehen.
- **E-Mails:** Über eine neue Anfrage bekommen alle aktiven Disponenten der Initiative eine Mail, ohne Zweck und Kontaktdaten. Gibt es keine, geht sie an die Admins. Der Gast bekommt eine Mail zur Entscheidung, mit `antwort`, wenn eine angegeben ist. Die Vorlagen heißen `RentalRequestReceived`, `RentalRequestAccepted` und `RentalRequestRejected`.
- Im Änderungsprotokoll stehen nur Nummern und der Zeitraum, keine Namen, kein Zweck und keine Kontaktdaten.

Welche Angaben ein Gast machen muss, ist noch abzustimmen. Zurückziehen kann er eine Anfrage bisher nicht.

## Fahrerliste

`GET /api/v1/drivers` liefert die Fahrer, die Fahrten übernehmen können (siehe [driver-role-coupling.md](driver-role-coupling.md)). `fahrerSeit` ist der Tag, an dem der Fahrer in der Anwendung angelegt wurde, `dienstzeiten` sind seine festen Zeiten in der Woche.

- Mit `?includeInactive=true` bekommen Admins und Disponenten auch die inaktiven, mit `aktiv: false` (F04). Bei Fahrern bleibt es beim eigenen Eintrag.
- Gefiltert und sortiert wird im Browser: nach Name, Status, Verfügbarkeit an einem Tag, Dienstzeit und `fahrerSeit`. Die Verfügbarkeit ergibt sich nur aus den Abwesenheiten, nicht aus den Dienstzeiten. Wer nur einen Teil des Tages fehlt, gilt als abwesend und als verfügbar.

## Fahrerprofil durch die Disposition

`PUT /api/v1/drivers/{driverId}` ändert Telefonnummer, Straße, Postleitzahl, Ort und Bemerkung eines Fahrers (F04). Admins und Disponenten dürfen das, Disponenten nur in der eigenen Initiative. Die Anfrage braucht die `version`, siehe [Mehrere Personen gleichzeitig](#mehrere-personen-gleichzeitig-f13). Die Antwort ist der Eintrag aus `GET /api/v1/drivers`.

- Es zählt immer die ganze Anfrage: Ein leeres oder fehlendes Feld wird geleert.
- Die Höchstlängen sind dieselben wie im eigenen Profil, siehe [Verwaltung](#verwaltung). Eine neue Telefonnummer besteht nur aus Ziffern, Leerzeichen und den Zeichen + ( ) / -. Was schon gespeichert ist, darf bleiben.
- Name, Benutzername, E-Mail, Führerschein, G25, Rollen und Status gehören nicht dazu. Dafür bleibt `PUT /api/v1/users/{id}`, das nur Admins und die Person selbst dürfen.
- Es gilt für Fahrer, die auch in der Liste stehen (siehe [driver-role-coupling.md](driver-role-coupling.md)). Für alle anderen und für Fahrer einer anderen Initiative antwortet der Server mit `404`.
- Eine neue Bemerkung steht danach auch im Profil des Kontos, weil der Fahrer dort dasselbe Feld sieht.
- Im Änderungsprotokoll steht unter `DriverUpdated`, welche Felder geändert wurden, aber nicht ihr Inhalt.
- Wann ein Fahrer nicht kann, steht in den Abwesenheiten, wann er üblicherweise fährt, in den Dienstzeiten.

## Offene Fahrten selbst übernehmen

Fahrer übernehmen offene Fahrten selbst und geben sie wieder ab (F18), wenn ihre Initiative das vorsieht.

| Methode und Pfad | Zweck |
| --- | --- |
| `GET /api/v1/initiatives/{id}/settings` | `fahrerDuerfenUebernehmen` lesen, auch als Fahrer |
| `PUT /api/v1/initiatives/{id}/settings` | ändern, nur Admin und Disposition |
| `POST /api/v1/rides/{id}/self-registration` | Fahrt übernehmen |
| `DELETE /api/v1/rides/{id}/self-registration` | Fahrt abgeben |

- Die Einstellung steht an der Initiative (`Initiativen.FahrerDuerfenUebernehmen`). Vorgabe ist Ja, auch für alle Initiativen, die es vor der Einstellung schon gab. In der Oberfläche steht sie unter „Fahrerinfos“. Eine fremde Initiative beantwortet der Server mit `404`, außer für Admins.
- Ist sie aus, antworten Übernehmen und Abgeben mit `403` und dem Hinweis, dass die Disposition die Fahrten einteilt. Eingetragene Fahrer bleiben eingetragen. Die Disposition weist weiter zu.
- Die Oberfläche blendet „Anmelden“ und „Abmelden“ dann aus und nennt den Grund. Konnte sie die Einstellung nicht laden, zeigt sie die Knöpfe; es entscheidet der Server.
- Vor dem Übernehmen fragt der Server bei Überschneidungen nach, siehe [Serien und Überschneidungen](#serien-und-überschneidungen-f09).
- **E-Mails:** Der Fahrer bekommt wie bisher eine Bestätigung (`TripSelfRegistered`), wenn sie in den Systemeinstellungen eingeschaltet ist. Dazu bekommen alle aktiven Disponenten der Initiative eine Mail, wenn eine Fahrt übernommen (`RideTaken`) oder abgegeben (`RideGivenBack`) wird, außer wer sie selbst übernommen hat. Gibt es keine aktive Disposition, geht sie an die Admins. Sie nennt Fahrer, Datum, Uhrzeit und Ziel, aber keine Fahrgäste. Hat der Fahrer eine Überschneidung bestätigt, steht auch das darin, bei einer Abwesenheit ohne ihre Art.
- Andere Fahrer bekommen über eine wieder offene Fahrt noch keine Nachricht. Das gehört zu den Benachrichtigungen (F12).
- Im Änderungsprotokoll steht unter `Initiative`, wer die Einstellung wann geändert hat.

## Abwesenheiten

Fahrer und Disposition tragen ein, wann ein Fahrer nicht fahren kann (F04).

| Aufruf | Wirkung |
| --- | --- |
| `GET /api/v1/absences?driverId=&initiativeId=` | laufende und kommende Abwesenheiten, nach Beginn sortiert |
| `POST /api/v1/drivers/{driverId}/absences` | eintragen |
| `PUT /api/v1/absences/{id}` | ändern |
| `DELETE /api/v1/absences/{id}` | löschen |

- Pflicht sind `von`, `bis` und `art` (`Urlaub`, `Krank`, `Fortbildung`, `Sonstiges`).
- **Zeitraum:** Ortszeit ohne Offset, halboffen. Ein ganzer Tag endet um 00:00 Uhr des nächsten. In der Oberfläche sind die Uhrzeiten freiwillig, ohne sie gilt der ganze Tag. Der Beginn darf vorbei sein, etwa bei einer Krankheit, das Ende nicht. Ist eine Abwesenheit früher zu Ende, wird sie gelöscht. Mehr als zwei Jahre zurück oder voraus geht nicht.
- **Überschneidung:** Zwei Abwesenheiten eines Fahrers überschneiden sich nicht. Sonst antwortet der Server mit `409` und nennt den eingetragenen Zeitraum. So steht derselbe Urlaub nicht doppelt da, wenn Fahrer und Disposition ihn eintragen.
- Vergangene Abwesenheiten liefert die Liste nicht. Sie bleiben in der Datenbank, siehe [data-retention.md](data-retention.md).
- Im Änderungsprotokoll stehen unter `DriverAbsence` die Nummer des Fahrers und der Zeitraum, aber nicht die Art. Eine Krankheit gehört dort nicht hin. Beim Ändern steht dabei, welche Felder geändert wurden.

**Bei der Planung** ist eine Abwesenheit ein Hinweis, keine Sperre:

- Trägt die Disposition einen Fahrer ein, der zwischen Abfahrt und geplantem Ende abwesend ist, antwortet der Server mit `409` wie bei einer Überschneidung, bis sie es bestätigt. Das gilt für Fahrten, jeden Termin einer Serie, zusätzliche Fahrgäste, die eine Fahrt verlängern, und `PATCH /api/v1/rides/{id}/driver/{fahrerId}`. Entwürfe und Vermietungen prüft er nicht.
- Trägt sich ein Fahrer selbst in eine Fahrt ein, wird er ebenso gefragt (F18).
- In der Fahrerauswahl sind abwesende Fahrer mit Art und Zeitraum gekennzeichnet. Ohne Abfahrt zählt der ganze Tag.
- Der Kalender zeigt abwesende Fahrer: im Monat ein Zeichen, bei mehreren mit der Anzahl, in der Woche die Namen, am Tag und im Tagesdialog auch Art und Zeitraum. Ist ein Fahrer nur einen Teil des Tages abwesend, steht die Uhrzeit dabei. Weil die Liste vergangene Abwesenheiten nicht enthält, verschwinden sie auch aus dem Kalender.
- An bestehenden Fahrten ändert eine Abwesenheit nichts. Der Tagesdialog kennzeichnet sie, solange sie nicht abgeschlossen sind. Fahrer sehen das nur bei den eigenen.
- Die Oberfläche rechnet das aus der Liste der Abwesenheiten aus (`driverAbsences.ts`). Die Fahrten selbst enthalten keine Angabe dazu.

## Dienstzeiten

Fahrer und Disposition tragen ein, an welchen Wochentagen und zu welchen Zeiten ein Fahrer üblicherweise fährt (F04).

| Aufruf | Wirkung |
| --- | --- |
| `GET /api/v1/drivers/{driverId}/duty-times` | Dienstzeiten des Fahrers in der Reihenfolge der Woche |
| `POST /api/v1/drivers/{driverId}/duty-times` | dieselbe Zeit für einen oder mehrere Wochentage eintragen, die Antwort sind alle Dienstzeiten des Fahrers |
| `DELETE /api/v1/duty-times/{id}` | löschen |

- Pflicht sind `wochentage` (1 = Montag bis 7 = Sonntag), `von` und `bis` (Ortszeit, `08:00`). Beginn und Ende liegen am selben Tag. Geändert wird eine Dienstzeit, indem man sie löscht und neu einträgt.
- **Keine Sperre:** Dienstzeiten sind eine Angabe für die Planung. Fahrer können sich auch außerhalb davon in Fahrten eintragen und eingetragen werden. Einen Hinweis gibt es dabei nicht.
- **Überschneidung:** Zwei Dienstzeiten eines Fahrers am selben Wochentag überschneiden sich nicht. Sonst antwortet der Server mit `409`, nennt die eingetragene Zeit und trägt keinen der Tage ein.
- Im Änderungsprotokoll stehen unter `DriverDutyTime` die Nummer des Fahrers, die Wochentage und die Uhrzeiten.

## Sperrzeiten

In einer Sperrzeit steht ein Fahrzeug nicht zur Verfügung, zum Beispiel wegen der Werkstatt (F19).

| Aufruf | Wirkung |
| --- | --- |
| `GET /api/v1/blocked-periods` | alle Sperrzeiten der Initiative nach Beginn, auch vergangene |
| `POST /api/v1/vehicles/{fahrzeugId}/blocked-periods` | Sperrzeit eintragen |
| `PUT /api/v1/blocked-periods/{id}` | Zeitraum und Grund ändern |
| `DELETE /api/v1/blocked-periods/{id}` | Sperrzeit löschen |

- Pflicht sind `von`, `bis` und `grund` (höchstens 200 Zeichen). Zeiten sind Uhrzeiten in Deutschland wie bei den Fahrten. Ganze Tage enden um 00:00 Uhr des Folgetags. Ein Beginn in der Vergangenheit ist erlaubt, damit sich eine Sperrzeit nachtragen lässt.
- **Hinweis beim Sperren:** Ist das Fahrzeug in diesem Zeitraum schon eingeplant, antwortet der Server mit `409` und nennt die Fahrten und Vermietungen in `ueberschneidungen`, wie bei einer Überschneidung (F09). Mit `?confirmOverlaps=true` speichert er trotzdem. Die Fahrten bleiben, wie sie sind. Entwürfe, stornierte Fahrten und Fahrten, die schon vorbei sind, zählen nicht. Wer nur den Grund ändert, wird nicht noch einmal gefragt.
- **Hinweis beim Planen:** Eine Sperrzeit verhindert keine Fahrt. Fahrten, Serien, Fahrzeugzuweisung und das Annehmen einer Mietanfrage nennen sie als Hinweis und lassen sich bestätigen. Zeiträume sind halboffen: Eine Fahrt darf beginnen, wenn die Sperrzeit endet.
- **Gäste:** Eine Sperrzeit steht in `/api/v1/vehicles/occupancy` wie eine Fahrt, nur mit Fahrzeug, Beginn und Ende. Eine Mietanfrage in dieser Zeit lehnt der Server ab wie bei einem belegten Fahrzeug.
- Sperrzeiten eines Fahrzeugs dürfen sich überschneiden. Denselben Zeitraum gibt es nur einmal, ein zweites Eintragen lehnt der Server mit `409` ab.
- Eine Sperrzeit wird mit ihrem Fahrzeug gelöscht und wechselt mit ihm die Initiative.
- Im Änderungsprotokoll stehen Fahrzeug und Zeitraum (`BlockedPeriod`), nicht der Grund.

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
