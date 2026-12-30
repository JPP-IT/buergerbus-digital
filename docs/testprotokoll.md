# Testprotokoll – Bürgerbus Digital

## 1. Testlauf

| Feld      | Wert                                              |
| --------- | ------------------------------------------------- |
| Datum     | 2026-06-29                                        |
| Tester    | Philip Faber                                      |
| Branch    | develop                                           |
| Umgebung  | Lokal / Docker Development                        |
| Datenbank | MariaDB über Docker                               |
| Ergebnis  | Bestanden / Teilweise bestanden / Nicht bestanden |

---

## 2. Technische Checks

| Prüfung                   | Befehl                                        | Ergebnis | Bemerkung |
| ------------------------- | --------------------------------------------- | -------- | --------- |
| Frontend Lint             | `npm run lint`                                | ⬜       |           |
| Frontend Build            | `npm run build`                               | ⬜       |           |
| Frontend mobil            | `npm run test:mobile`                         | ⬜       | F15, Smartphone 360 px und Tablet 768 px |
| Frontend Lesbarkeit       | `npm run test:readability`                    | ⬜       | F20, hell und dunkel, 360 px und 1280 px |
| Abnahmeszenarien          | `npm run test:acceptance`                     | ✅       | Szenarien 1, 4, 5, 6 und 9 (F01, F05 bis F08), 1280 px und 360 px, lokal am 22.12.2026; dazu Stammdaten mit zwei Personen (F13), 360 px, lokal am 25.12.2026; Serie (F09), gesperrter Bus und abwesender Fahrer (F04, F18, F19) und eine Fahrt mit zwei Personen (F13), 1280 px und 360 px, lokal am 26.12.2026; Profil und Abwesenheit mit Fahrer und Disposition gleichzeitig (F04, F13), 360 px, lokal am 28.12.2026; Passwort vergessen und ändern (F01), Mitteilung je Zielgruppe, Rollenwechsel und zwei Initiativen (F14), 1280 px und 360 px, lokal am 28.12.2026 |
| Backend Build             | `dotnet build`                                | ⬜       |           |
| Docker Compose Config     | `docker compose config`                       | ⬜       |           |
| Production Compose Config | `docker compose` mit gewählter Proxy-Datei und passenden Profilen, `config --quiet` | ⬜ | |
| Production Docker Build   | `./start.sh` in der isolierten Testinstallation | ⬜       |           |

Legende:

- ✅ bestanden
- ⚠️ teilweise bestanden
- ❌ fehlgeschlagen
- ⬜ nicht getestet

---

## 3. Datenbank und Migrationen

| Prüfung                                 | Ergebnis | Bemerkung |
| --------------------------------------- | -------- | --------- |
| Datenbank startet fehlerfrei            | ⬜       |           |
| Tabelle `__EFMigrationsHistory` geprüft | ⬜       |           |
| Performance-Indizes vorhanden           | ⬜       |           |
| SeedData legt Rollen an                 | ⬜       |           |
| SeedData legt Default-Initiative an     | ⬜       |           |
| SeedData legt Admin-Benutzer an         | ⬜       |           |

Geprüfte SQL-Befehle:

```sql
SELECT * FROM __EFMigrationsHistory ORDER BY MigrationId;

SELECT COUNT(*) AS Rollen FROM Rollen;
SELECT COUNT(*) AS Initiativen FROM Initiativen;
SELECT COUNT(*) AS Benutzer FROM Benutzer;
SELECT COUNT(*) AS BenutzerRollen FROM BenutzerRollen;

SHOW INDEX FROM Fahrten;
SHOW INDEX FROM Notifications;
SHOW INDEX FROM NotificationRecipients;
```

---

## 4. Authentifizierung und Passwort

| Testfall                    | Erwartetes Ergebnis      | Ergebnis | Bemerkung |
| --------------------------- | ------------------------ | -------- | --------- |
| Login mit gültigem Admin    | Benutzer wird eingeloggt | ⬜       |           |
| Login mit falschem Passwort | Fehlermeldung erscheint  | ⬜       |           |
| Logout                      | Benutzer wird ausgeloggt | ⬜       |           |
| Geschützte Seite ohne Login | Weiterleitung zum Login  | ⬜       |           |
| Passwort vergessen          | Reset-Mail wird erzeugt  | ⬜       |           |
| Passwort-Reset-Link         | Reset-Seite öffnet sich  | ⬜       |           |
| Neues Passwort setzen       | Passwort wird geändert   | ⬜       |           |
| Login mit neuem Passwort    | Login funktioniert       | ⬜       |           |

---

## 5. Dashboard und Fahrten

