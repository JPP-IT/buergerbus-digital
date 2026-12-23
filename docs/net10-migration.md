# Umstieg auf .NET 10

Die API verwendet .NET 10 LTS und EF Core 10.0.16. Der Provider `Microting.EntityFrameworkCore.MySql` 10.0.14 bindet MariaDB an. Das Compose-Setup verwendet `mariadb:11.4.14`. Bei konfigurierter Datenbankverbindung prüft EF beim Backendstart die Migrationshistorie und führt ausstehende Migrationen aus. [ASP.NET-Core-Migrationsanleitung](https://learn.microsoft.com/en-us/aspnet/core/migration/90-to-100?view=aspnetcore-10.0) · [NuGet-Paket des Providers](https://www.nuget.org/packages/Microting.EntityFrameworkCore.MySql/10.0.14)

## Build und automatisierte Tests

Benötigt werden das .NET 10 SDK und Zugriff auf die NuGet-Paketquelle. Die PowerShell-Befehle laufen ab dem Repository-Stamm. Die HTTP-Tests benötigen keinen Datenbankserver. Der Testlauf überspringt die MariaDB-Tests, solange `BUERGERBUS_TEST_MARIADB` leer ist.

```powershell
dotnet --list-sdks
dotnet restore .\backend\BuergerbusAPI.sln
dotnet build .\backend\BuergerbusAPI.sln -c Release --no-restore
dotnet test .\backend\BuergerbusAPI.sln -c Release --no-build
```

Für die Frontend-Prüfung in `frontend` Node.js 24.24.0 LTS verwenden und `npm ci`, `npm run lint`, `npm run test:settings`, `npm run test:ride-time` sowie `npm run build` ausführen. `npm audit --audit-level=high` prüft die Abnahmegrenze für hohe und kritische Befunde. Für einen Browserlauf muss `VITE_API_BASE_URL` beim Build auf die Adresse des Test-Backends oder Test-Proxys zeigen. Beide Frontend-Images binden Node 24.24.0 fest ein und installieren die Versionen aus `package-lock.json`. Der Patch enthält die Sicherheitskorrekturen vom 09.12.2026. [Node.js-Sicherheitsmeldung](https://nodejs.org/en/blog/vulnerability/december-2026-security-releases) · [Offizielle Node-Docker-Images](https://hub.docker.com/_/node)

Für den MariaDB-Lauf wird ein separater lokaler Datenbankserver benötigt. Die Suite legt je Testklasse ein eigenes Schema mit künstlichen Daten an (in `MariaDbSmokeTests` je Testfall) und räumt es wieder auf. Die Verbindung muss deshalb eine Anmeldung mit Rechten zum Erstellen und Löschen dieser Schemas erlauben, dazu mit dem Recht `TRIGGER`, weil `RetentionCleanupTests` Trigger anlegt. Mit eingeschaltetem Binärprotokoll braucht eine Anmeldung ohne `SUPER` außerdem `log_bin_trust_function_creators=1`. `root` im Container unten reicht. Das Beispiel startet dafür einen kurzlebigen Docker-Container auf Port 3307. [MariaDB-Container-Healthcheck](https://mariadb.com/kb/en/using-healthcheck-sh/)

```powershell
docker run --rm -d --name buergerbus-p6-db -e MARIADB_ROOT_PASSWORD=p6-test-only -p 127.0.0.1:3307:3306 mariadb:11.4.14
docker exec buergerbus-p6-db healthcheck.sh --connect --innodb_initialized
```

Den Healthcheck bei Bedarf wiederholen, bis er erfolgreich ist. Danach die Tests mit der temporären Verbindung ausführen.

```powershell
$env:BUERGERBUS_TEST_MARIADB = 'Server=127.0.0.1;Port=3307;User ID=root;Password=p6-test-only;'
dotnet test .\backend\BuergerbusAPI.sln -c Release --no-build
Remove-Item Env:\BUERGERBUS_TEST_MARIADB
docker stop buergerbus-p6-db
```

## MariaDB-Kompatibilität

Die Design-Time-Prüfung läuft in `backend`. Das lokale Tool-Manifest wählt die zum Projekt passende `dotnet-ef`-Version. Der Modellvergleich prüft das aktuelle Modell gegen den Migrations-Snapshot. Das SQL-Skript dokumentiert die Schritte und prüft beim Anwenden anhand der Migrationstabelle, welche Migrationen fehlen. [EF-CLI-Referenz](https://learn.microsoft.com/en-us/ef/core/cli/dotnet) · [Anwenden von EF-Migrationen](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying)

```powershell
Push-Location .\backend
dotnet tool restore
dotnet ef migrations list --no-connect
dotnet ef migrations has-pending-model-changes
dotnet ef migrations script --idempotent --output (Join-Path ([System.IO.Path]::GetTempPath()) 'buergerbus-p6-migrations.sql')
Pop-Location
```

Die Integrationstests starten die API auf einem leeren Schema und auf einem Schema mit den bisherigen Migrationen und künstlichen Bestandsdaten. In beiden Fällen melden sich Admin, Disponent, Fahrer und Gast per JWT an. Geprüft werden der initiativenübergreifende Lesezugriff für den Admin, das Anlegen und Bearbeiten durch den Disponenten, die zugewiesene Fahrt für den Fahrer und die reduzierte Kalenderansicht für den Gast. Die Übernahme einer tatsächlich unter EF Core 8 erzeugten Datenbank wird zusätzlich mit der vorherigen Anwendungsversion geprüft.

| Ausgangslage | Prüfschritt und erwartetes Ergebnis |
| --- | --- |
| Leere MariaDB-Datenbank | Das .NET-10-Backend startet und wendet die vorhandene Migrationskette an. `__EFMigrationsHistory` führt jede Migration einmal auf. Das Initialisieren einer lokalen Testinstanz legt die Rollen und das Test-Adminkonto an. |
| Mit der .NET-8-Version angelegte Datenbank | Die vorherige Version mit einer separaten Testdatenbank starten und synthetische Fahrten, Fahrzeuge und Benutzer erfassen. Anschließend das .NET-10-Backend mit derselben Datenbank starten. Migrations-IDs und vorhandene Datensätze vergleichen. Vorhandene Fahrten lassen sich lesen und ändern. Auch nach einem zweiten Start steht jede Migrations-ID genau einmal in der Historie. |

```sql
SELECT MigrationId, ProductVersion FROM __EFMigrationsHistory ORDER BY MigrationId;
```

## Manueller Smoke-Test

Auf dem Linux-Docker-Testhost mit separaten Test-Volumes eine `.env` mit künstlichen Zugangsdaten und Mailpit wie im [README](../README.md#development-starten) vorbereiten. Für den vollständigen Lauf zwei Testinitiativen und Konten für Admin, Disposition, Fahrer und Gast anlegen. Die Compose-Datei verwendet feste Containernamen. Den Teststack auf einem Host ohne laufende Instanz mit denselben Namen starten.

```bash
docker compose --profile dev config --quiet
docker compose --profile dev build --pull backend-dev frontend-dev
docker compose --profile dev up -d --wait --wait-timeout 240 backend-dev mailpit phpmyadmin
docker compose --profile dev up -d --wait --wait-timeout 120 --no-deps --force-recreate --renew-anon-volumes frontend-dev
docker compose --profile dev ps
docker compose --profile dev exec backend-dev dotnet --list-runtimes
docker compose --profile dev exec backend-dev dotnet BuergerbusAPI.dll --healthcheck
docker compose --profile dev exec frontend-dev node --version
docker compose --profile dev exec frontend-dev npm ls vite
docker compose --profile dev logs --tail 100 backend-dev
curl -fsS http://localhost:5000/swagger/v1/swagger.json
```

`--renew-anon-volumes` erneuert das anonyme `node_modules`-Volume des Dev-Frontends, damit der Container die aktualisierten npm-Abhängigkeiten lädt. Starte die [Staging-Umgebung](../README.md#staging-und-production) mit `./start.sh` und ihrer eigenen `.env`. Über die Staging-Adresse nach dem Login die Sitzung erneuern, die Kernabläufe prüfen und für `/swagger` sowie `/swagger/v1/swagger.json` HTTP 404 erwarten.

- Unter `/swagger` das API-Dokument und die JWT-Autorisierung prüfen. Eine geschützte Anfrage an `GET /api/v1/rides` ohne Token erhält HTTP 401. [ASP.NET-Core-OpenAPI-Dokumentation](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/openapi/using-openapi-documents?view=aspnetcore-10.0)
- Mit dem Admin Initiativen und Rollen abrufen. Als Disposition eine Fahrt anlegen und bearbeiten. Bei einem direkten API-Aufruf für eine fremde Initiative prüfen, dass der Zugriff abgewiesen wird.
- Als Fahrer die zugewiesene Fahrt öffnen und als Gast die Kalenderübersicht prüfen. Die Gastansicht enthält ausschließlich die für diese Rolle vorgesehenen Angaben.

## Image-Updates und Dependabot

Die Dockerfiles und Compose binden alle neun referenzierten Images an exakte Tags und Multi-Arch-Digests. Auch mit `--pull` wird der festgelegte Digest geladen. Neue Versionen oder Digests werden über einen geprüften PR freigegeben und anschließend bewusst ausgerollt. Sichere vor der Aktualisierung MariaDB, die `.env` und gegebenenfalls das Caddy-Datenvolume. Teste das Update in Staging. [Docker zu Image-Digests](https://docs.docker.com/build/building/best-practices/#pin-base-image-versions)

Das Backend prüft unter `/health/ready` die Erreichbarkeit von MariaDB und antwortet mit HTTP 200 oder 503. `/health/live` antwortet ohne Datenbank, solange das Backend läuft (siehe [Überwachung](../README.md#überwachung)). Compose prüft die Bereitschaft des Backends per lokalem .NET-Aufruf. Beide Frontends warten beim Start auf diesen Status. MariaDB verwendet den Healthcheck des offiziellen Images. Bei übernommenen Docker-Datenverzeichnissen prüfen, ob der vom Image eingerichtete Healthcheck-Zugang vorhanden ist. Mailpit verwendet seinen eingebauten Healthcheck. [MariaDB-Healthcheck](https://mariadb.com/docs/server/server-management/automated-mariadb-deployment-and-administration/docker-and-mariadb/using-healthcheck-sh)

Die [Dependabot-Konfiguration](../.github/dependabot.yml) sieht wöchentliche Versions-PRs nach `dev` vor. GitHub liest die Konfiguration aus dem Standardbranch und erstellt Sicherheits-PRs gegen diesen Branch. Freigabe, Merge und Rollout erfolgen manuell. [GitHub zum Zielbranch](https://docs.github.com/en/code-security/reference/supply-chain-security/dependabot-options-reference#target-branch)

## Prüfstand vom 09.12.2026

| Prüfung | Ergebnis |
| --- | --- |
| Release-Build und Publish | Mit .NET SDK 10.0.401 lokal erfolgreich. |
| API- und MariaDB-Tests | 7 von 7 bestanden. Geprüft wurden OpenAPI, Authentifizierung und die Kernabläufe aller vier Rollen gegen eine lokale MariaDB 11.4.5. |
| EF-Modell und SQL | Keine ausstehenden Modelländerungen. Die Schemaanweisungen aller sieben Migrationen stimmen mit der Ausgabe von EF Core 8 überein. |
| Leere MariaDB 11.4.5 | EF Core 10.0.16 hat alle sieben Migrationen angewendet. |
| MariaDB 11.4.5 aus EF Core 8 | Das Schema wurde mit dem Ausgangsstand `a8843a5` und EF Core 8.0.26 erzeugt. Unter EF Core 10 blieben alle sieben Historieneinträge und der synthetische Datensatz erhalten. |
| Frontend-Zeittest | `npm run test:ride-time` bestanden. |
| Container-Build und Browser-Smoke-Test | Auf dem Prüfhost stand keine Docker-Engine zur Verfügung. |

Der [Testprotokoll-Entwurf](testprotokoll.md) liefert ein Format für weitere Abnahmeläufe.

## Gemeinsamer Prüfstand vom 10.12.2026 vor P6.4

| Prüfung | Ergebnis |
| --- | --- |
| Frontend unter Node.js 24.24.0 | `npm ci`, Lint, Zeittests und Produktionsbuild bestanden. Nach der Lockfile-Korrektur stimmten alle 64 Build-Dateien per SHA-256 mit dem im Browser geprüften Build überein. |
| Backend unter .NET 10 | Release-Build und Publish erfolgreich, 7 von 7 API- und MariaDB-Tests bestanden. |
| Browser und SMTP | Edge prüfte Login, Zugriff auf das Dashboard, Sitzungserneuerung mit Cookie-Rotation und Logout. Der Passwort-Reset erreichte den lokalen SMTP-Testserver. Die Outbox in MariaDB meldete `Sent`. |
| Offizielle Node-Images | Die Registry lieferte `node:24.24.0` und `node:24.24.0-alpine` für den Abruf. |
| Compose-Konfiguration | `config --quiet` für Dev, Staging und Prod mit den jeweiligen Beispiel-Umgebungsdateien bestanden. |
| npm-Audit | `cross-spawn` wurde im Lockfile von 7.0.6 auf 7.1.2 aktualisiert. Der erneute Audit meldete 0 kritische, 9 hohe und 10 mittlere Befunde. Bei `--omit=dev` meldete er 7 hohe Befunde. [Advisory zu cross-spawn](https://github.com/advisories/GHSA-ghv9-86vm-4v8m) |
| Linux-Container-Build und Compose-Start | Auf dem Prüfhost fehlt eine Docker-Engine. Der Lauf auf dem Docker-Testhost steht aus. |

## P6.4-Prüfstand vom 10.12.2026

| Prüfung | Ergebnis |
| --- | --- |
| Frontend | Vite 8.4.2, React Router 7.18.7 und Zod 4.6.7. Installation, Lint, Zeittests, Produktionsbuild und HTTP-Healthcheck des Vite-Dev-Servers unter Node.js 24.24.0 bestanden. |
| npm-Audit | 0 kritische und 0 hohe Befunde. Der vollständige Audit meldet 9 mittlere Befunde in der Entwicklungs-Toolchain. `npm audit --omit=dev` meldet 0 Befunde. |
| Backend und Datenbank | SDK 10.0.405, Runtime 10.0.16, MariaDB 11.4.14. Release-Build mit 0 Warnungen, Publish und 8 von 8 Tests bestanden. |
| Backend-Healthcheck | Die API liefert HTTP 503 ohne Datenbank und 200 mit MariaDB. Der lokale CLI-Aufruf lieferte Exitcode 1 ohne laufendes Backend und Exitcode 0 bei erreichbarem Backend und Datenbank. |
| Browser und SMTP | Login, Dashboard, Sitzungserneuerung, Logout und Versand der Passwort-Reset-Mail lokal mit künstlichen Daten bestanden. |
| Images, Compose und Dependabot | Alle neun Digests in den Registries verifiziert. Compose-Konfigurationen für Dev, Staging und Prod und Dependabot-YAML validiert. |
| Linux-Docker-Lauf | Auf dem Docker-Testhost vor dem Merge in `dev` durchführen. Die Prüfung mit der freigegebenen anonymisierten Demo-Kopie gehört zur Datenbankabnahme. |

## Rückkehr zur vorherigen Version

Vor der ersten Auslieferung das bisherige Backend-Image und eine wiederherstellbare MariaDB-Sicherung bereithalten. Wenn das Schema zum alten Backend kompatibel ist, kann dessen Image mit der vorhandenen Datenbank erneut gestartet werden. Falls eine Datenbankwiederherstellung erforderlich ist, die Sicherung in eine separate Instanz einspielen, seit der Sicherung erfolgte Schreibvorgänge berücksichtigen und erst nach erfolgreichem Smoke-Test umschalten. Die bestehende Migrationstabelle bleibt Teil der Sicherung. [Microsoft zu Schemaänderungen und Rückmigrationen](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying)
