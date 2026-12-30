# Bürgerbus Digital

![License](https://img.shields.io/badge/License-GPLv3-blue.svg)
![Frontend](https://img.shields.io/badge/Frontend-React%20%2B%20Vite-61DAFB)
![Backend](https://img.shields.io/badge/Backend-ASP.NET%20Core-512BD4)
![Database](https://img.shields.io/badge/Database-MariaDB-003545)
![Docker](https://img.shields.io/badge/Deployment-Docker-2496ED)

---

## Übersicht

**Bürgerbus Digital** ist eine webbasierte Verwaltungsplattform zur Organisation von Fahrten, Fahrgästen, Fahrern und Fahrzeugen für Bürgerbus-Systeme.

Aktuell werden viele Prozesse über verschiedene Systeme wie Kalender oder Excel organisiert. Ziel dieses Projekts ist die Zentralisierung aller Verwaltungsprozesse in einer modernen webbasierten Anwendung.

Die Anwendung ermöglicht:

* Verwaltung von Fahrten
* Verwaltung von Fahrgästen
* Verwaltung von Fahrern
* Fahrzeugverwaltung
* Rollen- und Benutzerverwaltung
* Kalenderübersicht aller Fahrten mit Tagesplan zum Drucken
* Registrierung von Fahrern auf Fahrten
* Benachrichtigungssystem
* Sichere Authentifizierung und Rechteverwaltung

---

## Inhaltsverzeichnis

* [Übersicht](#übersicht)
* [Systemarchitektur](#systemarchitektur)
* [Technologien](#technologien)
* [Hauptfunktionen](#hauptfunktionen)
* [Qualitätsanforderungen](#qualitätsanforderungen)
* [Installation und Deployment](#installation-und-deployment)
* [Development](#development)
* [Staging und Production](#staging-und-production)
* [E-Mail- und SMTP-Konfiguration](#e-mail--und-smtp-konfiguration)
* [Passwort-Zurücksetzen](#passwort-zurücksetzen)
* [Häufige Fehler](#häufige-fehler)
* [Tests](#tests)
* [API](#api)
* [Rollenmodell](#rollenmodell)
* [Lizenz](#lizenz)
* [Team](#team)
* [Entwicklungsstatus](#entwicklungsstatus)
* [Kontakt](#kontakt)

---

## Systemarchitektur

```text
Frontend (React + Vite + TypeScript)
        │
        ▼
REST API (ASP.NET Core)
        │
        ▼
Datenzugriffsschicht (Entity Framework Core)
        │
        ▼
MariaDB Datenbank
```

Die Anwendung basiert auf einer Vier-Schichten-Architektur:

1. Frontend
2. Backend
3. Datenzugriffsschicht
4. Datenbank

Dadurch wird eine hohe Wartbarkeit und klare Trennung der Verantwortlichkeiten erreicht.

---

## Technologien

### Frontend

* React
* Vite
* TypeScript
* Tailwind CSS

### Backend

* ASP.NET Core auf .NET 10 LTS
* REST API
* Entity Framework Core 10 mit dem MariaDB-Provider von Microting

### Datenbank

* MariaDB

### Infrastruktur

* Docker
* Docker Compose
* Caddy oder externer Reverse Proxy
* Nginx für den statischen Frontend-Build

---

## Hauptfunktionen

### Benutzerverwaltung

* Account anlegen
* Rollen zuweisen
* Benutzer löschen
* Passwort zurücksetzen
* Passwort ändern

### Fahrgastverwaltung

* Fahrgast anlegen
* Fahrgast bearbeiten
* Fahrgast löschen
* Fahrgast Fahrten zuordnen

### Fahrerverwaltung

* Fahrer anlegen
* Fahrer verwalten
* Fahrer Fahrten zuordnen
* Telefonnummer, Anschrift und Bemerkung der Fahrer durch die Disposition ändern
* Fahrerliste nach Status, Verfügbarkeit und Dienstzeit filtern und sortieren
* Feste Dienstzeiten der Fahrer je Wochentag eintragen
* Abwesenheiten der Fahrer eintragen
* Abwesende Fahrer in der Fahrerauswahl und an geplanten Fahrten kennzeichnen
* Abwesenheiten im Kalender anzeigen

### Fahrzeugverwaltung

* Fahrzeuge erstellen
* Fahrzeuge bearbeiten
* Fahrzeuge löschen
* Fahrzeugstatus verwalten
* Fahrzeuge für einen Zeitraum sperren

### Fahrtenverwaltung

* Fahrten erstellen
* Fahrten veröffentlichen
* Fahrtenkalender
* Fahrten als Kalenderdatei (ICS) in den eigenen Kalender übernehmen
* Fahrerregistrierung
* Fahrtteilnahme stornieren
* Mietanfragen von Gästen annehmen und ablehnen
* Zieladressen verwalten, die immer wieder gebraucht werden, und im Fahrtformular auswählen

### Benachrichtigungssystem

* Automatische Benachrichtigungen
* Ereignisbasierter Versand

---

## Qualitätsanforderungen

### Zuverlässigkeit

* Strukturierte Fehlerbehandlung
* Datenbanktransaktionen
* Konsistente Datenhaltung

### Korrektheit

* Serverseitige Validierung
* Klare Systemtrennung
* Vermeidung inkonsistenter Zustände

### Benutzbarkeit

* Moderne intuitive Benutzeroberfläche
* Browserbasierte Nutzung
* Responsive Design

### Wartbarkeit

* Containerisierung mit Docker
* REST-basierte Kommunikation
* Modulare Architektur

### Datenschutz

* DSGVO-konforme Verarbeitung
* Zugriff nur mit Anmeldung, Rechte je Rolle und Initiative ([Rollen und Rechte](docs/role-permissions.md))
* HTTPS über Caddy oder einen eigenen Reverse Proxy
* Einstellbare [Löschfristen](docs/data-retention.md)

---

# Installation und Deployment

## Voraussetzungen

Für die Installation werden Git, Bash, OpenSSL, curl und Docker mit dem aktuellen Compose-Plug-in benötigt. Staging mit Mailpit benötigt Compose ab 2.24.4. Der Docker-Dienst muss gestartet sein. Linux ist die Zielplattform für Staging und Production. Für Development unter Windows eignen sich Docker Desktop im Linux-Container-Modus und Git Bash. [Docker-Dokumentation zu Compose-Overrides](https://docs.docker.com/reference/compose-file/merge/#replace-value)

```bash
git clone https://github.com/JPP-IT/buergerbus-digital.git
cd buergerbus-digital
./start.sh
```

Der Assistent richtet `.env` ein, startet die gewählte Umgebung und prüft Container und Anwendungsadressen. Neue Datenbank- und JWT-Secrets werden mit OpenSSL erzeugt. Ein erzeugtes Startpasswort findest du lokal unter `SEED_ADMIN_PASSWORD` in `.env`. `SEED_ADMIN_EMAIL` und `SEED_ADMIN_PASSWORD` wirken nur, solange es keinen aktiven Admin gibt ([Erster Admin](docs/role-permissions.md#erster-admin)). Ändere das Startpasswort nach der ersten Anmeldung in deinem Profil.

**Impressum, Datenschutz und Kontakt ausfüllen, bevor andere die Adresse bekommen.** Nach der Einrichtung steht dort nur ein Platzhalter, und die drei Seiten sind ohne Anmeldung zu lesen. Trage deine Texte als Admin unter „Einstellungen“ › „Öffentliche Inhalte“ › „Seiten“ ein.

### Bestehende Installation verwalten

Mit einer vorhandenen `.env` bietet `./start.sh` im Terminal die Auswahl zum Starten, Bearbeiten oder Sichern der Installation. Für den direkten Start und für Automatisierungen ist `./start.sh --start` verfügbar.

- **Konfiguration bearbeiten.** `./start.sh --configure` öffnet eine Kopie der `.env` im Editor. Der Assistent verwendet `VISUAL`, dann `EDITOR`, anschließend `nano` oder `vi`. Nach dem Schließen prüft er den Entwurf und fragt vor dem Speichern. Dabei sichert er die bisherige Datei als `.env.backup.*`. Den Start der Container bestätigst du gesondert. Compose-Projekt und Umgebung bleiben der Installation zugeordnet. Zugangsdaten eines bestehenden Datenbank-Volumes bleiben erhalten.
- **Datenbank sichern.** `./start.sh --backup` erstellt aus der laufenden MariaDB dieses Compose-Projekts eine komprimierte SQL-Sicherung in `backups/`. Der Befehl benötigt `gzip` und lässt die laufenden Dienste weiterarbeiten. Das Archiv enthält die Anwendungsdatenbank samt Daten und Schema und wird lokal mit restriktiven Dateirechten gespeichert. [MariaDB-Dokumentation zu `mariadb-dump`](https://mariadb.com/docs/server/clients-and-utilities/backup-restore-and-import-clients/mariadb-dump)
- **Sicherung einspielen.** `./start.sh --restore backups/<Datei>.sql.gz` ersetzt die Datenbank durch eine solche Sicherung und sichert den jetzigen Stand vorher.

Aktualisieren, Zurückgehen und die Kurzprüfung nach einer Lieferung beschreibt [docs/betrieb.md](docs/betrieb.md), was sich geändert hat [CHANGELOG.md](CHANGELOG.md).

Der Assistent ergänzt bei einem Start fehlende Werte nach Zustimmung. Bewahre `.env` zusammen mit den Datenbanksicherungen geschützt auf. Wenn ein bestehendes Datenbank-Volume seine Konfiguration verloren hat, stelle zuerst die ursprüngliche `.env` aus der Sicherung wieder her.

## Development

Wähle im Assistenten `Development`. Vite lädt Änderungen am Frontend automatisch nach. Die Dienste sind an localhost gebunden.

| Dienst | Adresse |
| --- | --- |
| Frontend | `http://localhost:5173` |
| Backend | `http://localhost:5000` |
| OpenAPI | `http://localhost:5000/swagger/v1/swagger.json` |
| Mailpit | `http://localhost:8025` |
| phpMyAdmin | `http://localhost:8081` |

MariaDB läuft im Compose-Netz. Für den direkten Zugriff öffnest du den Datenbank-Client im Container mit `docker compose exec db mariadb -u <DB_USER> -p <DB_NAME>`.

Für Development auf einem entfernten Server leitest du die benötigten Ports auf deinen Rechner weiter. Öffne danach das Frontend weiterhin unter `http://localhost:5173`.

```bash
ssh -N -L 5173:127.0.0.1:5173 -L 5000:127.0.0.1:5000 benutzer@entwicklungsserver
```

## Staging und Production

Für beide Umgebungen wird ein statischer Frontend-Build in Nginx ausgeliefert. Der Browser ruft Frontend und API über den öffentlichen HTTPS-Ursprung auf. Trage in `VITE_API_BASE_URL` den Ursprung ein, etwa `https://fahrten.example.org`. Der Frontend-Code ergänzt den Pfad `/api/v1`.

Nutze für Staging und Production getrennte Verzeichnisse mit eigenen `.env`-Dateien, Compose-Projektnamen und Domains. Jedes Projekt erhält damit eigene Container und Datenbank-Volumes. Für den Proxy-Verkehr verwendet der Assistent die Netzwerkpräfixe `172.30.252` für Staging und `172.30.251` für Production. Falls sich ein Bereich mit einem vorhandenen Netz überschneidet, konfiguriere einen freien IPv4-Präfix über `PROXY_NETWORK_PREFIX`. Halte den Projektnamen einer Bestandsinstallation für die Weiterverwendung ihres Volumes fest.

### Integrierter Caddy

1. Richte einen öffentlichen DNS-Eintrag für die Domain ein. Wenn ein AAAA-Eintrag existiert, muss auch dieser zum Server führen.
2. Gib TCP 80 und 443 für den Server frei. Bei mehreren Caddy-Installationen auf demselben Host benötigt jede ihre eigene Bind-Adresse (`CADDY_BIND_IP`).
3. Rufe `./start.sh` auf, wähle `Staging` oder `Production` und anschließend `Caddy`. Gib Domain und Kontaktadresse für ACME an.

Caddy bezieht und erneuert die Zertifikate bei Let’s Encrypt und leitet HTTP auf HTTPS um. `/api`, `/api/*` und die beiden [Adressen für die Überwachung](#überwachung) gehen an das Backend. Die übrigen Anfragen gehen an den Frontend-Nginx. Das Volume `caddy_data` enthält Zertifikate und ACME-Kontodaten. [Caddy-Dokumentation zu automatischem HTTPS](https://caddyserver.com/docs/automatic-https)

### Externer Reverse Proxy

Wähle im Assistenten `Externer Reverse Proxy`. Gib die öffentliche HTTPS-Adresse, die private Bind-Adresse des Anwendungsservers (`EXTERNAL_BIND_IP`), den Zielport (`EXTERNAL_PORT`, Standard `8080`) und die Quell-IP des Proxys (`EXTERNAL_PROXY_IP`) an. Der Anwendungszugang nimmt die Anfragen am Frontend-Nginx entgegen und leitet `/api` und die beiden [Adressen für die Überwachung](#überwachung) intern an ASP.NET weiter.

Zwischen Proxy und Anwendungsserver läuft HTTP ohne Verschlüsselung. Stehen beide nicht auf demselben Rechner, muss die Strecke in einem eigenen Netz oder einem verschlüsselten Tunnel liegen, denn darüber gehen Passwörter und Fahrgastdaten.

Konfiguriere die TLS-Terminierung und HTTP-Weiterleitung am zentralen Proxy. Leite den gesamten Ursprung mit unverändertem Pfad an den privaten Anwendungszugang weiter. Der Proxy setzt `Host`, `X-Forwarded-Proto: https` und `X-Forwarded-For` mit der ermittelten Client-IP aus seiner eigenen Verbindung. Für einen direkt am Internet stehenden Nginx-Proxy kann der TLS-Serverblock zum Beispiel so weiterleiten.

```nginx
add_header Strict-Transport-Security "max-age=31536000" always;

location / {
    proxy_pass http://10.50.0.12:8080;
    proxy_set_header Host $http_host;
    proxy_set_header X-Forwarded-Proto $scheme;
    proxy_set_header X-Forwarded-For $remote_addr;
}
```

`Strict-Transport-Security` (HSTS) kann nur dieser Proxy setzen, weil nur er HTTPS spricht. Die übrigen Sicherheits-Kopfzeilen kommen vom Anwendungs-Nginx. Der eingebaute Caddy setzt HSTS selbst.

Schalte am Proxy keine Komprimierung für `/api` ein. Was sich gefahrlos komprimieren lässt, komprimiert die Anwendung selbst, siehe [Antworten und Protokolle](docs/security-implementation.md#antworten-und-protokolle).

Die Zugriffsprüfung am Anwendungs-Nginx verwendet die Quell-IP, die tatsächlich im Container ankommt. Prüfe bei NAT die vom Container gesehene Adresse und beschränke den Zielport per Firewall auf den zentralen Proxy. ASP.NET verarbeitet die Client-IP und das Schema ausschließlich von seinem unmittelbar angeschlossenen, konfigurierten Proxy. [ASP.NET-Core-Dokumentation zu Reverse Proxys](https://learn.microsoft.com/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-10.0)

### Überwachung

Zwei Adressen unter der öffentlichen Domain sind für einen Überwachungsdienst gedacht. Sie antworten ohne Anmeldung und nur mit dem Status, ohne Einzelheiten.

| Adresse | HTTP 200 | Alles andere oder keine Antwort |
| --- | --- | --- |
| `/health/live` | Das Backend läuft. | Das Backend oder der Proxy davor steht. |
| `/health/ready` | Das Backend läuft und erreicht die Datenbank. | HTTP 503: Die Datenbank ist nicht erreichbar. HTTP 502 oder 504: Das Backend steht. |

Für eine einzelne Prüfung genügt `/health/ready`, zum Beispiel einmal je Minute. HTTP 404 heißt, dass ein Proxy die Adresse nicht ans Backend weiterleitet, zum Beispiel nach einem Update ohne `./start.sh`. Fällt die Datenbank aus, läuft das Backend weiter und arbeitet ohne Neustart weiter, sobald sie zurück ist. Die Hintergrunddienste holen ausgefallene Läufe nach: der Mailversand nach wenigen Sekunden, die Prüfung der Stammgäste nach höchstens fünf Minuten, die täglichen Löschläufe nach einer Stunde, bei weiteren Fehlern nach jeweils der doppelten Zeit bis höchstens einen Tag.

### Umstieg einer bestehenden Installation

Halte den bisherigen Compose-Projektnamen fest. Wenn sich der Verzeichnisname ändert oder du Compose bisher mit `-p` aufgerufen hast, trage den bisherigen Namen als `COMPOSE_PROJECT_NAME` ein. Hole dann die neue Version, sichere mit deren `./start.sh --backup` die Datenbank, dazu die `.env`, und starte erst danach. Die Schritte stehen unter [Aktualisieren](docs/betrieb.md#aktualisieren). Vor einem Wechsel vom integrierten Nginx Proxy Manager zu Caddy deaktivierst du den Neustart des alten Proxy-Containers mit `docker update --restart=no <Containername>` und stoppst ihn mit `docker stop <Containername>`. Damit werden TCP 80/443 frei und die benannten Volumes bleiben erhalten.

Übernimm `FRONTEND_URL`, `FRONTEND_ORIGIN`, `VITE_API_BASE_URL` und `CORS_ALLOWED_ORIGINS` passend zur öffentlichen Domain. Für neue Installationen erzeugt der Assistent diese zusammengehörigen Werte. Konfigurationsbeispiele liegen in `.env.example` und `.env.production.example`.

`SEED_ADMIN_PASSWORD` braucht mindestens 8 Zeichen, auch wenn das Admin-Konto längst besteht. Mit einem kürzeren Wert in `.env` bricht `./start.sh` ab, bevor etwas geändert wird. Trage dann einen längeren Wert ein. Das Passwort des bestehenden Kontos bleibt, wie es ist.

---


# E-Mail- und SMTP-Konfiguration

Development verwendet Mailpit auf `http://localhost:8025`. In Staging bietet der Assistent Mailpit als Voreinstellung an. Eine vorhandene Staging-Installation mit `EMAIL_SMTP_HOST=mailpit` nutzt das Testpostfach beim nächsten Aufruf von `./start.sh`. Das Backend sendet in diesem Modus intern über Port 1025. Der Installer übernimmt vorhandene Einstellungen in `.env`, und Compose verwendet für die Zustellung an Mailpit die lokale SMTP-Verbindung ohne Zugangsdaten und TLS.

Das Staging-Postfach ist auf dem Anwendungsserver an `127.0.0.1:8026` gebunden. Leite den Port bei einem entfernten Staging-Server per SSH weiter und öffne danach `http://localhost:8026` im Browser.

```bash
ssh -N -L 8026:127.0.0.1:8026 benutzer@stagingserver
```

Die Mailpit-Konfiguration der `.env` kann zum Beispiel so aussehen.

```env
EMAIL_SMTP_HOST=mailpit
EMAIL_SMTP_PORT=1025
EMAIL_SMTP_USERNAME=
EMAIL_SMTP_PASSWORD=
EMAIL_FROM_ADDRESS=noreply@buergerbus.local
EMAIL_FROM_NAME=Bürgerbus
EMAIL_USE_SSL=false
```

In Staging kannst du alternativ einen echten SMTP-Server wählen. Für Production ist ein echter SMTP-Server erforderlich.

Beispiel:

```env
EMAIL_SMTP_HOST=mail.example.com
EMAIL_SMTP_PORT=587
EMAIL_SMTP_USERNAME=noreply@example.com
EMAIL_SMTP_PASSWORD=CHANGE_ME
EMAIL_FROM_ADDRESS=noreply@example.com
EMAIL_FROM_NAME=Bürgerbus
EMAIL_USE_SSL=false
```

Wichtig:

`EMAIL_FROM_ADDRESS` muss eine gültige E-Mail-Adresse sein.

Richtig:

```env
EMAIL_FROM_ADDRESS=noreply@example.com
EMAIL_FROM_NAME=Bürgerbus
```

Falsch:

```env
EMAIL_FROM_ADDRESS=Bürgerbus
EMAIL_FROM_NAME=Bürgerbus
```

Bei Port `587` wird STARTTLS verwendet. Dafür ist `EMAIL_USE_SSL=false` richtig.

Mails gehen nur verschlüsselt hinaus. Bietet der Mailserver bei `EMAIL_USE_SSL=false` kein STARTTLS an, bricht
der Versand ab. Die Mail bleibt zunächst „Wartend“ und steht erst nach dem letzten Versuch als „Fehler“ im
Mailausgang, mit den Startwerten nach rund zweieinhalb Stunden. Im Log des Backends steht bei jedem Versuch
`NotSupportedException`. Nur das Testpostfach ist davon ausgenommen (`mailpit`, `localhost` oder `127.0.0.1`).

Je Minute gehen höchstens 100 Mails hinaus (Einstellung `maxEmailsPerMinute`, die E-Mail-Verwaltung zeigt den
Wert). Was darüber liegt, wartet im Mailausgang. Dringende Mails gehen dabei vor.

Bei Port `465` wird meistens direktes SSL/TLS verwendet. Dann wäre typischerweise nötig:

```env
EMAIL_USE_SSL=true
```

---

# Passwort-Zurücksetzen

Für Passwort-Zurücksetzen-Mails wird `FRONTEND_URL` verwendet.

Beispiel:

```env
FRONTEND_URL=https://<DOMAIN>
```

Der Link in der E-Mail zeigt damit auf das Frontend:

```text
https://<DOMAIN>/reset-password#token=...
```

Wichtig:

`FRONTEND_URL` darf nicht auf die API zeigen.

Richtig:

```env
FRONTEND_URL=https://<DOMAIN>
```

Falsch:

```env
FRONTEND_URL=https://<DOMAIN>/api
```

Wenn die URL geändert wurde, muss das Backend neu gestartet werden:

```bash
./start.sh
```

Danach muss ein neuer Passwort-Zurücksetzen-Link erzeugt werden.

---


# Häufige Fehler

- **Caddy startet oder validiert die Domain nicht.** Prüfe, ob DNS auf diesen Server zeigt, TCP 80/443 erreichbar sind und bestehende Dienste diese Ports freigegeben haben. Den Containerstatus und die Logs findest du mit der für deine Umgebung gewählten Compose-Konfiguration und `logs caddy`.
- **Der externe Proxy erhält HTTP 403.** Prüfe die Quelladresse seiner Verbindung und `EXTERNAL_PROXY_IP`. Bei HTTP 502 prüfe den privaten Zielport sowie den Status von Frontend und Backend.
- **Das Backend startet nicht und meldet einen Beispielwert.** `JWT_SECRET` oder die `SEED_…`-Werte stammen noch aus einer Vorlage. Erzeuge eigene Werte, zum Beispiel mit `openssl rand -base64 48`, und trage sie mit `./start.sh --configure` ein. Ein neuer `JWT_SECRET` macht nur die gerade ausgegebenen Tokens ungültig, Konten und Passwörter bleiben. Ein neues `SEED_ADMIN_PASSWORD` gilt nur für ein neues Konto: Gibt es schon eines mit dem Beispielpasswort, ändere es danach auch in der Anwendung.
- **Die Anmeldung scheitert mit einem Netzwerkfehler.** Prüfe in den Browser-Entwicklertools den Aufruf von `/api/v1/auth/login`. Die Vite-Basis-URL in Staging und Production endet am Host. Änderungen an dieser URL gelangen über `./start.sh` in einen neu gebauten Frontend-Container.
- **Docker Desktop stockt beim parallelen Containeraufbau.** Beende den blockierten Installer und starte ihn in derselben Umgebung mit `COMPOSE_PARALLEL_LIMIT=1 ./start.sh` erneut.
- **Das vorhandene Datenbank-Volume wird ohne passende `.env` erkannt.** Stelle die bisherige `.env` mit dem ursprünglichen Compose-Projektnamen und den bisherigen Datenbank-Zugangsdaten wieder her.
- **Ein abgebrochener Installer hat die Sperre hinterlassen.** Prüfe zuerst, ob noch ein Installer in diesem Checkout läuft. Bei einer verwaisten Sperre kannst du das leere Verzeichnis mit `rmdir .buergerbus-start.lock` entfernen.

## Dienste stoppen

Verwende `docker compose stop` mit der Compose-Datei und den Profilen deiner Umgebung. Für Production mit integriertem Caddy lautet der Aufruf:

```bash
docker compose -f docker-compose.yml -f docker-compose.caddy.yml --profile prod --profile caddy stop
```

Compose erhält beim Stoppen die Datenbank- und Zertifikats-Volumes. Zum erneuten Starten genügt `./start.sh` mit derselben `.env`.

---

# Lokaler Start ohne Docker

Der einfache Weg ist `./start.sh` mit [Development](#development). Die folgenden Schritte brauchst du nur, wenn Backend und Frontend ohne Container laufen sollen, zum Beispiel zum Debuggen. Nötig sind das .NET 10 SDK, Node.js 24 und die Container für MariaDB und Mailpit aus [Tests](#tests).

## Backend lokal starten

Ohne diese Werte startet das Backend nicht. Die Datenbank `buergerbus_lokal` legt es selbst an.

```bash
cd backend
export ConnectionStrings__Default="Server=127.0.0.1;Port=3307;Database=buergerbus_lokal;User ID=root;Password=nur-lokal-test"
export JWT_SECRET="$(openssl rand -base64 48)" JWT_ISSUER=BuergerbusAPI JWT_AUDIENCE=BuergerbusFrontend JWT_EXPIRES_MINUTES=20
export EMAIL_SMTP_HOST=127.0.0.1 EMAIL_SMTP_PORT=1027 EMAIL_USE_SSL=false
export EMAIL_FROM_ADDRESS=noreply@example.invalid EMAIL_FROM_NAME=Bürgerbus
export FRONTEND_URL=http://localhost:5173 CORS_ALLOWED_ORIGINS=http://localhost:5173
export SEED_ADMIN_EMAIL=admin@example.invalid SEED_ADMIN_PASSWORD=nur-lokal-test
dotnet run
```

Das Backend läuft dann auf `http://localhost:5000`, die Mails liegen unter `http://localhost:8027`. Melde dich mit den beiden `SEED_…`-Werten an.

## Frontend lokal starten

```bash
cd frontend
npm ci
VITE_API_BASE_URL=http://localhost:5000 npm run dev
```

---

# Tests

Die Tests liegen in `tests/BuergerbusAPI.Tests` und nutzen nur künstliche Testdaten. Ist `BUERGERBUS_TEST_MARIADB` nicht gesetzt, laufen nur die Tests ohne Datenbank; die Datenbanktests werden übersprungen. Ohne `BUERGERBUS_TEST_MAILPIT` wird nur der Versand an ein Postfach übersprungen (`MailDeliveryTests`).

Für alle Tests eine leere MariaDB 11.4 und das Testpostfach Mailpit starten:

```bash
docker run -d --name buergerbus-test-db -p 127.0.0.1:3307:3306 -e MARIADB_ROOT_PASSWORD=nur-lokal-test mariadb:11.4.14
docker run -d --name buergerbus-test-mail -p 127.0.0.1:1027:1025 -p 127.0.0.1:8027:8025 axllent/mailpit:v1.34.1
```

Dann die Tests ab dem Repository-Stamm starten:

```bash
export BUERGERBUS_TEST_MARIADB="Server=127.0.0.1;Port=3307;User ID=root;Password=nur-lokal-test"
export BUERGERBUS_TEST_MARIADB_REQUIRED=true
export BUERGERBUS_TEST_MAILPIT="SmtpPort=1027;WebPort=8027"
dotnet test backend/BuergerbusAPI.sln -c Release
```

Die Datenbanktests legen eigene Datenbanken `buergerbus_test_…` an (eine je Testklasse, in `MariaDbSmokeTests` eine je Testfall) und löschen sie am Ende wieder. Die Verbindung muss auf `localhost` zeigen. Für das Postfach nennt die Variable nur die Ports: Die Tests verschicken Mails nur an diesen Rechner und nur an erfundene Adressen unter `example.invalid`. Mit `BUERGERBUS_TEST_MARIADB_REQUIRED=true` schlagen die Datenbanktests fehl, statt übersprungen zu werden. So laufen sie auch in der Pipeline (`.github/workflows/ci.yml`) bei jedem Pull Request und bei jedem Push nach `dev` und `main`. Außerdem baut und startet sie die Container-Images für Backend und Frontend. Hat ein Paket im Backend eine bekannte Sicherheitslücke, schlägt der Bau fehl. Für das Frontend meldet das ein eigener Job `audit` ab der Stufe hoch, damit eine neu bekannte Lücke nicht jeden Pull Request aufhält.

Neue Tests tragen die Nummer ihrer Anforderung. Alle Tests zu einer Anforderung, hier F01 (Einladung und Anmeldung):

```bash
dotnet test backend/BuergerbusAPI.sln -c Release --filter "Anforderung=F01"
```

Zum Schluss Testdatenbank und Postfach entfernen:

```bash
docker rm -f buergerbus-test-db buergerbus-test-mail
```

## Frontend

Die Rechenregeln der Oberfläche prüfen Tests mit Node, unabhängig von der Zeitzone des Rechners:

```bash
cd frontend
npm run test:ride-time
```

Die mobile Bedienung (F15) prüft Playwright in Chromium mit Smartphone-Breite (360 px) und Tablet-Breite (768 px): Anmeldung, Kalender und Tagesdialog, die eigene Fahrt, die Selbsteintragung auf offene Fahrten und die Profilseite. Die Tests starten Vite selbst und beantworten jede Anfrage an die API im Browser mit künstlichen Daten aus `frontend/e2e/mockApi.ts`; Backend und Datenbank braucht es dafür nicht. In jeder Ansicht prüfen sie außerdem, dass nichts abgeschnitten ist oder seitlich scrollt, dass kein Text in eine schmale Spalte gedrückt wird, dass Bedienelemente mindestens 44 × 44 px groß sind und Text mindestens 12 px. Auf den Stammdaten- und Verwaltungsseiten misst `e2e/touchTargets.spec.ts` die Bedienelemente, auch in den Dialogen; der Test läuft mit `npm run test:e2e`.

```bash
cd frontend
npx playwright install chromium
npm run test:mobile
npm run test:mobile -- --project=smartphone
```

Lesbarkeit und Kontraste (F20) prüft ein zweiter Satz Tests auf dem Smartphone (360 px) und am Bildschirm (1280 px), jeweils im hellen und im dunklen Design: Anmeldung mit falschem Passwort, „Passwort vergessen“, Monat, Woche und Tag, Tagesdialog, das Formular einer neuen Fahrt, die eigene Fahrt mit Fahrgästen und die Profilseite. [axe-core](https://github.com/dequelabs/axe-core) prüft dabei die Regeln von WCAG 2.1 Stufe A und AA, die ein Browser selbst prüfen kann, mit einem Kontrast von mindestens 4,5 : 1 für jeden Text, auch für große Schrift. Text, dessen Kontrast axe nicht bestimmen kann, etwa auf einem Farbverlauf, gilt als Fehler. Dazu misst der Test die Schrift: Grundschrift 16 px, mindestens die Hälfte des sichtbaren Texts in 16 px oder größer, nichts unter 14 px.

```bash
cd frontend
npm run test:readability
npm run test:e2e
```

In Tailwind ist `text-sm` deshalb 16 px und `text-xs` 14 px (`@theme` in `src/index.css`). Der dunkle Modus setzt die hellen Hinweisfarben in `src/index.css` auf dunkle Flächen mit heller Schrift. Die Farben der Fahrtstatus in `src/config/rideStatusConfig.ts` sind so gewählt, dass weiße Schrift darauf 4,5 : 1 erreicht.

Den Kalender (F10) prüft ein dritter Satz auf dem Smartphone und am Bildschirm: welche Tage Monat, Woche und Tag laden, der Tagesplan je Rolle, was auf dem Papier steht und wer Fahrten als Kalenderdatei (F11) speichern kann.

```bash
cd frontend
npm run test:calendar
```

`playwright install` lädt einmalig den Browser, der zur Playwright-Version in `package-lock.json` passt. Schlägt ein Test fehl, liegt die Aufzeichnung unter `frontend/test-results`; `npx playwright show-trace` mit dem Pfad der `trace.zip` spielt sie ab. In der Pipeline laufen alle Sätze mit `npm run test:e2e` im Job `e2e`.

## Abnahmeszenarien

Fünf Abläufe klickt Playwright so durch, wie es später Menschen tun: in der gebauten Oberfläche, mit dem echten Backend, einer leeren MariaDB und Mailpit als Postfach. Jeder Ablauf läuft am Bildschirm (1280 px) und in Smartphone-Breite (360 px). Dazu kommen ohne Nummer: der Tag eines Fahrers vom Anmelden bis zur abgeschlossenen Fahrt (F06, F15), die Mietanfrage vom Gast bis zur Antwort per E-Mail (F16), gleichzeitiges Bearbeiten von Stammdaten und einer Fahrt (F13), eine Serie (F09), ein gesperrter Bus mit abwesendem Fahrer (F04, F18, F19), Passwort vergessen und ändern (F01), Mitteilungen, ein Rollenwechsel und zwei Initiativen nebeneinander (F14) und die Testdaten (P3).

| Nr. | Ablauf | Anforderung |
| --- | ------ | ----------- |
| 1 | Einladung per E-Mail, Passwort setzen, anmelden; Link und falsches Passwort danach abgelehnt | F01 |
| 4 | Fahrt mit mehreren Fahrgästen anlegen; Disposition und Fahrer sehen alle Angaben | F06, F07 |
| 5 | Einen Fahrgast ändern und einen entfernen; alle anderen Angaben bleiben gleich | F07 |
| 6 | Abholung, Termin und Rückfahrt mit eigener Zeit speichern, ändern und anzeigen | F08 |
| 9 | Plätze bei mehreren Ein- und Ausstiegen; Überbelegung wird abgelehnt | F05 |

MariaDB und Postfach wie [oben](#tests) starten und `BUERGERBUS_TEST_MARIADB` setzen, dann die Tests starten:

```bash
cd frontend
npx playwright install chromium
npm run test:acceptance
npm run test:acceptance -- --project=desktop --grep @F08
```

Die Tests bauen die Oberfläche und starten Backend und Oberfläche selbst, auf den Ports 5080 und 4174. Jeder Lauf legt eine eigene Datenbank `buergerbus_e2e_…` an, jeder Test darin eine eigene Initiative mit Disposition, Fahrer und Bus. Alle Personen sind erfunden, alle Adressen enden auf `@example.invalid`. Die Datenbanken bleiben für die Fehlersuche stehen und verschwinden mit dem Container. In der Pipeline laufen die Szenarien im Job `acceptance`, ohne Zugangsdaten und ohne fremde Server.

Mit ihnen läuft `testdata.spec.ts`. Der Test ruft das Skript für die [Testdaten einer Testumgebung](docs/betrieb.md#testdaten) auf.

Zum Schluss Postfach und Datenbank entfernen:

```bash
docker rm -f buergerbus-test-mail buergerbus-test-db
```

## Sicherung und Wiederherstellung

`tests/start-restore.sh` sichert mit `start.sh` eine Wegwerf-Datenbank, spielt die Sicherung ein und prüft auch beschädigte und fremde Dateien. Es braucht Docker und Bash ab 4.2 und räumt seinen Container danach weg.

```bash
tests/start-restore.sh
```

## Container-Images

`tests/start-images.sh` startet die beiden Images für den Server mit `docker-compose.yml` und einer Wegwerf-Datenbank und fragt `/health/live`, die Startseite und deren Skript ab. Es braucht Docker und räumt danach auf. Nur bei einem Fehler zeigt es die Protokolle der Container.

```bash
docker build --tag buergerbus-backend backend
docker build --tag buergerbus-frontend --file frontend/Dockerfile.prod --build-arg VITE_API_BASE_URL=https://example.invalid frontend
tests/start-images.sh buergerbus-backend buergerbus-frontend
```

In der Pipeline liegen die Ergebnisse der Servertests, der Browsertests und der Abnahmeszenarien beim jeweiligen Lauf unter „Artifacts“, auch wenn ein Test fehlschlägt.

---

# API

Die Kommunikation erfolgt über eine REST-API.

Bei `ASPNETCORE_ENVIRONMENT=Development` sind die Swagger UI unter `http://localhost:5000/swagger` und das OpenAPI-Dokument unter `http://localhost:5000/swagger/v1/swagger.json` verfügbar.

Beispiel:

```http
GET /api/v1/rides?from=2027-03-01&to=2027-03-31
```

---

# Rollenmodell

| Rolle     | Berechtigungen |
| --------- | --- |
| Admin     | Vollzugriff auf alle Initiativen |
| Disponent | Verwaltet in der eigenen Initiative Fahrten, Fahrgäste, Fahrer, Fahrzeuge, Zieladressen, Mietanfragen und Rundmails, lädt Personen ein und vergibt Rollen außer Admin |
| Fahrer    | Sieht die Fahrten der Initiative, vollständig nur die eigenen, und übernimmt offene Fahrten, wenn die Initiative das erlaubt |
| Gast      | Sieht, wann Fahrzeuge belegt sind, stellt Mietanfragen |

Das eigene Profil verwaltet jede Person selbst. Ein Konto kann zwei Rollen haben. Einzelheiten stehen unter [Rollen und Rechte](docs/role-permissions.md).

---

# Lizenz

Dieses Projekt steht unter der **GNU General Public License v3.0 (GPLv3)**.

Weitere Informationen:

https://www.gnu.org/licenses/gpl-3.0.de.html

---

# Verwendete Open-Source-Lizenzen

| Technologie  | Lizenz             |
| ------------ | ------------------ |
| React        | MIT License        |
| Vite         | MIT License        |
| TypeScript   | Apache License 2.0 |
| ASP.NET Core | MIT License        |
| Tailwind CSS | MIT License        |

---

# Team

| Name                         | Aufgabe                                |
| ---------------------------- | -------------------------------------- |
| David Wolf                   | Use Case Diagramm                      |
| Rolf Philip Maximilian Faber | ER Diagramm                            |
| Julian Faber                 | UI-Entwurf                             |
| Gesamte Gruppe               | Technische Spezifikation & Entwicklung |

---

# Screenshots

## Kalenderübersicht

## Fahrzeugverwaltung

## Accountverwaltung

---

# Entwicklungsstatus

🚧 Projekt in Entwicklung

Geplante Erweiterungen:

* Erweiterte Statistiken

---

# Kontakt

HTW Berlin
Softwareentwicklungsprojekt SoSe 2026
Team 6 – Bürgerbus Digital