| Testfall                 | Erwartetes Ergebnis                        | Ergebnis | Bemerkung |
| ------------------------ | ------------------------------------------ | -------- | --------- |
| Dashboard lädt           | Kalender/Fahrten werden angezeigt          | ⬜       |           |
| Monat/Woche/Tag wechseln | Ansicht ändert sich korrekt                | ⬜       |           |
| Neue Fahrt erstellen     | Fahrt wird gespeichert                     | ⬜       |           |
| Standardfahrt erstellen  | Pflichtfelder und Teilnehmer funktionieren | ⬜       |           |
| Themenfahrt erstellen    | Fahrt wird korrekt gespeichert             | ⬜       |           |
| Vermietung erstellen     | Fahrt wird korrekt gespeichert             | ⬜       |           |
| Fahrt bearbeiten         | Änderungen werden gespeichert              | ⬜       |           |
| Fahrt löschen/stornieren | Fahrt wird entfernt oder Status geändert   | ⬜       |           |
| Fahrzeugauswahl          | Nur passende Fahrzeuge auswählbar          | ⬜       |           |
| Fahrzeug nach regulärer Fahrt ohne Endzeit | Dasselbe Fahrzeug ist ab Startzeit plus Standarddauer wieder planbar | ⬜ | F05.1 |
| Platz nach Ausstieg | Die nächste Person kann zur selben Zeit einsteigen, auch wenn dadurch insgesamt mehr Personen als Sitze an der Fahrt teilnehmen | ⬜ | F05.2 |
| Vollbelegung bearbeiten | Volle Abschnitte lassen sich speichern, bei Überbelegung oder widersprüchlichen Zeiten bleibt die gespeicherte Fahrt unverändert | ⬜ | F05.2 |
| Begleitperson und Hilfsmittel | Eine Begleitperson belegt einen weiteren Sitz, ein Hilfsmittel ist in der Disposition sichtbar | ⬜ | F05.3 |
| Fahrt und Tagesansicht | Beginn, Ende, belegte und freie Sitzplätze sind für jeden Abschnitt sichtbar | ⬜ | F05.4 |
| Reihenfolge der Fahrgäste | Im Fahrtformular lassen sich Fahrgäste mit den Pfeilen verschieben, am Rechner auch mit der Maus ziehen; nach dem Speichern steht die Reihenfolge so im Formular, in der Tagesansicht und auf dem Ausdruck, auch beim Fahrer; ohne eigene Reihenfolge gilt die Abholzeit, ebenso wieder, sobald sich eine Abholzeit ändert oder jemand dazukommt | ⬜ | F07.3, automatisiert getestet |
| Abfahrt, Abholung und Termin getrennt | Formular und Tagesansicht zeigen Abfahrt, Abholung, Termin/Ankunft und Ausstieg mit eigener Bezeichnung | ✅ | F08.2, F08.5, lokal am 14.12.2026 |
| Fahrt ohne Endzeit | Die Fahrt lässt sich ohne Endzeit speichern; Fahrzeug und Fahrer sind bis zum geplanten Ende verplant, die Tagesansicht zeigt „Ende ca. …, geplant“ | ✅ | F08.4, lokal am 14.12.2026 |
| Widersprüchliche Zeiten | Abholung vor der Abfahrt, Termin vor der Abholung oder eine Rückfahrt vor der Ankunft werden mit verständlicher Meldung abgelehnt | ⬜ | F08.3, automatisiert getestet |
| Rückfahrt je Fahrgast | Rückfahrt mit eigenem Abholort und eigener Zeit wird gespeichert, beim Bearbeiten geladen und in der Tagesansicht für Disposition und Fahrer angezeigt | ✅ | F08.2, F08.5, lokal am 14.12.2026 |
| Rückfahrt zieht mit | Abholort oder Ziel eines Fahrgasts mit Rückfahrt ändern: Die Rückfahrt übernimmt die neue Adresse. Eine eigene Adresse der Rückfahrt bleibt, auch an einem anderen Termin der Serie und wenn zwei Personen dieselbe Fahrt ändern | ⬜ | F08, automatisiert getestet |
| Fahrt über Mitternacht | Eine Uhrzeit bis 12 Stunden nach der Abfahrt, die vor der Abfahrt liegt, gilt als Folgetag und ist im Formular und in der Tagesansicht so gekennzeichnet | ✅ | F08.7, lokal am 14.12.2026 |
| Uhrzeit tagsüber vor der Abfahrt | Fahrt 09:00–10:00 Uhr auf 13:00 Uhr verschoben, Endzeit vergessen: Das Formular meldet „Das Fahrtende muss nach der Abfahrt liegen“, der Server lehnt ab, das Fahrzeug ist nicht 21 Stunden verplant | ✅ | F08.7, lokal am 15.12.2026 |
| Fahrt ab 24 Stunden | Fahrt von 08:00 Uhr bis 08:30 Uhr am Folgetag mit Rückfahrt am Folgetag unverändert gespeichert: alle Zeiten behalten ihren Tag, „Ende am Folgetag“ ist angekreuzt | ✅ | F08.2, lokal am 15.12.2026 |
| Fahrt ohne Abfahrt und Abholung | Nur mit Termin: „Fahrt erstellen“ meldet die fehlende Abfahrt, „Entwurf speichern“ geht; der Entwurf zeigt „Keine Zeit angegeben“ statt 00:00 Uhr und verplant kein Fahrzeug | ✅ | F08.3, lokal am 15.12.2026 |
| Zeitumstellung 28.03.2027 | 02:00 bis 02:59 Uhr werden abgelehnt, Dauern zählen in echter Zeit | ⬜ | F08.7, automatisiert getestet |
| Wöchentliche Serie anlegen | Wiederholung „Wöchentlich“ an zwei Wochentagen mit Anzahl oder Enddatum: Das Formular zeigt die Termine vorab, jeder Termin erscheint als eigene Fahrt mit „Serie“ | ⬜ | F09.1, F09.2, automatisiert getestet |
| Termin einer Serie ändern | „Nur diesen Termin“ ändert nur ihn und markiert ihn als einzeln geändert (ein anderer Fahrer allein nicht); „Diesen und alle folgenden“ übernimmt nur die geänderten Angaben, auch je Fahrgast, entfernte Fahrgäste kommen nicht zurück, eigene Fahrer bleiben; abgeschlossene und abgehakte Termine bleiben; nach dem Speichern steht über dem Kalender, wie viele Termine unverändert blieben | ⬜ | F09.3, automatisiert getestet |
| Serie löschen | Ein Termin, dieser und die folgenden oder die ganze Serie; abgeschlossene und abgehakte Termine bleiben, bei der ganzen Serie auch vergangene | ⬜ | F09.3, automatisiert getestet |
| Überschneidung als Hinweis | Fahrzeug oder Fahrer doppelt verplant: Der Dialog zeigt den Hinweis mit der anderen Fahrt, „Trotzdem speichern“ speichert; bei Serien je Termin | ⬜ | F09.4, automatisiert getestet |
| Fahrzeugtour | Zwei Fahrten derselben Tour mit demselben Fahrzeug am selben Tag überschneiden sich ohne Hinweis, außer mit verschiedenen Fahrern oder wenn zusammen mehr Plätze belegt sind, als das Fahrzeug hat | ⬜ | F09.5, automatisiert getestet |
| Fahrt nach dem Speichern nicht im Bild | Fahrt auf einen anderen Tag gelegt: Der Kalender nennt nach dem Speichern den neuen Tag. Unter „Offene Fahrten“ eine Fahrt mit Fahrer oder einen Entwurf gespeichert: Der Kalender sagt, dass der Filter sie nicht zeigt. Dasselbe gilt für den ersten Termin einer neuen Serie | ⬜ | F09, automatisiert getestet |
| Fahrtformular während des Speicherns geschlossen | Lehnt der Server ab, steht über dem Kalender, welche Fahrt nicht gespeichert ist und warum | ⬜ | F09, automatisiert getestet |
| Neuer Stammgast | Wer mit einer Fahrt als Stammgast gespeichert wird, steht im nächsten Fahrtformular gleich in den Vorschlägen | ⬜ | F09, automatisiert getestet |
| Zwei Personen bearbeiten dieselbe Fahrt | Die zweite Speicherung überschreibt nichts: Der Dialog sagt, dass die Fahrt inzwischen geändert wurde, und zeigt, wer was geändert hat; „Aktuellen Stand laden“ behält die eigenen Eingaben und nennt doppelt geänderte Angaben | ⬜ | F13.1, F13.2, automatisiert getestet |
| Zwei Personen bearbeiten denselben Fahrgast, dieselbe Zieladresse, dasselbe Fahrzeug oder unter „Fahrerinfos“ denselben Fahrer | Die zweite Speicherung überschreibt nichts: Das Formular lädt den aktuellen Stand, behält die eigenen Eingaben und nennt, was sich geändert hat. Erst der nächste Klick speichert | ⬜ | F13, automatisiert getestet |
| Fahrzeug oder Stammgast löschen, obwohl noch Fahrten geplant sind | Die Anwendung nennt nach „Löschen“ die Zahl der Fahrten und Vermietungen und was aus ihnen wird; „Abbrechen“ ändert nichts, „Trotzdem löschen“ löscht; Fahrten, die vorbei, abgeschlossen oder storniert sind, zählen nicht | ⬜ | F13, automatisiert getestet |
| Ein Fahrer ändert sein Profil oder eine Abwesenheit, während die Disposition oder ein Admin dasselbe geöffnet hat | Wer später speichert, überschreibt nichts: Das Formular nennt, was sich geändert hat, und behält die eigenen Eingaben. Ein inzwischen gesperrtes Konto bleibt gesperrt | ⬜ | F13, automatisiert getestet |
| Zwei Fahrer übernehmen dieselbe Fahrt | Der erste bekommt sie, der zweite liest, dass sie schon jemand anderes übernommen hat | ⬜ | F13, automatisiert getestet |
| Fahrer übernimmt zwei Fahrten zur selben Zeit | Ist der Fahrer in dieser Zeit schon eingeplant oder abwesend, fragt der Tagesdialog nach und nennt den Zeitraum; „Trotzdem anmelden“ übernimmt die Fahrt, „Abbrechen“ ändert nichts; beide Knöpfe sind auch mit großer Schrift am Handy zu erreichen; wer den Tag schließt, bevor die Antwort da ist, liest im Kalender, dass die Fahrt nicht übernommen ist | ⬜ | F18, automatisiert getestet |
| Offene Fahrten selbst übernehmen, ein und aus | Unter „Fahrerinfos“ den Haken entfernen: Fahrer sehen kein „Anmelden“ und „Abmelden“ mehr, dafür den Hinweis auf die Disposition; mit Haken geht beides wieder; eine andere Initiative bleibt unverändert | ⬜ | F18, automatisiert getestet |
| Mail an die Disposition | Übernimmt ein Fahrer eine Fahrt von morgen, bekommt jede aktive Disposition der Initiative sofort eine Mail mit Fahrer, Datum und Uhrzeit, ohne Ziel und Fahrgäste; eine bestätigte Überschneidung steht darin. Gibt er sie ab, kommt genau eine Mail „Fahrer gesucht“. Wer im Profil „Übernommene Fahrten“ abwählt, bekommt die erste nicht mehr | ⬜ | F18, automatisiert getestet |
| Verlauf einer Fahrt | Admin und Disponent sehen im Tagesdialog die letzte Änderung mit Person und Zeitpunkt und über „Verlauf anzeigen“ alle Änderungen; Fahrer und Gäste sehen beides nicht | ⬜ | F13, automatisiert getestet |
| Kalender lädt nur, was er zeigt | Monat, Woche und Tag fragen beim Server genau ihre sichtbaren Tage ab; beim Blättern steht bei einer langsamen Verbindung „Kalender wird geladen …“, nicht „keine Fahrt“; eine Vermietung über mehrere Tage steht an jedem davon | ⬜ | F10.4, automatisiert getestet |
| Fahrer in der Woche | Die Woche nennt unter jeder Fahrt den Fahrer, am Handy sonst „noch keiner“, am Bildschirm „Ohne Fahrer“; Fahrer sehen bei fremden Fahrten nur „eingetragen“ bzw. „Mit Fahrer“, Gäste nichts davon; bei Vermietungen steht kein Fahrer | ⬜ | F10, automatisiert getestet |
| Fahrer nicht mehr aktiv | Das Konto eines eingeteilten Fahrers inaktiv setzen oder ihm die Rolle „Fahrer“ nehmen: Seine geplanten Fahrten behalten ihn, stehen bei der Disposition im Kalender und im Tagesplan aber als offen mit „nicht mehr aktiv“ und unter „Offene Fahrten“; Fahrer sehen dort weiter nur „eingetragen“ | ⬜ | F18, automatisiert getestet |
| Viele Fahrten an einem Tag | Am Bildschirm zeigt die Woche bis zu acht Fahrten je Tag, der Monat drei; für den Rest steht dort, wie viele es sind und wie viele davon offen („+3 weitere, 2 offen“); ein Klick auf den Tag zeigt alle; am Handy stehen in der Woche alle Fahrten | ⬜ | F10, automatisiert getestet |
| Wochen im Monat | Der Monat endet mit der Woche seines letzten Tages: Februar 2027 hat vier Wochen, Januar 2027 fünf, Mai 2027 sechs | ⬜ | F10, automatisiert getestet |
| Eigene Fahrten der Disposition | Wer disponiert und selbst fährt, findet die eigenen Fahrten unter „Meine Fahrten“, auch wenn jemand anderes genauso heißt | ⬜ | F10, automatisiert getestet |
| Tagesansicht | Unter „Tagesplan“ stehen zu jeder Fahrt Zeit, Art, Fahrer, Fahrzeug, Fahrgäste mit Einstieg, Ausstieg und Rückfahrt, ohne sie zu öffnen, auch bei 360 px Breite; Fahrer sehen bei fremden Fahrten nur die Übersicht, Gäste nur die Belegung | ⬜ | F10.1, automatisiert getestet |
| Tagesplan drucken | Auf dem Papier stehen nur die gewählten Fahrten, keine Knöpfe und keine Entwürfe; „Ohne personenbezogene Daten“ lässt Namen, Adressen, Telefonnummern und Bemerkungen weg; Fahrer drucken ihre eigenen Fahrten | ⬜ | F10.2, automatisiert getestet |
| Ausdruck auf Papier | Ein Tag mit vielen Fahrten auf einem echten Drucker: Seitenumbrüche, Schriftgröße und Kästchen zum Abhaken sind brauchbar | ⬜ | F10.2, manuell |
| Mail bei Absage und Fahrerwechsel | Eine Fahrt mit Fahrer löschen, zum Entwurf machen oder den Fahrer austragen: Der bisherige Fahrer bekommt eine Mail, die Disposition erfährt, wenn die Fahrt wieder offen ist; bei einer Serie kommt je Person eine Mail für alle Termine. Beginnt die Fahrt später als in 48 Stunden, kommt die Mail erst nach einer Stunde | ⬜ | F12.2, automatisiert getestet |
| Mail bei kurzfristiger Änderung | Eine Fahrt von morgen ändern oder dort einen Fahrgast hinzufügen: Der Fahrer bekommt „Kurzfristig geändert“, ohne Namen, Nummern oder Hinweise von Fahrgästen | ⬜ | F12.2, automatisiert getestet |
| E-Mails im Profil wählen | Im Profil unter „E-Mails“ eine Art abwählen, abmelden und neu anmelden: Die Auswahl ist noch da; als Fahrer stehen dort nur Mails für Fahrer, als Disponent nur die der Disposition | ⬜ | F12.3, automatisiert getestet |
| Dringende E-Mails zuerst | Eine Rundmail an mehr als 100 Empfänger senden und gleich danach eine Fahrt von morgen löschen: Die Absage an den Fahrer kommt vor den Rundmails an, die noch warten | ⬜ | F12.5, automatisiert getestet |
| Abgewählte E-Mails kommen nicht | Als Fahrer im Profil „Absagen“ abwählen, dann eine eigene Fahrt löschen lassen: Es kommt keine Mail, auch nicht nach einer Stunde; eine neue Fahrt meldet sich weiterhin | ⬜ | F12.4, automatisiert getestet |
| Sammelmail | Bei einem Fahrer in kurzer Zeit eine Fahrt in zwei Wochen anlegen, eine zweite ändern und eine dritte löschen: Nach einer Stunde kommt eine Mail mit drei Meldungen, die Absage zuerst; eine Fahrt von morgen meldet sich sofort | ⬜ | F12.6, automatisiert getestet |
| Tagesübersicht | Im Profil unter „E-Mails“ die Tagesübersicht einschalten und eine Uhrzeit in wenigen Minuten wählen: Zu dieser Zeit kommt eine Mail, vormittags über denselben Tag, ab 12 Uhr über den nächsten; Fahrer sehen ihre Fahrten, die Disposition alle Fahrten der Initiative und offene Mietanfragen; ist an dem Tag nichts geplant und wartet keine Mietanfrage, kommt keine | ⬜ | F12.7, automatisiert getestet |
| Zurückgenommene Änderung | Die Uhrzeit einer Fahrt in zwei Wochen ändern und gleich wieder zurückstellen: Der Fahrer bekommt dazu keine Mail | ⬜ | F12.6, automatisiert getestet |
| Neustart während einer Rundmail | Eine Rundmail an mehr als 100 Empfänger senden und das Backend dabei neu starten: Danach geht der Rest hinaus, und niemand bekommt sie zweimal; wurde eine Mail mitten im Versand abgebrochen, steht sie nach etwa 5 Minuten unter „E-Mail“ auf „Fehler“ mit „Unklar, ob die E-Mail angekommen ist“ | ⬜ | F12.9, automatisiert getestet |
| Dringende E-Mail während einer Rundmail | Eine Rundmail an mehr als 100 Empfänger senden, warten, bis das Minutenlimit erreicht ist, und eine Fahrt von morgen löschen: Die Absage ist nach höchstens 2 Minuten beim Fahrer, und je Minute gehen nicht mehr Mails hinaus, als unter „E-Mail“ bei „Rate Limit“ steht | ⬜ | F12.9, automatisiert getestet |
| Rundmail der Disposition | Als Disponent unter „Rundmail“ „Einzelne Personen“ wählen: Es stehen nur Personen der eigenen Initiative da; nur die gewählten bekommen die Mail, je einmal; unter „Gesendete Rundmails“ steht sie mit Empfängern und Stand, Rundmails der Admins und anderer Initiativen fehlen dort | ⬜ | F17.2, automatisiert getestet |
| Rundmail an Einzelne, nach Namen gesucht | Unter „Einzelne Personen“ nach Vor- oder Nachname suchen, auch „Nachname, Vorname“, und mehr als 30 Personen wählen: Gefunden wird, wer so heißt, dahinter steht der Benutzername, nirgends eine ganze E-Mail-Adresse; die Zusammenfassung nennt alle Gewählten | ⬜ | F17, automatisiert getestet |
| Rundmail am Handy doppelt angetippt | Am Handy zweimal schnell auf „Versand vorbereiten“ tippen: Die Zusammenfassung geht auf, gesendet wird erst nach einem weiteren Tippen auf „Jetzt senden“ | ⬜ | F17, automatisiert getestet |
| Rundmail an eine Person erneut senden | Als Admin unter „E-Mail“ bei einer gescheiterten Mail einer Rundmail auf „Erneut senden“ klicken und unter „Rundmail“ die Einzelheiten öffnen: Die Person wartet wieder, bis die Mail hinaus ist | ⬜ | F17, automatisiert getestet |
| Mail an ein inzwischen gesperrtes Konto | Den Mailserver abschalten, einem Fahrer eine Fahrt von morgen geben, sein Konto sperren und den Mailserver wieder einschalten: Der Fahrer bekommt nichts, unter „E-Mail“ steht die Mail auf „Fehler“ mit „Das Konto ist gesperrt oder gelöscht“; „Erneut senden“ nennt denselben Grund, nach dem Entsperren geht sie hinaus | ⬜ | F12, automatisiert getestet |
| Rundmail ohne klare Auswahl | „Versand vorbereiten“ ohne Auswahl, ohne Rolle oder ohne Person: Es steht da, was fehlt, und es geht keine Mail hinaus; wird eine gewählte Person vor dem Senden gesperrt, bekommt niemand die Mail, und die Person fehlt danach in der Auswahl | ⬜ | F17.2, automatisiert getestet |
| Rundmail im Funkloch | „Jetzt senden“, während die Verbindung abbricht, und es danach noch einmal versuchen: Jede Person bekommt die Mail einmal | ⬜ | F17.2, automatisiert getestet |
| Rundmail an viele | Eine Rundmail an alle senden, am besten an mehr als 1.000 Empfänger: Nach höchstens 5 Sekunden steht da, an wie viele sie eingereiht ist; das Änderungsprotokoll hat dazu einen Eintrag; unter „Gesendete Rundmails“ steigt die Zahl der gesendeten Mails, wenn man auf „Aktualisieren“ klickt | ⬜ | F17.4, automatisiert getestet |
| Mietanfrage stellen | Ein Gast fragt ein Fahrzeug für einen genauen Zeitraum an; das Formular zeigt, wann es an diesem Tag belegt ist, und lässt sich bei einer Überschneidung nicht absenden, der Rest des Tages bleibt frei; die Disposition bekommt eine E-Mail, seit F12.6 bei einem Beginn in mehr als 48 Stunden erst nach einer Stunde | ✅ | F16.1, F16.2, lokal am 22.12.2026, automatisiert getestet |
| Mietanfrage annehmen | Die Vermietung steht mit Mieter, Zweck und Kontakt im Kalender, der Gast bekommt eine E-Mail mit der Nachricht und sieht den Stand unter „Meine Mietanfragen“; das Fahrzeug ist genau für diesen Zeitraum belegt | ✅ | F16.3, lokal am 22.12.2026, automatisiert getestet |
| Zeitraum einer Mietanfrage ändern | Die Disposition ändert beim Annehmen Fahrzeug oder Zeitraum; geprüft und eingetragen wird der neue, die E-Mail an den Gast nennt auch den angefragten | ✅ | F16.3, lokal am 22.12.2026, automatisiert getestet |
| Angenommene Vermietung im Kalender ändern | Gast und Disposition sehen unter den Mietanfragen den neuen Zeitraum und das neue Fahrzeug; wird die Vermietung gelöscht oder zum Entwurf, steht dort „Entfallen“ | ⬜ | F16.3, automatisiert getestet |
| Angenommene Vermietung löschen | Der Gast bekommt eine E-Mail, dass seine Vermietung nicht mehr stattfindet, mit Fahrzeug und Zeitraum; ebenso, wenn sie zum Entwurf wird | ⬜ | F12.2, F16.3, automatisiert getestet |
| Mietanfrage ablehnen | Im Kalender ändert sich nichts, der Gast bekommt eine E-Mail mit der Begründung | ⬜ | F16.3, automatisiert getestet |
| Mietanfrage auf belegtem Fahrzeug annehmen | Ist das Fahrzeug inzwischen verplant, zeigt der Dialog die andere Fahrt; „Trotzdem annehmen“ trägt die Vermietung ein | ⬜ | F16.3, automatisiert getestet |
| Mietanfragen je Rolle | Gäste sehen nur die eigenen Anfragen, Disponenten die ihrer Initiative; Fahrer haben den Menüpunkt nicht | ⬜ | F16.3, automatisiert getestet |
| Fahrzeug sperren | Unter Fahrzeuginfos › Sperrzeiten trägt die Disposition Zeitraum und Grund ein, ganztägig oder mit Uhrzeiten, und kann sie ändern und löschen | ⬜ | F19.1, automatisiert getestet |
| Fahrzeug mit geplanten Fahrten sperren | Der Dialog nennt die Fahrten und Vermietungen im Zeitraum, „Trotzdem speichern“ trägt die Sperrzeit ein; die Fahrten bleiben und sind im Tagesdialog, im Tagesplan und auf dem Ausdruck mit „Fahrzeug gesperrt“ gekennzeichnet | ⬜ | F19.1, F19.2, automatisiert getestet |
| Gesperrtes Fahrzeug im Kalender | Monat, Woche, Tag und Tagesdialog zeigen das gesperrte Fahrzeug, die Disposition sieht auch den Grund, Fahrer nur die Zeit; Gäste sehen es als belegt | ⬜ | F19.2, automatisiert getestet |
| Gesperrtes Fahrzeug auswählen | In Fahrt, Vermietung und beim Annehmen einer Mietanfrage steht am Fahrzeug „gesperrt“ oder „zeitweise gesperrt“, darunter Zeitraum und Grund; beim Speichern kommt der Hinweis „Mögliche Überschneidung“ | ⬜ | F19.2, automatisiert getestet |
| Zieladressen verwalten | Unter „Zieladressen“ (Menü, unter „Fahrgastinfos“) lassen sich Einträge anlegen, bearbeiten und löschen, durchsuchen und nach Bezeichnung von A-Z und Z-A sortieren | ⬜ | F03.2, automatisiert getestet |
| Zieladressen je Rolle | Disponenten sehen nur die Einträge ihrer Initiative; Admins sehen alle, filtern nach Initiative und wählen sie beim Speichern; Fahrer und Gäste haben den Menüpunkt nicht | ⬜ | F03.2, automatisiert getestet |
| Zieladresse im Fahrtformular wählen | In Standard- und Themenfahrt schlägt das Feld „Zieladresse“ (und bei einer Rückfahrt Abholort und Ziel) die Zieladressen der Initiative vor; ein Vorschlag trägt die Adresse ein, jede andere Adresse lässt sich weiter von Hand eintippen | ⬜ | F03.3, automatisiert getestet |
| Zieladresse später ändern oder löschen | Bestehende Fahrten, auch vergangene, behalten ihre Adresse und ihren Verlauf und lassen sich weiter bearbeiten | ⬜ | F03.5, automatisiert getestet |
| Keine Adressen aus dem Gerät | In Namens-, Adress- und Telefonfeldern (Fahrt, Fahrgast, Zieladresse, Profil, Mietanfrage, neuer Benutzer) bietet der Browser weder gespeicherte Personen und Adressen noch frühere Eingaben an; auf dem Handy mit eigener gespeicherter Adresse prüfen | ⬜ | F03.4, automatisiert getestet; in Chrome und Edge am PC gemessen; Safari und Firefox offen |
| Teilnehmer abhaken       | Status wird gespeichert                    | ⬜       |           |
| Tag schließen, bevor ein Haken gespeichert ist | Klappt das Speichern nicht, steht über dem Kalender, bei welchem Fahrgast der Haken fehlt | ⬜ | F15, automatisiert getestet |
| Temporäre Teilnehmer     | Werden korrekt gespeichert                 | ⬜       |           |

