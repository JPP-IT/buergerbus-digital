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
| Teilnehmer abhaken       | Status wird gespeichert                    | ⬜       |           |
| Temporäre Teilnehmer     | Werden korrekt gespeichert                 | ⬜       |           |

Die Belegung wechselt bei Ein- und Ausstieg. Ohne eingetragene Einstiegs- oder Ausstiegszeit gilt der Beginn beziehungsweise das Ende der Fahrt. Für Bestandsfahrten ohne Endzeit bestimmt die konfigurierte Standardfahrtdauer das Ende. Begleitpersonen belegen während derselben Zeit je einen zusätzlichen Sitz. Hilfsmittel erscheinen als Hinweise für die Planung.

Mit einer lokalen MariaDB und den unter „Tests“ in der [README](../README.md) beschriebenen Umgebungsvariablen lassen sich die Rechenregeln und die API gezielt prüfen.

```powershell
dotnet test backend/BuergerbusAPI.sln --configuration Release --filter "FullyQualifiedName~RideOccupancy|FullyQualifiedName~MariaDbSmokeTests"
```

In der CI ist MariaDB Pflicht. Die Tests prüfen unter anderem das Speichern und Bearbeiten von Fahrten, die Anzeige im API-Kalender, den Fahrzeugwechsel und eine Verringerung der Fahrzeugkapazität.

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
| Wartung anlegen     | Wartung wird gespeichert                          | ⬜       |           |
| Schaden anlegen     | Schaden wird gespeichert                          | ⬜       |           |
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
| Initiative löschen         | Löschregeln werden eingehalten     | ⬜       |           |
| Default-Initiative löschen | Löschen wird verhindert            | ⬜       |           |
| Benutzerzuordnung          | Benutzer werden korrekt zugeordnet | ⬜       |           |

---

## 10. Admin- und Systemfunktionen

| Testfall                        | Erwartetes Ergebnis                | Ergebnis | Bemerkung |
| ------------------------------- | ---------------------------------- | -------- | --------- |
| Admin-Benachrichtigungen öffnen | Seite lädt korrekt                 | ⬜       |           |
| Benachrichtigung senden         | Empfänger werden korrekt ermittelt | ⬜       |           |
| Mailversand Dev                 | Mail erscheint in Mailpit          | ⬜       |           |
| Mailversand Staging mit Mailpit | Passwort-Reset-Mail erscheint im Postfach auf localhost:8026 | ⬜ | |
| Footer-/Seitenverwaltung        | Inhalte werden gespeichert         | ⬜       |           |
| Öffentliche Seiten              | Seiten sind ohne Login erreichbar  | ⬜       |           |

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
