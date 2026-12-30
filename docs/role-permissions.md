# Rollen und Rechte

Der Server prüft die Rechte bei jedem Aufruf. Die Oberfläche blendet nur aus, was die Rolle nicht braucht.

## Zwei Rollen je Konto

Ein Konto kann zwei Rollen haben. Es zählt immer die höhere: Admin, Disponent, Fahrer, Gast. Die zweite Rolle fügt Rechte hinzu und nimmt keine weg. Ein Disponent mit der Rolle Fahrer plant also weiter alle Fahrten und kann zusätzlich selbst Fahrten übernehmen. Mitteilungen und Rundmails bekommt er für beide Rollen.

Im Code wird deshalb zuerst das höchste Recht gefragt (`AuthUtils.CanManageRides` usw.), dann `AuthUtils.IsFahrer`. Alle übrigen Konten bekommen nur, was ein Gast sehen darf. Eine Prüfung auf „ist Gast“ gibt es bewusst nicht.

## Wer sieht was

| Daten | Admin, Disponent | Fahrer | Gast |
| --- | --- | --- | --- |
| Fahrten | alle, auch Entwürfe | veröffentlichte, vollständig nur die eigenen | nein (403) |
| Fahrt im Detail | ja | wie in der Liste | nein (403) |
| Verlauf einer Fahrt, `GET /api/v1/rides/{id}/history` | ja | nein (403) | nein (403) |
| Kalenderdatei einer Fahrt (F11), `GET /api/v1/rides/{id}/calendar` | ja, keine Entwürfe | nur eigene, keine Entwürfe | nein (403) |
| Kalenderdatei der eigenen Fahrten (F11), `GET /api/v1/rides/mine/calendar` | nur mit der Rolle Fahrer | ja | nein (403) |
| Fahrgast abhaken | alle Fahrten, keine Entwürfe | eigene Fahrten, keine Entwürfe | nein (403) |
| Fahrt selbst übernehmen oder abgeben (F18) | nur mit der Rolle Fahrer | wenn die Initiative es erlaubt: Standard- und Themenfahrten, keine Entwürfe, nicht nach Abschluss | nein (403) |
| Festlegen, ob Fahrer Fahrten selbst übernehmen (F18), `/api/v1/initiatives/{id}/settings` | ja, die Disposition für die eigene Initiative | nur lesen | nein (403) |
| `GET /api/v1/drivers` | alle Fahrer der Initiative, mit `?includeInactive=true` auch inaktive | nur der eigene Eintrag | nein (403) |
| Abwesenheiten der Fahrer mit der Art (F04) | alle der Initiative, eintragen, ändern und löschen | nur die eigenen, eintragen, ändern und löschen | nein (403) |
| Dienstzeiten der Fahrer (F04) | alle der Initiative, eintragen und löschen | nur die eigenen, eintragen und löschen | nein (403) |
| `GET /api/v1/vehicles` | vollständig | ohne interne Bemerkung | nur Bezeichnung, Kennzeichen und ob es aktiv ist |
| Belegung der Fahrzeuge, `GET /api/v1/vehicles/occupancy` | ja | ja | ja |
| Sperrzeiten der Fahrzeuge (F19), `GET /api/v1/blocked-periods` | ja, eintragen, ändern und löschen | nur lesen, ohne Grund | nein (403), als belegte Zeit im Kalender |
| Mietanfragen (F16) | alle der Initiative, ändern, annehmen und ablehnen | nur die eigenen, in der Oberfläche nicht angeboten | stellen, nur die eigenen sehen |
| Wartungen und Schäden | ja | nein (403) | nein (403) |
| Zieladressen (F03) | ja, die Initiative wählt nur ein Admin | nein (403) | nein (403) |
| Rundmails (F17) | senden und Verlauf sehen; Disponenten nur an die eigene Initiative und nur die der Disposition dort | nein (403) | nein (403) |
| Fahrgäste, Benutzer | ja | nein (403), eigenes Profil ja | nein (403), eigenes Profil ja |
| Telefonnummer, Anschrift und Bemerkung eines Fahrers ändern, `PUT /api/v1/drivers/{id}` (F04) | alle Fahrer der Initiative | nein (403), im eigenen Profil ja | nein (403) |
| Alle anderen Angaben fremder Profile ändern, Konten löschen | nur Admins | nein (403) | nein (403) |