Die Belegung wechselt bei Abholung und Ausstieg. Ein Sitz ist ab der Abholung belegt, bis zum Ausstieg oder Termin; fehlen beide, bis zur Rückfahrt beziehungsweise bis zum Ende der Fahrt. Zwischen Termin und Rückfahrt ist der Sitz frei. Begleitpersonen belegen während derselben Zeit je einen zusätzlichen Sitz. Hilfsmittel erscheinen als Hinweise für die Planung.

Zeitarten (F08): Die Abfahrt ist der Beginn der Fahrt, die Abholung die Zeit je Person, der Termin die feste Ankunft am Ziel und der Ausstieg das Ende der Hinfahrt. Die Endzeit ist optional. Ohne sie gilt als geplantes Ende der spätere Zeitpunkt aus Abfahrt plus Standardfahrtdauer und dem letzten Ausstieg, Termin oder Ende der Rückfahrt; eine Person ohne Ausstieg und Termin fährt die Standarddauer ab ihrer Abholung. Bis zum geplanten Ende sind Fahrzeug und Fahrer verplant, auch während der Wartezeit vor einer Rückfahrt.

Alle Zeiten sind Ortszeit Europe/Berlin. Eine Uhrzeit vor der Abfahrt gilt als Folgetag, wenn sie damit höchstens 12 Stunden nach der Abfahrt liegt (Fahrt über Mitternacht); sonst bleibt sie am Fahrtdatum und das Formular meldet den Widerspruch. Den Tag einer Zeit kann man im Formular ausdrücklich wählen („Ende am Folgetag“, bei Fahrten über Mitternacht auch je Fahrgast); gespeicherte Tage bleiben beim Bearbeiten erhalten, auch bei Fahrten ab 24 Stunden. Eine Fahrt (außer Vermietungen) endet spätestens am Folgetag. Ohne Abfahrt und ohne Abholzeit lässt sich eine Fahrt nur als Entwurf speichern; der Server legt ihn um 00:00 Uhr des Fahrtdatums ab, die Oberfläche zeigt ihn ohne Uhrzeit, und Entwürfe verplanen weder Fahrzeug noch Fahrer. Dauern zählen in echter Zeit: Am 28.03.2027 sind 01:30 Uhr plus 60 Minuten 03:30 Uhr, Zeiten zwischen 02:00 und 02:59 Uhr werden abgelehnt. Zeiten in der doppelten Stunde am 31.10.2027 gelten als Winterzeit.

