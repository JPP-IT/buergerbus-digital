# Änderungen

Was sich für Menschen ändert, die Bürgerbus Digital nutzen oder betreiben. Die Nummern gehören zu den Anforderungen. Jeder Pull Request ergänzt seine Zeile unter „Nächste Lieferung“. Wie eine Lieferung auf den Server kommt, steht in [docs/betrieb.md](docs/betrieb.md).

## Nächste Lieferung

### Beim Aktualisieren beachten

- Erst die neue Version holen, dann mit deren `./start.sh --backup` die Datenbank sichern, dann starten. Das `start.sh` von 1.1.0 kann nicht sichern. Die alte Version läuft bis zum Start unverändert weiter.
- Unter Linux vor dem Holen `sudo chown "$USER" docker` ausführen, sonst bricht `git` ab, siehe [Aktualisieren](docs/betrieb.md#aktualisieren).
- Das Backend ändert die Datenbank beim ersten Start, danach passt die alte Version nicht mehr dazu. Zurück auf 1.1.0 geht es mit [eigenen Befehlen](docs/betrieb.md#zurück-auf-110).
- `SEED_ADMIN_PASSWORD` in `.env` braucht mindestens 8 Zeichen, sonst startet die Anwendung nicht.
- Beispielwerte aus früheren Vorlagen werden abgelehnt. `./start.sh` sagt, welcher Wert zu ersetzen ist.
- Wer die Anwendung noch offen hat, lädt die Seite nach dem Update neu.
- Anstelle des Nginx Proxy Managers gibt es jetzt Caddy oder einen eigenen Proxy, siehe [Umstieg](README.md#umstieg-einer-bestehenden-installation).

### Neu

- **F01 Konten:** Neue Konten bekommen eine Einladung per Mail und vergeben ihr Passwort selbst. Konten lassen sich inaktiv setzen. Abmelden gilt auf allen offenen Tabs.
- **F02 Fahrgäste:** Festnetznummer, Handynummer und Hinweise stehen in eigenen Feldern, auch in der Fahrt.
- **F03 Zieladressen:** Oft gebrauchte Ziele lassen sich speichern und im Fahrtformular auswählen.
- **F05 Plätze:** Die Anwendung zählt die Plätze je Abschnitt, mit Begleitpersonen, und lehnt eine Überbelegung ab. Hilfsmittel sind hervorgehoben.
- **F07 Fahrgäste einer Fahrt:** Jeder Fahrgast lässt sich einzeln hinzufügen, ändern und entfernen, die anderen bleiben, wie sie sind. Die Reihenfolge lässt sich festlegen.
- **F08 Zeiten:** Abfahrt, Abholung, Termin und Ausstieg sind getrennt. Die Rückfahrt hat eigene Orte und Zeiten. Die Endzeit ist freiwillig.
- **F09 Termine:** Fahrten lassen sich als Serie anlegen und ändern. Überschneidungen von Fahrzeug und Fahrer werden gemeldet, auch bei Touren.
- **F10 Kalender und Tagesplan:** Der Kalender lädt nur die Tage, die er zeigt. Der Tagesplan nennt alle Angaben zu jeder Fahrt und lässt sich drucken, auf Wunsch ohne personenbezogene Daten.
- **F12 Benachrichtigungen:** Fahrer bekommen auch eine Mail, wenn ihre Fahrt abgesagt oder kurzfristig geändert wird oder sie nicht mehr eingetragen sind, bei Serien eine für alle Termine. Die Disposition erfährt, wenn eine Fahrt wieder einen Fahrer braucht. Im Profil wählt jede Person, welche dieser Mails sie bekommt. Gäste erfahren, wenn ihre angenommene Vermietung entfällt. Dringende Mails gehen vor allen anderen hinaus. Auch bei einem Neustart geht keine Mail von selbst doppelt hinaus. Ist unklar, ob eine angekommen ist, steht das unter „E-Mail“, und Admins entscheiden, ob sie noch einmal gesendet wird. Was bei Fahrten und neuen Mietanfragen nicht dringend ist, kommt höchstens einmal je Stunde, zusammen in einer Mail. Auf Wunsch kommt täglich zu einer selbst gewählten Uhrzeit eine Übersicht über das, was ansteht.
- **F13 Mehrere Personen gleichzeitig:** Niemand überschreibt unbemerkt die Änderung einer anderen Person. Der Verlauf einer Fahrt zeigt, wer was geändert hat.
- **F14 Rechte und Löschfristen:** Jede Initiative sieht nur ihre Daten. Admins stellen ein, wie lange Daten bleiben; gelöscht wird täglich. Das Änderungsprotokoll nennt auch Änderungen an Stammdaten.
- **F15 Smartphone und Tablet:** Kalender, Tagesplan, eigene Fahrten und Profil lassen sich mit dem Finger bedienen.
- **F16 Mietanfragen:** Gäste fragen ein Fahrzeug an, die Disposition nimmt an oder lehnt ab.
- **F19 Sperrzeiten:** Fahrzeuge lassen sich für einen Zeitraum sperren.
- **F20 Lesbarkeit:** Größere Schrift, stärkere Kontraste und verständliche Meldungen.

### Betrieb

- Umstieg auf .NET 10 und MariaDB 11.4.14.
- `./start.sh` richtet die Anwendung ein, aktualisiert sie, sichert die Datenbank und spielt mit `--restore` eine Sicherung wieder ein.
- Die Einstellungen zeigen Admins die laufende Version.
- `/health/live` und `/health/ready` für einen Überwachungsdienst.
- Mails gehen nur verschlüsselt hinaus. Nach einem Ausfall von Datenbank oder Mailserver holt die Anwendung sie nach.
- Die Pipeline prüft jeden Pull Request mit Servertests, Browsertests, Abnahmeszenarien, dem Bau und Start der Container und dem Einspielen einer Sicherung. Die Ergebnisse liegen beim jeweiligen Lauf.

## 1.1.0 vom 28.07.2026

Stand vor der Weiterentwicklung.