Disponenten, Fahrer und Gäste sehen nur Daten ihrer Initiative, siehe [initiative-filtering.md](initiative-filtering.md).

## Was eine Fahrt enthält

Fahrer sehen alle Termine ihrer Initiative, aber Daten zu Personen nur bei eigenen Fahrten. Eine Fahrt ist die eigene, solange der Fahrer eingetragen ist. Meldet er sich ab oder trägt die Disposition jemand anderen ein, sieht er nur noch die Übersicht.

| Angabe | Admin, Disponent | Fahrer, eigene Fahrt | Fahrer, andere Fahrt |
| --- | --- | --- | --- |
| Datum, Zeiten, Art, Status, Fahrzeug | ja | ja | ja |
| Zahl der Fahrgäste | ja | ja | ja |
| Tour des Fahrzeugs | ja | ja | ja |
| Serie und ihre Regel | ja | ja | nein |
| Ist ein Fahrer eingetragen? | ja | ja | ja |
| Kann der eingetragene Fahrer nicht mehr fahren? | ja | nein | nein |
| Titel | ja | ja | nur bei Themenfahrten |
| Ziel, Bemerkung, Fahrer, angelegt von | ja | ja | nein |
| Wer die Fahrt zuletzt geändert hat und wann | ja | nein | nein |
| Name, Telefon-, Handy- und Festnetznummer, Hinweise, Abholung, Ziel und Haken der Fahrgäste | ja | ja | nein |
| Stammdaten der Fahrgäste (Wohnadresse, E-Mail, Bemerkung, Nummern und Hinweise der Fahrgastinfos) | ja | nein | nein |

- Die Tour eines Fahrzeugs (F09) sehen alle Fahrer wie den Titel einer Themenfahrt. Sie darf deshalb keine Namen enthalten.
- Ob eine fremde Fahrt zu einer Serie gehört, steht nicht in der Übersicht (`serieId`, `serie` und `serieEinzelnGeaendert` sind leer). Sonst ließen sich die Termine anderer Fahrer einander zuordnen.
- Der Titel einer Vermietung ist der Name des Mieters, das Ziel einer Rückfahrt oft eine Wohnadresse. Deshalb fehlen beide in der Übersicht. Der Titel einer Themenfahrt richtet sich an alle und darf keine Namen enthalten.
- `nurUebersicht` sagt der Oberfläche, dass Angaben fehlen. Sie lässt diese Felder weg und zeigt beim Aufklappen einer Standard- oder Themenfahrt einen Hinweis.
- Ältere Fahrten können ohne Ende gespeichert sein, weil der erste Haken es früher gelöscht hat. In der Übersicht steht dann die letzte Ankunfts- oder Abholzeit, wie sie auch der Kalender für die eigene Fahrt zeigt.
- Alte Fahrten ohne Teilstrecke haben die Abholadresse nur beim Fahrgast. Nur dann bekommt der Fahrer sie von dort.
- Die Übersicht und der Fahrgast für Fahrer nennen in `FahrtenEndpoints.Visibility.cs` jedes Feld einzeln. Wer ein Feld ergänzt, entscheidet dort, wer es sieht. Hinweise zum Fahrgast, die Fahrer brauchen, bekommen ein eigenes Feld und kommen nicht aus den Stammdaten. So stehen Handy- und Festnetznummer und die Hinweise (F02) an der Fahrt: Der Fahrtdialog übernimmt sie beim Auswählen eines Stammgasts aus den Fahrgastinfos, Änderungen dort gelten nur für diese Fahrt.

## Tagesansicht und Druck (F10)

Die Tagesansicht zeigt unter „Tagesplan“ zu jeder Fahrt alles, was die Tabelle oben erlaubt, ohne dass sie geöffnet wird. Der Druck nimmt dieselben Daten und fragt vorher, wofür das Blatt gedacht ist.