Serien (F09): Jeder Termin einer Serie ist eine eigene Fahrt. Die Regel (täglich, wöchentlich an gewählten Tagen oder monatlich, mit Abstand und Ende nach Datum oder Anzahl, 2 bis 366 Termine) lässt sich nachträglich nicht ändern; dafür die folgenden Termine löschen und neu anlegen. Eine Überschneidung von Fahrzeug oder Fahrer, auch mit einer Vermietung, hält das Speichern nur an, bis sie bestätigt ist. Fahrten derselben Tour teilen sich ihr Fahrzeug und seine Plätze; sind gleichzeitig zu viele belegt, gibt es einen Hinweis wie bei einer Überschneidung.

Mit einer lokalen MariaDB und den unter „Tests“ in der [README](../README.md) beschriebenen Umgebungsvariablen lassen sich die Rechenregeln und die API gezielt prüfen.

```powershell
dotnet test backend/BuergerbusAPI.sln --configuration Release --filter "FullyQualifiedName~RideOccupancy|FullyQualifiedName~RideTime|FullyQualifiedName~RideSeries|FullyQualifiedName~RideOverlap|FullyQualifiedName~MariaDbSmokeTests"
```

Die Zeitregeln im Frontend prüfen Tests mit Node, unabhängig von der Zeitzone des Rechners:

