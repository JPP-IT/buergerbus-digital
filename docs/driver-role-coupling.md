# Kopplung von Fahrerrolle und Fahrerprofil

## Bisherige Ursache

Beim Entfernen der Rolle `Fahrer` wurde der vorhandene Fahrer-Datensatz zwar deaktiviert, die normale Fahrerlisten-Abfrage filterte jedoch nur nach `Fahrer.Aktiv`. Benutzeraktivität und die weiterhin vorhandene Fahrerrolle wurden nicht berücksichtigt. Beim erneuten Hinzufügen der Rolle wurde ein vorhandener inaktiver Datensatz nicht reaktiviert.

## Verbindliche Verfügbarkeitsregel

Ein Fahrer ist für neue Zuweisungen und normale Listen nur verfügbar, wenn alle Bedingungen erfüllt sind:

- `Fahrer.Aktiv` ist `true`.
- Der zugehörige Benutzer ist aktiv.
- Der Benutzer besitzt die Rolle `Fahrer`.
- Benutzer und Fahrt gehören zur selben Initiative.

`GET /api/v1/drivers` sowie Fahrer-Dropdowns verwenden diese Regel. Nur „Fahrerinfos“ fragt mit `?includeInactive=true` auch nach den übrigen Fahrer-Datensätzen der Initiative (F04), also auch nach Konten ohne die Rolle Fahrer; sie stehen dort als „Inaktiv“ und lassen sich nur ansehen. Der Parameter wirkt nur für Admins und Disponenten. Fahrer erhalten dort nur den eigenen Eintrag, Gäste keinen (siehe [role-permissions.md](role-permissions.md)). Bereits vorhandene `FahrerId`-Verweise in Fahrten bleiben erhalten. Einen Namen zeigt die Oberfläche nur für Personen aus dieser Liste; der Verlauf einer Fahrt nennt auch frühere Fahrer, bei gelöschten Konten „gelöschtes Konto“.

## Rollen- und Benutzerstatus

- Beim Hinzufügen der Fahrerrolle wird ein fehlender Fahrer-Datensatz einmalig erstellt; ein vorhandener Datensatz wird reaktiviert, sofern der Benutzer aktiv ist.
- Beim Entzug der Fahrerrolle wird der Fahrer-Datensatz deaktiviert, nicht gelöscht. Bestehende Fahrtzuweisungen bleiben zur fachlichen Prüfung bestehen.
- Admins und Disponenten sehen im Kalender, welche geplanten Fahrten das betrifft: Erfüllt der eingetragene Fahrer die Verfügbarkeitsregel nicht mehr, steht in der Fahrt `fahrerNichtMehrVerfuegbar: true`. Der Kalender zeigt sie dann als offen und mit „nicht mehr aktiv“ statt eines Fahrers, auch unter „Offene Fahrten“ und beim Drucken unter „Ohne Fahrer“. Fahrer bekommen das Kennzeichen nicht. Übernehmen können sie die Fahrt erst, wenn die Disposition die Zuweisung aufgehoben hat. Vermietungen und Fahrten, die vorbei, abgeschlossen oder storniert sind, haben es nicht.
- Jede Rollenänderung erhöht die `AuthVersion` und widerruft Refresh-Sessions. Bei Änderung der eigenen Rolle lädt das Frontend das Profil neu, damit Fahreraktionen sofort verschwinden.
- Bei Deaktivierung eines Benutzers wird sein Fahrer-Datensatz deaktiviert und seine Refresh-Sessions werden widerrufen. Beim Reaktivieren wird er nur dann wieder aktiviert, wenn weiterhin die Fahrerrolle besteht. Wird ein Profil gespeichert, ohne den Kontostatus zu ändern, bleibt ein deaktivierter Fahrer-Datensatz deaktiviert.
- Ein Initiativewechsel nutzt weiterhin dieselbe Fahreridentität; da die Initiative am Benutzer hängt, erscheint der Fahrer ohne Duplikat nur noch in der neuen Initiative.

## Serverseitige Absicherung

Neue Fahrerzuweisungen prüfen die Verfügbarkeitsregel und antworten bei nicht mehr verfügbaren Fahrern mit `409 Conflict`. Die Selbstanmeldung prüft dieselbe Regel und antwortet bei fehlender aktiver Fahrerberechtigung mit `403 Forbidden`, ebenso wenn die Initiative Fahrten nur von der Disposition einteilen lässt, siehe [Offene Fahrten selbst übernehmen](api-structure.md#offene-fahrten-selbst-übernehmen). Beim Anlegen und Ändern einer Fahrt gilt die Regel ebenso, auch in Entwürfen, hier mit `400 Bad Request`.

Ist der Fahrer in dieser Zeit schon eingeplant oder abwesend, ist das keine Sperre, sondern eine Rückfrage, siehe [Überschneidungen](api-structure.md#serien-und-überschneidungen-f09).

Eine veröffentlichte Fahrt behält beim Speichern ihren Fahrer und ihr Fahrzeug, auch wenn beide inzwischen nicht mehr verfügbar sind. Das gilt nicht, wenn die Fahrt schon vorbei ist und auf einen späteren Zeitpunkt in der Zukunft verschoben wird: Dann werden beide geprüft wie bei einer neuen Fahrt.

## Datenprüfung

Das Modell erzwingt bereits eine 1:1-Beziehung zwischen Benutzer und Fahrer. Es wurde keine Migration und keine destruktive Datenbereinigung ausgeführt. Für bestehende Daten sollten vor einer optionalen Bereinigung folgende Fälle als Bericht geprüft werden:

- aktiver Fahrer ohne Fahrerrolle,
- aktiver Fahrer mit inaktivem Benutzer,
- Fahrerrolle ohne Fahrer-Datensatz,
- Fahrer mit einer Initiative, die nicht zur Benutzerinitiative passt (im aktuellen Modell nicht separat speicherbar),
- mehrfache Fahrer-Datensätze pro Benutzer (durch den Unique-Fremdschlüssel modellseitig verhindert).