| Auswahl beim Drucken | Admin, Disponent | Fahrer | Gast |
| --- | --- | --- | --- |
| Fahrten | alle, die eines Fahrers oder die ohne Fahrer | die eigenen (vorausgewählt) oder alle, fremde nur als Übersicht | kein Tagesplan, kein Druck |
| Mit Fahrgastdaten | ja | nur eigene Fahrten | nein |
| Ohne personenbezogene Daten | ja | ja | nein |

- „Ohne personenbezogene Daten“ zeigt jede Fahrt so, wie Fahrer fremde Fahrten sehen (`withoutPersonalData` in `dayPlan.ts`). Wer der Übersicht im Server ein Feld ergänzt, prüft auch diese Stelle.
- Entwürfe werden nicht gedruckt. Bei „Alle Fahrten“ steht auf dem Blatt, wie viele es gibt.
- Die Wochenansicht nennt zu jeder Fahrt den Fahrer wie der Tagesplan (`getRideDriver` in `rideDisplayUtils.ts`): Fahrer sehen bei fremden Fahrten nur, ob jemand eingetragen ist, Gäste sehen nichts davon.
- Ist das Fahrzeug einer Fahrt in dieser Zeit gesperrt (F19), steht im Tagesplan und auf jedem Ausdruck „Fahrzeug gesperrt“, nie der Grund.
- Vor dem Drucken lädt die Oberfläche den Tag und die Sperrzeiten neu. Auf dem Blatt stehen Initiative, Auswahl und der Zeitpunkt des Stands.

## Kalenderdatei (F11)

Die Datei landet in einem Kalender, der oft bei Google, Apple oder Microsoft liegt. Sie zeigt deshalb jede Fahrt so, wie Fahrer fremde Fahrten sehen, auch für die Disposition und bei eigenen Fahrten. Wer der Übersicht (`ToOverview`) ein Feld ergänzt, gibt es noch nicht in die Datei: Das entscheidet `ToCalendarEntry`. Ein Feld mit Bezug zu Personen gehört dort nicht hinein.

## Was Gäste sehen

Gäste sehen im Kalender, wann welches Fahrzeug belegt ist, und nichts über die Fahrt dahinter. `GET /api/v1/vehicles/occupancy` liefert je Eintrag nur Fahrzeug, Beginn und Ende. Wer dort ein Feld ergänzt, zeigt es allen Gästen.

- Entwürfe, stornierte Fahrten und Fahrten ohne Fahrzeug stehen nicht darin.
- Eine Sperrzeit (F19) steht darin wie eine Fahrt. Ein Gast sieht also nur, dass das Fahrzeug belegt ist, nicht warum.
- Fehlt das geplante Ende, gilt ein Fahrzeug für die übliche Fahrtdauer aus den Einstellungen als belegt, mindestens aber bis zur letzten Ankunfts- oder Abholzeit. Bei einer Vermietung gilt es bis zum Ende des letzten Tages. Das Ende fehlt nur bei älteren Fahrten. Haken ändern die geplanten Zeiten nicht mehr.
- Die Oberfläche zeigt je Fahrzeug eine Farbe. Ein Klick auf einen Tag öffnet die Tagesansicht.

## Mietanfragen

