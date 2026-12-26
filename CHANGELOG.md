# Änderungen

Was sich für Menschen ändert, die Bürgerbus Digital nutzen oder betreiben. Die Nummern gehören zu den Anforderungen. Jeder Pull Request ergänzt seine Zeile unter „Nächste Lieferung“. Wie eine Lieferung auf den Server kommt, steht in [docs/betrieb.md](docs/betrieb.md).

## Nächste Lieferung

### Beim Aktualisieren beachten

- Erst die neue Version holen, dann mit deren `./start.sh --backup` die Datenbank sichern, dann starten. Das `start.sh` von 1.1.0 kann nicht sichern. Die alte Version läuft bis zum Start unverändert weiter.
- Unter Linux vor dem Holen `sudo chown "$USER" docker` ausführen, sonst bricht `git` ab, siehe [Aktualisieren](docs/betrieb.md#aktualisieren).
- Das Backend ändert die Datenbank beim ersten Start, danach passt die alte Version nicht mehr dazu. Zurück auf 1.1.0 geht es mit [eigenen Befehlen](docs/betrieb.md#zurück-auf-110).
- `SEED_ADMIN_PASSWORD` in `.env` braucht mindestens 8 Zeichen, sonst startet die Anwendung nicht.
- Beispielwerte aus früheren Vorlagen werden abgelehnt. `./start.sh` sagt, welcher Wert zu ersetzen ist.
- Nach dem Update laden alle die Seite neu und melden sich einmal neu an. Bestehende Passwörter gelten weiter, aber ohne Leerzeichen davor oder dahinter.
- Ab dem ersten Start löscht die Anwendung täglich Änderungsprotokoll, Rundmails und Mitteilungen, die älter als 180 Tage sind. Die [Fristen](docs/data-retention.md) lassen sich in den Einstellungen ändern.
- Bitte die G25-Daten aller Konten einmal prüfen. Version 1.1.0 konnte sie bei jedem Speichern des Profils um einen Tag vorverlegen.
- Bitte kommende Vermietungen einmal prüfen, bei denen nur eine Uhrzeit eingetragen war. Version 1.1.0 hat auch eine „Uhrzeit bis“ als Beginn gespeichert.
- Wer die Mailvorlage „Account-Einladung“ angepasst hat, fügt dort `{{ExpirationDays}}` ein. Sonst nennt die Einladung nicht, wie lange der Link gilt.
- Anstelle des Nginx Proxy Managers gibt es jetzt Caddy oder einen eigenen Proxy, siehe [Umstieg](README.md#umstieg-einer-bestehenden-installation).

### Neu

- **F01 Konten:** Neue Konten bekommen eine Einladung per Mail und vergeben ihr Passwort selbst. Konten lassen sich inaktiv setzen. Abmelden gilt auf allen offenen Tabs. In der Mail „Passwort zurücksetzen“ steht für den Platzhalter `InitiativeName` die Initiative des Kontos. Wer das eigene Passwort im Profil ändert, bleibt auf diesem Gerät angemeldet. Ist der Server beim Laden der Seite nicht erreichbar, steht das auf der Anmeldeseite. Eine Mitteilung an eine Rolle erreicht jetzt auch alle, die noch eine zweite Rolle haben.
- **F02 Fahrgäste:** Festnetznummer, Handynummer und Hinweise stehen in eigenen Feldern, auch in der Fahrt. Ein neuer Fahrgast gehört zu der Initiative, nach der die Liste gefiltert ist. Ohne Filter wählen Admins sie aus.
- **F03 Zieladressen:** Oft gebrauchte Ziele lassen sich speichern und im Fahrtformular auswählen.
- **F04 Fahrer:** Die Disposition ändert Kontaktdaten und Bemerkung der Fahrer und filtert die Fahrerliste. Fahrer und Disposition tragen Abwesenheiten und Dienstzeiten ein. Wer abwesend ist, ist in der Planung gekennzeichnet.
- **F05 Plätze:** Die Anwendung zählt die Plätze je Abschnitt, mit Begleitpersonen, und lehnt eine Überbelegung ab. Eine Rückfahrt im Entwurf belegt erst einen Platz, wenn sie eine Uhrzeit hat. Hilfsmittel sind hervorgehoben.
- **F07 Fahrgäste einer Fahrt:** Jeder Fahrgast lässt sich einzeln hinzufügen, ändern und entfernen, die anderen bleiben, wie sie sind. Sie stehen nach Abholzeit. Die Reihenfolge lässt sich von Hand ändern, bis sich eine Abholzeit ändert oder jemand dazukommt. Wer im Entwurf nur mit einem Namen steht, bekommt ihn nicht mehr doppelt („Max Max“).
- **F08 Zeiten:** Abfahrt, Abholung, Termin und Ausstieg sind getrennt. Die Rückfahrt hat eigene Orte und Zeiten. Ändern sich Abholort oder Ziel, zieht die Rückfahrt mit, solange dort keine eigene Adresse steht. Die Endzeit ist freiwillig. Mitteilungen, Änderungsprotokoll, E-Mail-Verlauf und Initiativen zeigen die deutsche Uhrzeit statt einer um ein bis zwei Stunden früheren, und der Zeitraum einer Mitteilung verschiebt sich beim Speichern nicht mehr. Das Jahr lässt sich dort eintippen, ohne dass ein anderes daraus wird. Bitte die Gültigkeit vorhandener Mitteilungen einmal prüfen.
- **F09 Termine:** Fahrten lassen sich als Serie anlegen und ändern. Überschneidungen von Fahrzeug und Fahrer werden gemeldet, auch bei Touren. Eine neue Fahrt beginnt immer als Standardfahrt. Das Formular sagt, wenn die Fahrzeuge noch laden oder nicht geladen werden konnten, und ebenso, wenn die Fahrer oder die Stammgäste nicht geladen werden konnten. Steht eine Fahrt nach dem Speichern an einem anderen Tag oder blendet der Filter sie aus, sagt der Kalender das. Der Titel einer Standardfahrt bleibt beim Bearbeiten erhalten. Die Liste der Stammgäste schließt sich nach der Auswahl und überschreibt nicht mehr aus Versehen, was nur für diese Fahrt geändert ist. Fahrer und Stammgäste lassen sich auch mit den Pfeiltasten auswählen. Ein gewähltes Fahrzeug lässt sich wieder abwählen. Liegt bei einer Vermietung „Datum bis“ vor „Datum von“, sagt das Formular das, statt beides zu vertauschen.
- **F10 Kalender und Tagesplan:** Der Kalender lädt nur die Tage, die er zeigt. Die Woche nennt den Fahrer jeder Fahrt, der Monat endet mit der Woche seines letzten Tages. Der Tagesplan nennt alle Angaben zu jeder Fahrt und lässt sich drucken, auf Wunsch ohne personenbezogene Daten. Nach dem Blättern schlägt eine neue Fahrt immer ein Datum im gezeigten Monat vor. Eine abgeschlossene Fahrt ohne Fahrer steht nicht mehr als offen da. Eine Vermietung bis 0:00 Uhr steht nicht mehr am Folgetag. Ohne „Uhrzeit bis“ steht sie bis zum Ende des Tages da. „Meine Fahrten“ gibt es auch für die Disposition, wenn sie selbst fährt.
- **F11 Kalenderdatei:** Einzelne Fahrten und alle eigenen Fahrten ab heute lassen sich als ICS-Datei in den eigenen Kalender übernehmen. Daten von Fahrgästen stehen nicht darin.
- **F13 Mehrere Personen gleichzeitig:** Wer eine Fahrt, einen Fahrgast, eine Zieladresse, ein Fahrzeug oder unter „Fahrerinfos“ einen Fahrer speichert, überschreibt nicht unbemerkt die Änderung einer anderen Person. Der Verlauf einer Fahrt zeigt, wer was geändert hat. Ein Doppelklick verschickt eine Rundmail oder eine Mitteilung nicht mehr zweimal.
- **F14 Rechte und Löschfristen:** Jede Initiative sieht nur ihre Daten. Admins stellen ein, wie lange Daten bleiben; gelöscht wird täglich. Das Änderungsprotokoll nennt auch Änderungen an Stammdaten. Fehlgeschlagene Aktionen stehen dort rot. Wird die im Kalender gewählte Initiative gelöscht, zeigt er eine andere statt gar nichts. Impressum, Datenschutz und die übrigen Links der Anmeldeseite stehen jetzt auch unten im Menü und auf den Seiten für Passwort und Einladung.
- **F15 Smartphone und Tablet:** Kalender, Tagesplan, eigene Fahrten und Profil lassen sich mit dem Finger bedienen, ebenso Fahrgäste, Fahrzeuge, Zieladressen, Initiativen, Benutzer, Mitteilungen, E-Mail, Einstellungen, Seiten und Footer.
- **F16 Mietanfragen:** Gäste fragen ein Fahrzeug an, die Disposition nimmt an oder lehnt ab.
- **F18 Offene Fahrten:** Übernimmt ein Fahrer eine Fahrt, obwohl er in dieser Zeit schon eingeplant oder abwesend ist, fragt die Anwendung vorher nach. Dasselbe gilt, wenn die Disposition einen Fahrer zuweist. Fahrten, deren Fahrer gelöscht wurde, stehen wieder unter „Offene Fahrten“ und lassen sich übernehmen.
- **F19 Sperrzeiten:** Fahrzeuge lassen sich für einen Zeitraum sperren.
- **F20 Lesbarkeit:** Größere Schrift, stärkere Kontraste und verständliche Meldungen. Der Kilometerstand eines Fahrzeugs lässt sich auch mit Punkt eingeben (123.000); bisher wurden daraus 123 km. Dasselbe gilt für die Kosten einer Wartung (1.250 oder 1.250,50) und für die Zahlen in den Einstellungen (1.095 Tage). Wartungen und Schäden lassen sich auch am PC ohne Maus bearbeiten. In den Formularen für Fahrzeuge und Fahrgäste nennen Vorleseprogramme jedes Feld, und die Escape-Taste verwirft keine Eingaben mehr. Wer ein Fahrzeug speichert, verliert eine angefangene Wartung, einen Schaden oder eine Sperrzeit nicht mehr: Das Fenster bleibt offen und sagt, was noch fehlt. Auch auf den Seiten der Verwaltung hat jedes Feld einen Namen für Vorleseprogramme. Die Fenster für Initiativen, Benutzer, Mitteilungen, Rundmails und E-Mail-Vorlagen lassen sich mit der Tastatur und auch stark vergrößert bedienen und zeigen Fehler selbst an. Auch in Safari führt die Tab-Taste nicht mehr auf die Seite hinter einem Fenster. Das gilt auch für das Seitenmenü: Der Fokus bleibt darin, die Escape-Taste schließt es, und Vorleseprogramme nennen die aktuelle Seite. Die Seiten für Stammdaten und Verwaltung haben jetzt in beiden Designs genug Kontrast. Die Texte der Oberfläche sprechen durchgehend mit „du“ an und zählen richtig („1 Fahrt“ statt „1 Fahrten“). Gäste sehen oben rechts nur noch ihren Namen statt eines Knopfs „Profil“, der nichts tat. Vorschau und Testmail einer E-Mail-Vorlage zeigen, was gerade im Formular steht. Die Suche im Änderungsprotokoll findet auch Personen und Initiativen. „Nächste Wartung“ nennt keinen Termin mehr, wenn eine Wartung mit demselben Grund seitdem erledigt wurde. Fällige Termine sind dort farbig markiert, ab 30 Tagen vorher als „bald fällig“. Eine Vermietung, bei der nur „Uhrzeit bis“ eingetragen ist, endet jetzt zu dieser Zeit. Fehlt nach einem Update eine Datei, bleibt die Seite nicht mehr weiß: Sie lädt sich einmal neu oder sagt, was zu tun ist.

### Betrieb

- Umstieg auf .NET 10 und MariaDB 11.4.14.
- `./start.sh` richtet die Anwendung ein, aktualisiert sie, sichert die Datenbank und spielt mit `--restore` eine Sicherung wieder ein.
- Die Einstellungen zeigen Admins die laufende Version.
- Die Anwendung lädt schneller, vor allem bei langsamer Verbindung und bei Initiativen mit vielen Fahrten: Seiten und Antworten gehen komprimiert hinaus, der Kalender lädt schon während der Anmeldung. Ein eigener Proxy davor braucht dafür nichts zu tun und soll Antworten unter `/api` nicht selbst komprimieren.
- `/health/live` und `/health/ready` für einen Überwachungsdienst.
- Mails gehen nur verschlüsselt hinaus. Nach einem Ausfall von Datenbank oder Mailserver holt die Anwendung sie nach.
- Die Pipeline prüft jeden Pull Request mit Servertests, Browsertests, Abnahmeszenarien, dem Bau und Start der Container und dem Einspielen einer Sicherung. Die Ergebnisse liegen beim jeweiligen Lauf.

## 1.1.0 vom 28.07.2026

Stand vor der Weiterentwicklung.