```powershell
cd frontend; npm run test:ride-time
```

In der CI ist MariaDB Pflicht. Die Tests prüfen unter anderem das Speichern und Bearbeiten von Fahrten, die Anzeige im API-Kalender, den Fahrzeugwechsel und eine Verringerung der Fahrzeugkapazität.

### Kalenderexport (F11)

| Testfall | Erwartetes Ergebnis | Ergebnis | Bemerkung |
| -------- | ------------------- | -------- | --------- |
| Eigene Fahrten in den Kalender | „Meine Fahrten in den Kalender“ über dem Kalender speichert eine Datei mit allen eigenen Fahrten ab heute, ohne Entwürfe und abgesagte Fahrten; gibt es keine, steht das dort und es wird nichts gespeichert | ✅ | F11.1, lokal am 23.12.2026, automatisiert getestet |
| Einzelne Fahrt in den Kalender | Im Tagesdialog speichert „In den Kalender“ genau diese Fahrt; Disponenten haben den Knopf bei jeder festen Fahrt, Fahrer nur bei den eigenen, Gäste gar nicht | ✅ | F11.1, lokal am 23.12.2026, automatisiert getestet |
| Kalenderdatei je Rolle und Initiative | Der Server lehnt fremde Fahrten für Fahrer, Fahrten anderer Initiativen (außer für Admins), Entwürfe und abgesagte Fahrten ab, auch wenn der Knopf umgangen wird; wer plant und fährt, bekommt über „Meine Fahrten in den Kalender“ nur die eigenen | ⬜ | F11.2, automatisiert getestet |
| Keine personenbezogenen Daten | In der Datei stehen Zeiten, Fahrzeug, Tour, Zahl der Fahrgäste und bei Themenfahrten der Titel, aber keine Namen, Telefonnummern, Adressen, Ziele, Hinweise oder Bemerkungen | ⬜ | F11.2, automatisiert getestet |
| Ortszeit in der Kalenderdatei | Sommer, Winter, beide Tage der Zeitumstellung, Fahrten über Mitternacht und Fahrten ohne Endzeit haben die Uhrzeit aus Bürgerbus Digital; ein geschätztes Ende ist so gekennzeichnet | ⬜ | F11.2, automatisiert getestet |
| Sonderzeichen in der Kalenderdatei | Umlaute, Komma, Semikolon, umgekehrter Schrägstrich, Zeilenumbruch, Emoji und lange Titel kommen unverändert an | ⬜ | F11.2, automatisiert getestet |

Die Tests lesen die Datei mit einem eigenen, strengen Leser nach RFC 5545. Ob ein echter Kalender sie annimmt, zeigt nur der Import auf den Geräten.

**Import auf echten Geräten (F11.2, manuell).** Die Beispieldateien mit erfundenen Terminen liegen in [`docs/kalenderimport`](kalenderimport). Das Gerät muss auf die Zeitzone Berlin eingestellt sein. Wo sich ein Kalender wählen lässt, kommen die Termine am besten in einen eigenen Kalender „Test“, der sich danach als Ganzes löschen lässt; sonst danach die Termine „Bürgerbus: Test …“ einzeln löschen.