Gäste fragen ein Fahrzeug für einen genauen Zeitraum an, in dem es frei ist (F16). Die Disposition kann ihn ändern und muss ihn freigeben, erst dann ist das Fahrzeug belegt. Den Ablauf und die Regeln beschreibt [api-structure.md](api-structure.md#mietanfragen).

- Ein Gast sieht nur die eigenen Anfragen, ihren Stand und die Nachricht der Disposition, aber nicht, wer entschieden hat.
- Ist das Fahrzeug belegt, nennt die Antwort nur die belegten Zeiten. Mehr als im Kalender erfährt ein Gast nicht.
- Weil es keine Prüfung auf „ist Gast“ gibt, nimmt der Server eine Anfrage von jedem Konto an. Die Oberfläche bietet sie nur reinen Gästen an. Wer plant, trägt eine Vermietung direkt ein.
- Kontaktdaten und Zweck einer angenommenen Anfrage stehen in den Bemerkungen der Vermietung. Fahrer sehen sie dort nicht, siehe oben.

## Neue Endpunkte

Ohne weitere Angabe verlangt jeder Pfad eine Anmeldung (`FallbackPolicy` in `Program.cs`). Das gilt auch für Pfade, die es nicht gibt: Ohne Anmeldung antworten sie mit `401`. Ein öffentlicher Endpunkt braucht `.AllowAnonymous()` und einen Eintrag in der Liste im Test `OnlyTheseEndpointsWorkWithoutLogin`.

Die Standardregel prüft nur die Anmeldung. Welche Rolle den Endpunkt nutzen darf, legt der Endpunkt selbst fest.

Jeder Endpunkt mit Anmeldung steht mit seinen Rollen in der Tabelle in `EndpointRulesApiTests`. Fehlt ein neuer Endpunkt dort, schlägt `EveryEndpointWithLoginIsInTheTable` fehl. Eine Zeile nennt die Rollen und einen gültigen Aufruf, zum Beispiel:

```csharp
new("DELETE /api/v1/vehicles/{id:int}", Planners) { Path = [of => of.VehicleAsync()] },
```

Den Rest übernehmen die Tests. Sie rufen jeden Endpunkt wirklich auf:

| Aufruf | Erwartet |
| --- | --- |
| mit jeder der vier Rollen und mit zwei Konten mit zweiter Rolle | erlaubt oder `403`, wie in der Tabelle |
| ohne Anmeldung | `401` |
| für Daten einer anderen Initiative | nur Admins, alle anderen `404`, ohne passende Rolle `403` |
| mit einer anderen Initiative in der Anfrage, zum Beispiel um ein Fahrzeug zu verschieben | nur Admins, alle anderen `403` oder `404` |

Nach jedem abgelehnten Aufruf vergleichen die Tests die ganze Datenbank mit dem Stand davor. Was eine Rolle in einer erlaubten Antwort sieht, prüfen `RoleAccessApiTests`, `RolePermissionApiTests` und `RideVisibilityApiTests`.

## Änderungen an Rollen

- Rollen werden nur zusammen mit dem Eintrag im Audit-Log gespeichert. Scheitert der Eintrag, bleibt die Rolle, wie sie war. Dasselbe gilt für neue Konten.
- Eine geänderte Rolle gilt sofort: Die betroffene Person muss sich neu anmelden. Das gilt auch für jede Änderung an Konten (anlegen, einladen, bearbeiten, löschen, Rollen, Initiative), wenn die Anfrage schon unterwegs war und nur gewartet hat (`IsStillLoggedInAsync`). Bei der eigenen Rolle bleibt die Anmeldung bestehen, die Oberfläche lädt das Profil neu. Auch ein Admin, der sein eigenes Konto in eine andere Initiative stellt, bleibt angemeldet: Die Oberfläche erneuert dabei die Anmeldung, weil der Server die Initiative daraus liest.
- Über das eigene Profil lässt sich ein deaktiviertes Fahrerprofil nicht wieder einschalten. Es wird wieder aktiv, wenn ein Admin das Konto reaktiviert oder wenn ein Admin oder Disponent die Rolle Fahrer neu vergibt (siehe [driver-role-coupling.md](driver-role-coupling.md)). Über die Schnittstelle kann ein Admin es auch einzeln einschalten, sofern das Konto aktiv ist.

## Erster Admin

Beim Start legt `SeedData` das Konto aus `SEED_ADMIN_EMAIL` nur an, wenn es noch keinen aktiven Admin gibt. Besteht das Konto schon, bekommt es in diesem Fall die Rolle Admin. Beides steht im Audit-Log mit „Ohne Konto“ als Benutzer.

Gibt es einen aktiven Admin, ändert ein Neustart nichts an Konten und Rollen. Weitere Admins werden dann in der Anwendung angelegt, nicht über `SEED_ADMIN_EMAIL`. Eine nur eingeladene Person zählt erst, wenn sie ihr Passwort gesetzt hat.

Ist das Konto aus `SEED_ADMIN_EMAIL` deaktiviert, bleibt es gesperrt. Gibt es dann keinen aktiven Admin, steht eine Warnung im Anwendungslog. Abhilfe: eine andere Adresse eintragen und neu starten.