| Gerät | Schritt | Bemerkung (Datum, Gerät, Version, App) |
| ----- | ------- | -------------------------------------- |
| iPhone | Datei an sich selbst mailen, in der App „Mail“ auf den Anhang tippen und alle Termine hinzufügen | |
| Android | Datei auf dem Smartphone speichern, antippen, mit dem Kalender öffnen und übernehmen. Geht das nicht: am Computer unter [calendar.google.com](https://calendar.google.com) › Einstellungen › „Importieren & Exportieren“ importieren und auf dem Smartphone nachsehen | |
| Outlook | Klassisches Outlook: Datei › „Öffnen und exportieren“ › „Importieren/Exportieren“ › iCalendar-Datei (.ics), dann „Importieren“; die Termine kommen in den vorhandenen Kalender. Outlook im Web und neues Outlook: Kalender › „Kalender hinzufügen“ › „Aus Datei hochladen“; das neue Outlook kann das laut Microsoft nur mit Microsoft-365-Konten | |

Zuerst `test-termine.ics` übernehmen (Test 1 bis 6), dann `test-einzeltermin.ics` (Test 7). Erst wenn Test 7 abgehakt ist, `test-einzeltermin-geaendert.ics` übernehmen: Sie verschiebt denselben Termin. Vor jedem Titel steht „Bürgerbus: “.

| Termin | Erwarteter Tag und Uhrzeit | iPhone | Android | Outlook | Bemerkung |
| ------ | -------------------------- | ------ | ------- | ------- | --------- |
| Test 1 Winter | Mo., 11.01.2027, 09:00 bis 10:30 Uhr | ⬜ | ⬜ | ⬜ | |
| Test 2 Mitternacht | Sa., 16.01.2027, 23:30 Uhr bis So., 17.01.2027, 00:45 Uhr | ⬜ | ⬜ | ⬜ | |
| Test 3 Kaffee, Kuchen; „Größe“ \ Überlingen – ein langer Titel für den Ausflug an den Bodensee 🚌 | Mi., 20.01.2027, 14:00 bis 15:00 Uhr. Der Titel steht dort genau wie hier, die Beschreibung hat fünf Zeilen, darunter „Tour: Nord, Süd; Mitte“ | ⬜ | ⬜ | ⬜ | |
| Test 4 Beginn der Sommerzeit | So., 28.03.2027, 01:30 bis 03:30 Uhr | ⬜ | ⬜ | ⬜ | |
| Test 5 Sommer | Mi., 14.07.2027, 09:00 bis 10:30 Uhr | ⬜ | ⬜ | ⬜ | |
| Test 6 Ende der Sommerzeit | So., 31.10.2027, 01:30 bis 04:00 Uhr | ⬜ | ⬜ | ⬜ | |
| Test 7 Einzeltermin | Fr., 22.01.2027, 09:00 bis 10:00 Uhr | ⬜ | ⬜ | ⬜ | |
| Test 7 Einzeltermin, geändert | Fr., 22.01.2027, 10:00 bis 11:30 Uhr, gleicher Titel wie Test 7. Ob der Kalender den alten Termin ersetzt, daneben stehen lässt oder die Änderung nicht übernimmt, entscheidet er selbst; bitte festhalten | ⬜ | ⬜ | ⬜ | |
| Eigene Fahrt aus Bürgerbus Digital | Am Gerät selbst „In den Kalender“ antippen und die Datei öffnen: Tag und Uhrzeit wie im Tagesdialog | ⬜ | ⬜ | ⬜ | |

Zusätzlich geprüft am 23.12.2026 mit One Calendar 2026.1106 unter Windows 11. Die Termine wurden dort geöffnet, aber nicht gespeichert:

- ✅ Alle Tage und Uhrzeiten von Test 1 bis 7 stimmen, auch bei der geänderten Fassung, ebenso die Beschreibung von Test 3.
- ⚠️ Eine Datei mit mehreren Terminen unterstützt die App nicht. Sie meldet das und öffnet nur den ersten. Damit gehen `test-termine.ics` und „Meine Fahrten in den Kalender“ dort nicht, einzelne Fahrten schon. Test 1 bis 6 wurden dafür mit demselben Code als einzelne Dateien erzeugt.
- ⚠️ Den umgekehrten Schrägstrich in Test 3 zeigt die App doppelt, obwohl er in der Datei nach RFC 5545 maskiert ist.

Eine oder zwei Stunden Abweichung heißen, dass der Kalender die Zeitzone oder die Sommerzeit nicht richtig übernommen hat. Bei ⚠️ oder ❌ gehört die angezeigte Uhrzeit in die Bemerkung.

Apple nennt für das iPhone den Import aus der App „Mail“, Google beschreibt ihn nur am Computer. Ob sich eine auf dem Smartphone gespeicherte Datei direkt öffnen lässt, zeigt erst diese Prüfung.

Mit einer lokalen MariaDB und den unter „Tests“ in der [README](../README.md) beschriebenen Umgebungsvariablen lassen sich die Regeln und das Format gezielt prüfen, die Knöpfe prüft `npm run test:calendar`:

```powershell
dotnet test backend/BuergerbusAPI.sln --configuration Release --filter "FullyQualifiedName~CalendarFileTests|FullyQualifiedName~RideCalendarApiTests"
```

Ändert sich das Format der Datei, schlägt `CalendarFileTests` fehl: Dann die Beispieldateien erneuern und den Import auf den Geräten wiederholen.

### Mobile Bedienung (F15)

| Testfall | Erwartetes Ergebnis | Ergebnis | Bemerkung |
| -------- | ------------------- | -------- | --------- |
| Login auf dem Smartphone | Anmelden, Passwort anzeigen und „Passwort vergessen“ lassen sich antippen; ein falsches Passwort zeigt die Meldung lesbar | ⬜ | F15.1, automatisiert getestet |
| Monat, Woche und Tag | Bei 360 px Breite ist nichts abgeschnitten und nichts scrollt seitlich; der Monat zeigt Fahrten als Punkte, ab 640 px mit Startzeit; die Woche ist bis 1023 px eine Liste je Tag mit Zeit und Titel; der Tag beginnt kurz vor der ersten Fahrt, auch Fahrten von 30 Minuten zeigen Uhrzeit und Titel | ⬜ | F15.2, automatisiert getestet |
| Navigation | Das Menü öffnet sich mit einem Knopf von 44 × 44 px und passt auf den Bildschirm | ⬜ | F15.2, automatisiert getestet |
| Eigene Fahrt | Im Tagesdialog stehen Fahrzeug und Kennzeichen unter dem Titel; nach „Fahrgäste anzeigen“ ist der erste Fahrgast im Bild, mit Abholzeit, Abholort, Ziel und Rückfahrtzeit; die Telefonnummer öffnet die Telefon-App, Fahrgäste lassen sich abhaken | ⬜ | F15.3, automatisiert getestet |
| Verfügbarkeit | Eine offene Fahrt lässt sich auf dem Smartphone übernehmen und wieder abgeben, eine Meldung nennt Tag und Uhrzeit; die Profilseite passt auf den Bildschirm, „Profil wurde gespeichert.“ steht neben „Speichern“ | ⬜ | F15.4, automatisiert getestet |
| Passwort-Seiten | „Neues Passwort setzen“ und „Passwort vergessen“ passen auf den Bildschirm, Augen-Knöpfe und „Zurück zum Login“ sind 44 px groß | ⬜ | F15.1, automatisiert getestet |
| Stammdaten und Verwaltung | Auf den Seiten für Fahrgäste, Fahrzeuge, Zieladressen, Initiativen, Benutzer, Mitteilungen, E-Mail, Einstellungen, Seiten und Footer sind Knöpfe, Felder und Links mindestens 44 px hoch, auch in den Dialogen und in den Tabellen auf dem Tablet; Auswahllisten haben dafür eine feste Höhe, weil Safari auf dem Mac sie sonst nur 23 px hoch zeichnet | ⬜ | F15.5, automatisiert getestet |
| Tastatur | Im Fahrtdialog bleibt der Fokus im Dialog, Escape schließt ihn nicht; nach „Löschen“ und „Abbrechen“ bleibt der Fokus im Tagesdialog | ⬜ | F15.3, automatisiert getestet |
| Tablet und Querformat | Dieselben Abläufe bei 768 px und 1024 px Breite und auf dem Smartphone quer (844 × 390); im Tagesdialog steht der Titel einer Fahrt über den Knöpfen, der letzte Knopf eines Tages ist erreichbar | ⬜ | F15.5, automatisiert getestet |
| Echtes Smartphone und Tablet | Die Abläufe oben auf je einem Gerät mit Android oder iOS durchgespielt | ⬜ | F15.5, manuell |

Die Tests laufen mit Playwright in Chromium und beantworten jede Anfrage an die API im Browser mit künstlichen Daten. In jeder Ansicht prüfen sie, dass nichts seitlich übersteht, kein Text von seinem Block abgeschnitten wird (ausgenommen lange Titel, die gewollt mit „…“ enden), kein Text in eine schmale Spalte gedrückt wird, Bedienelemente mindestens 44 × 44 px groß sind und Text mindestens 12 px. Eingabefelder auf der Profilseite haben auf dem Smartphone 16 px Schrift, damit iOS beim Antippen nicht heranzoomt.

```powershell
cd frontend; npx playwright install chromium; npm run test:mobile
```

### Lesbarkeit und Kontraste (F20)

| Testfall | Erwartetes Ergebnis | Ergebnis | Bemerkung |
| -------- | ------------------- | -------- | --------- |
| Anmeldung | Login, die Meldung nach einem falschen Passwort und „Passwort vergessen“ haben Kontrast von mindestens 4,5 : 1 und Grundschrift 16 px | ⬜ | F20.3, automatisiert getestet |
| Kalender | Monat, Woche und Tag: Status der Fahrten, Uhrzeiten, Tage anderer Monate und „+N“ mit mindestens 4,5 : 1; im Tag Stunden und Titel ab einer Stunde Dauer in 16 px | ⬜ | F20.3, automatisiert getestet |
| Tagesdialog und Fahrt anlegen | Tagesdialog und Formular „Neue Fahrt erstellen“ mit mindestens 4,5 : 1, Hinweise wie „Mit Rückfahrt“ auch im dunklen Design lesbar | ⬜ | F20.3, automatisiert getestet |
| Eigene Fahrt und Profil | Die Fahrgäste der eigenen Fahrt und die Profilseite mit mindestens 4,5 : 1 und Grundschrift 16 px | ⬜ | F20.3, automatisiert getestet |
| Stammdaten und Verwaltung | Alle Seiten im Seitenmenü und ihre Fenster mit mindestens 4,5 : 1 und Grundschrift 16 px | ⬜ | F20.3, automatisiert getestet |
| Dunkles Design | Alle Fälle oben auch im dunklen Design | ⬜ | F20.3, automatisiert getestet |
| Fehlermeldungen | Ohne Verbindung steht „Keine Verbindung zum Server …“ statt eines Fehlertexts des Browsers; bei einem Fehler des Servers steht dabei „Bitte versuche es in ein paar Minuten noch einmal.“; HTML einer Fehlerseite erscheint nicht als Meldung | ⬜ | F20.3, Unit-Tests in `src/services/errorMessage.test.ts` |
| Seite öffnen, nachdem die Anwendung aktualisiert wurde | Fehlt eine Datei der alten Version, lädt sich die Seite einmal neu. Klappt das nicht, steht dort „Die Seite konnte nicht geladen werden“ mit einem Knopf zum Neuladen, und das Menü bleibt | ⬜ | F20, automatisiert getestet |
| Große Schrift am Handy | Schriftgröße des Browsers auf 125, 150 und 200 %, hochkant und quer: Jeder Knopf und jedes Feld ist mit dem Finger erreichbar, und eine Meldung nach dem Speichern steht im Bild. Bis 150 % ragt nichts seitlich aus dem Bild | ⬜ | F20.4, automatisiert getestet |
| Bestätigungen | Fahrgast und Zieladresse anlegen, speichern und löschen, Initiative anlegen, Profil eines Benutzers löschen: Jedes Mal steht eine grüne Meldung im Bild und nennt den Eintrag (bei der Initiative ohne Namen). Mit dem nächsten Fenster verschwindet sie, nach dem Löschen eines Profils von selbst nach 6 Sekunden | ⬜ | F20, automatisiert getestet |
| Bildschirm und Augen | Die Ansichten oben mit einem echten Gerät bei Tageslicht und mit einer Bildschirmlupe angesehen | ⬜ | F20.4, manuell |

Die Tests laufen mit Playwright in Chromium auf dem Smartphone (360 px) und am Bildschirm (1280 × 800) und beantworten jede Anfrage an die API im Browser mit künstlichen Daten. axe-core prüft die Regeln von WCAG 2.1 Stufe A und AA, die ein Browser selbst prüfen kann, mit 4,5 : 1 für jeden Text. Der Test misst außerdem die Schrift: Grundschrift 16 px, mindestens die Hälfte des sichtbaren Texts in 16 px oder größer, nichts unter 14 px. Ob die Texte ohne technisches Wissen verständlich sind, kann kein Test prüfen; das gehört in die Abstimmung der Oberfläche.

```powershell
cd frontend; npx playwright install chromium; npm run test:readability
```

---

## 6. Fahrgastinformationen

| Testfall                      | Erwartetes Ergebnis                        | Ergebnis | Bemerkung |
| ----------------------------- | ------------------------------------------ | -------- | --------- |
| Fahrgastliste lädt            | Fahrgäste werden angezeigt                 | ⬜       |           |
| Fahrgast anlegen              | Neuer Fahrgast wird gespeichert            | ⬜       |           |
| Fahrgast bearbeiten           | Änderungen werden gespeichert              | ⬜       |           |
| Fahrgast löschen/deaktivieren | Fahrgast wird korrekt entfernt/deaktiviert | ⬜       |           |
| Suche/Filter                  | Ergebnisse werden korrekt gefiltert        | ⬜       |           |
| Admin-Sicht                   | Admin sieht initiativenübergreifend        | ⬜       |           |
| Disponenten-Sicht             | Disponent sieht nur eigene Initiative      | ⬜       |           |

---

## 7. Fahrzeuginformationen

| Testfall            | Erwartetes Ergebnis                               | Ergebnis | Bemerkung |
| ------------------- | ------------------------------------------------- | -------- | --------- |
| Fahrzeugliste lädt  | Fahrzeuge werden angezeigt                        | ⬜       |           |
| Fahrzeug anlegen    | Neues Fahrzeug wird gespeichert                   | ⬜       |           |
| Fahrzeug bearbeiten | Änderungen werden gespeichert                     | ⬜       |           |
| Kilometerstand      | „123.000“ wird als 123.000 km gespeichert; bei „123,5“ sagt das Formular, wie die Zahl einzugeben ist | ⬜ | F20.3, automatisiert getestet |
| Wartung anlegen     | Wartung wird gespeichert                          | ⬜       |           |
| Kosten einer Wartung | „1.250“ wird als 1.250 € gespeichert, „1.250,50“ und „12,50“ mit Cent; bei „1,250“ sagt das Formular, wie der Betrag einzugeben ist | ⬜ | F20.3, automatisiert getestet |
| Schaden anlegen     | Schaden wird gespeichert                          | ⬜       |           |
| Wartung, Schaden oder Sperrzeit anfangen und einen anderen Eintrag öffnen | Eine Rückfrage kommt, bevor die Eingaben verloren gehen; „Abbrechen“ behält sie | ⬜ | F13, automatisiert getestet |
| Status ändern       | Status wird korrekt übernommen                    | ⬜       |           |
| Initiativenfilter   | Fahrzeuge werden passend zur Initiative angezeigt | ⬜       |           |

---

## 8. Benutzer, Rollen und Rechte

| Testfall                | Erwartetes Ergebnis                    | Ergebnis | Bemerkung |
| ----------------------- | -------------------------------------- | -------- | --------- |
| Benutzerliste lädt      | Benutzer werden angezeigt              | ⬜       |           |
| Benutzer anlegen        | Benutzer wird erstellt                 | ⬜       |           |
| Rolle zuweisen          | Rolle wird gespeichert                 | ⬜       |           |
| Rolle entfernen         | Rolle wird entfernt                    | ⬜       |           |
| Admin-Rechte            | Admin hat Zugriff auf Adminbereiche    | ⬜       |           |
| Disponent-Rechte        | Disponent sieht nur zulässige Bereiche | ⬜       |           |
| Fahrer-Rechte           | Fahrer hat keine Verwaltungsrechte     | ⬜       |           |
| Abwesenheit im eigenen Profil | Ein Fahrer trägt unter „Profil“ Art und Zeitraum ein, ändert und löscht sie; die Uhrzeiten sind freiwillig, ohne sie gilt der ganze Tag; die Disposition sieht sie unter „Fahrerinfos“ | ⬜ | F04.2, automatisiert getestet |
| Abwesenheit durch die Disposition | Unter „Fahrerinfos“ hakt die Disposition einen Fahrer an und trägt über „Abwesenheiten“ unter der Liste eine ein, er sieht sie in seinem Profil und kann sie ändern | ⬜ | F04.2, automatisiert getestet |
| Abwesenheiten je Rolle | Fahrer sehen nur die eigenen, Disponenten die ihrer Initiative, Gäste keine; das Änderungsprotokoll nennt die Art nicht | ⬜ | F04.2, automatisiert getestet |
| Doppelte Abwesenheit | Überschneidet sich ein Zeitraum mit einer eingetragenen Abwesenheit, wird er abgelehnt, die Meldung nennt den eingetragenen und die Eingaben bleiben stehen | ⬜ | F04.2, automatisiert getestet |
| Abwesender Fahrer in der Auswahl | Im Fahrtformular steht bei einem Fahrer, der zur Zeit der Fahrt abwesend ist, „Abwesend“ mit Art und Zeitraum; er lässt sich trotzdem wählen, beim Speichern kommt ein Hinweis, „Trotzdem speichern“ speichert; bei Serien je Termin | ⬜ | F04.3, automatisiert getestet |
| Abwesender Fahrer an einer Fahrt | Ist der Fahrer einer geplanten Fahrt abwesend, steht das im Tagesdialog an der Fahrt; Fahrer sehen es nur bei den eigenen, bei abgeschlossenen Fahrten steht nichts | ⬜ | F04.3, automatisiert getestet |
| Abwesenheiten im Kalender | Die Disposition sieht im Monat ein Zeichen je Tag, bei mehreren Fahrern mit der Anzahl, in der Woche die Namen, am Tag und im Tagesdialog auch Art und Zeitraum; Fahrer sehen nur die eigenen, Gäste keine | ⬜ | F04.4, automatisiert getestet |
| Fahrerprofil durch die Disposition | Unter „Fahrerinfos“ hakt die Disposition einen Fahrer an und ändert über „Bearbeiten“ unter der Liste Telefonnummer, Anschrift und Bemerkung; er sieht die neuen Angaben in seinem Profil, alles andere bleibt, wie es war | ⬜ | F04.5, automatisiert getestet |
| Fahrerprofil in anderer Initiative | Ein Disponent sieht Fahrer einer anderen Initiative nicht und kann sie nicht ändern, auch nicht über die Schnittstelle; Fahrer und Gäste ändern keine fremden Profile | ⬜ | F04.5, automatisiert getestet |
| Dienstzeiten eintragen | Ein Fahrer trägt unter „Profil“ Wochentage und Uhrzeiten ein, zu denen er üblicherweise fährt, und löscht sie; die Disposition macht dasselbe unter „Fahrerinfos“ über „Dienstzeiten“ unter der Liste; überschneiden sich zwei Zeiten an einem Tag, wird die neue abgelehnt | ⬜ | F04.6, automatisiert getestet |
| Fahrten außerhalb der Dienstzeit | Ein Fahrer kann sich auch außerhalb seiner Dienstzeiten in eine Fahrt eintragen, und die Disposition kann ihn eintragen, beides ohne Rückfrage | ⬜ | F04.6, automatisiert getestet |
| Fahrerliste filtern und sortieren | Unter „Fahrerinfos“ filtert die Disposition nach Name, Status, Verfügbarkeit an einem Tag, Dienstzeit (Wochentag, auf Wunsch mit Uhrzeit) und „Fahrer seit“ und sortiert nach Nachname, Dienstzeit, nächster Abwesenheit und „Fahrer seit“; über der Liste steht, wie viele Fahrer angezeigt werden | ⬜ | F04.6, automatisiert getestet |
| Inaktive Fahrer | Die Disposition sieht inaktive Fahrer ihrer Initiative rot hinterlegt in der Liste und kann sie dort nicht bearbeiten; in der Fahrerauswahl einer Fahrt stehen sie nicht, Fahrer sehen sie nicht | ⬜ | F04.6, automatisiert getestet |
| Daten der G25 im Profil | Ein halb gelöschtes Datum und ein Jahr vor 2020 oder nach 2100 werden nicht gespeichert, die Meldung steht am Feld; das gilt auch in der Benutzerverwaltung | ⬜ | F13, automatisiert getestet |
| Fremdes Profil anzeigen | Admin kann Profile öffnen              | ⬜       |           |
| Fremdes Profil löschen  | Admin kann fremdes Profil löschen      | ⬜       |           |
| Eigenes Profil löschen  | Wird verhindert oder nicht angeboten   | ⬜       |           |

---

## 9. Initiativen

| Testfall                   | Erwartetes Ergebnis                | Ergebnis | Bemerkung |
| -------------------------- | ---------------------------------- | -------- | --------- |
| Initiativenliste lädt      | Initiativen werden angezeigt       | ⬜       |           |
| Initiative anlegen         | Neue Initiative wird gespeichert   | ⬜       |           |
| Initiative bearbeiten      | Änderungen werden gespeichert      | ⬜       |           |
| Initiative löschen         | Erst möglich, wenn nur noch Admins zugeordnet sind | ⬜       |           |
| Default-Initiative löschen | Löschen wird verhindert            | ⬜       |           |
| Benutzerzuordnung          | Benutzer werden korrekt zugeordnet | ⬜       |           |

---

## 10. Admin- und Systemfunktionen

| Testfall                        | Erwartetes Ergebnis                | Ergebnis | Bemerkung |
| ------------------------------- | ---------------------------------- | -------- | --------- |
| Admin-Benachrichtigungen öffnen | Seite lädt korrekt                 | ⬜       |           |
| Benachrichtigung senden         | Empfänger werden korrekt ermittelt | ⬜       |           |
| Mitteilung öffnen und unverändert speichern | „Gültig ab“ und „Gültig bis“ bleiben gleich, im Sommer wie im Winter | ⬜ | F08, automatisiert getestet |
| Jahr bei „Gültig ab“ oder „Gültig bis“ eintippen | Es bleibt das eingetippte Jahr. Ein Beginn vor dem Jahr 2000 wird nicht gespeichert | ⬜ | F08, automatisiert getestet |
| Fenster für Initiative, Benutzer, Mitteilung, Rundmail und E-Mail-Vorlage nur mit der Tastatur bedienen | Der Fokus bleibt im Fenster und kehrt nach dem Schließen und nach dem Speichern zu dem Knopf zurück, der es geöffnet hat. Die Escape-Taste verwirft keine Eingaben | ⬜ | F20, automatisiert getestet |
| Dieselben Fenster am PC im Browser auf 300 % vergrößern | Alle Felder und Knöpfe lassen sich durch Scrollen erreichen | ⬜ | F20, automatisiert getestet |
| Seitenmenü mit der Tastatur öffnen, mit Tab durchgehen und mit Escape schließen | Der Fokus bleibt im Menü und kehrt danach zum Knopf „Navigation öffnen“ zurück | ⬜ | F20, automatisiert getestet |
| Bei „Jetzt senden“ (Rundmail) oder „Mitteilung erstellen“ doppelt klicken | Es wird nur einmal verschickt oder angelegt. Lehnt der Server ab, steht der Grund im Fenster | ⬜ | F13, automatisiert getestet |
| Mailversand Dev                 | Mail erscheint in Mailpit          | ⬜       |           |
| Mailversand Staging mit Mailpit | Passwort-Reset-Mail erscheint im Postfach auf localhost:8026 | ⬜ | |
| Mail in der Versandhistorie suchen | Die Suche nach Betreff, Art oder ganzer Adresse findet auch Mails auf späteren Seiten, die Zahl der Einträge passt dazu | ⬜ | F12, automatisiert getestet |
| Footer-/Seitenverwaltung        | Inhalte werden gespeichert         | ⬜       |           |
| Seite zurückziehen, auf die ein Footer-Link führt | Der Link steht nicht mehr auf der Anmeldeseite und im Menü, bis die Seite wieder veröffentlicht ist | ⬜ | F14, automatisiert getestet |
| Öffentliche Seiten              | Seiten sind ohne Login erreichbar  | ⬜       |           |
| Löschfrist verkürzen            | Rückfrage nennt alten und neuen Wert, gespeichert wird erst nach dem Bestätigen | ⬜ | |
| Stammgast, Zieladresse, Wartung oder Schaden ändern | Im Änderungsprotokoll stehen Konto, Zeitpunkt und die geänderten Felder, aber nicht ihr Inhalt | ⬜ | |
| Löschfrist im Änderungsprotokoll | Im Bereich „Einstellungen“ zeigt der Eintrag `SETTINGS_CHANGED` das Feld mit altem und neuem Wert | ⬜ | |

---

## 11. Production- und Deployment-Checks

| Prüfung                             | Erwartetes Ergebnis                 | Ergebnis | Bemerkung |
| ----------------------------------- | ----------------------------------- | -------- | --------- |
| `.env` enthält keine Platzhalter    | Keine `CHANGE_ME`-Werte             | ⬜       |           |
| `ASPNETCORE_ENVIRONMENT` korrekt    | `Production` in Production          | ⬜       |           |
| `CORS_ALLOWED_ORIGINS` korrekt      | Keine Wildcard `*` in Production    | ⬜       |           |
| `JWT_SECRET` stark gesetzt          | Kein Testwert                       | ⬜       |           |
| `SEED_ADMIN_PASSWORD` stark gesetzt | Kein Standardpasswort               | ⬜       |           |
| Integrierter Caddy                  | Nur TCP 80/443 veröffentlicht und HTTP auf HTTPS umgeleitet | ⬜ | |
| Externer Reverse Proxy             | Ein privater App-Zugang für den konfigurierten Proxy | ⬜ | |
| Erneuter Aufruf von `start.sh`     | Bestehende `.env` und Daten im Projekt bleiben erhalten | ⬜ | |
| Webseite über HTTPS erreichbar      | Domain lädt korrekt                 | ⬜       |           |
| API über `/api` erreichbar          | Backend antwortet korrekt           | ⬜       |           |
| Passwort-Reset-Link Production      | Link zeigt auf richtige Domain      | ⬜       |           |
| Backup-Konzept dokumentiert         | VM-Backup oder DB-Dump vorhanden    | ⬜       |           |

### Lokale Abnahme des Caddy-Deployments am 13.12.2026

Alle Testläufe verwendeten separate Compose-Projekte und synthetische Daten.

| Prüfung | Beobachtung |
| --- | --- |
| .NET-Release mit `-warnaserror` und MariaDB 11.4.14 | 74 Tests bestanden, keiner übersprungen |
| Development auf Docker Desktop | Neuinstallation ohne `.env`, Login und Sitzungserneuerung in Edge bestanden. Authentifizierter API-Aufruf und Vite Hot Reload auf dem unveränderten `dev`-Stand bestätigt. |
| Bestehende Installation | Wiederanlauf erhält `.env` unverändert. Teilweise Konfiguration wird nach Zustimmung ergänzt. Bei vorhandenem Datenbank-Volume ohne `.env` bricht der Installer ab. |
| Integrierter Caddy in Staging und Production | HTTP 308, verifizierte lokale Test-CA, SPA- und API-Routing, Login, Sitzungswechsel, Profilzugriff und Logout. Zertifikatsvolume und MariaDB-Daten blieben bei Neuerstellung der Container erhalten. |
| Externer Reverse Proxy in Production | Lokaler TLS-Testproxy erreichte die Anwendung, der direkte Zugriff vom unzulässigen Peer erhielt 403. Browser-Login, Profilzugriff und Sitzungswechsel bestanden. |
| Mailpit in Staging | Die Passwort-Reset-Anfrage über Caddy erzeugte eine Testmail. Der Outbox-Eintrag war `Sent`, die Mail erschien im Postfach auf localhost:8026, und SMTP blieb im Docker-Netz. |
| Linux | Git-Ausführungsrecht, LF-Zeilenenden und Bash-Syntax geprüft. |

Die Vollinstallation auf einem eigenständigen Linux-Host und öffentliches HTTPS mit echter DNS-Domain und Let’s Encrypt stehen für die Serverabnahme aus. Der externe Proxy wurde lokal nachgebildet. Der Netzwerkpfad zur zentralen Proxy-VM gehört ebenfalls zur Serverabnahme.

### Wartung bestehender Installationen am 14.12.2026

- Das Terminalmenü und die Bearbeitung einer `.env`-Kopie sind geprüft. Speichern ohne Compose-Start und Speichern mit anschließendem Start wurden getrennt getestet. Abgelehnte, ungültige und an ein bestehendes Datenbank-Volume gebundene Änderungen ließen die ursprüngliche Datei unverändert.
- Ein komprimierter Dump aus MariaDB 11.4.14 wurde in eine zweite temporäre MariaDB importiert. Tabelle, View und zwei Binärdatensätze stimmten bytegenau überein. Konfiguration und Quellcontainer blieben erhalten. Ein fehlgeschlagener Dump hinterließ kein Archiv.

---

## 12. Bekannte offene Punkte

| Punkt | Auswirkung | Priorität               | Bemerkung |
| ----- | ---------- | ----------------------- | --------- |
|       |            | Niedrig / Mittel / Hoch |           |

---

## 13. Zusammenfassung

Der Testlauf wurde durchgeführt.

Gesamtergebnis:

```txt
⬜ Bestanden
⬜ Teilweise bestanden
⬜ Nicht bestanden
```

Bemerkung:

```txt
Hier kurz eintragen, ob das System für Abgabe/Deployment freigegeben wird.
```

Freigabe:

| Rolle  | Name         | Datum      |
| ------ | ------------ | ---------- |
| Tester | Philip Faber | 2026-06-29 |
