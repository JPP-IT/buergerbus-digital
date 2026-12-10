# Umstieg auf .NET 10

Die API verwendet .NET 10 LTS und EF Core 10.0.16. Der Provider `Microting.EntityFrameworkCore.MySql` 10.0.14 bindet MariaDB an. Das Compose-Setup verwendet `mariadb:11.4.5`. Bei konfigurierter Datenbankverbindung prüft EF beim Backendstart die Migrationshistorie und führt ausstehende Migrationen aus. [ASP.NET-Core-Migrationsanleitung](https://learn.microsoft.com/en-us/aspnet/core/migration/90-to-100?view=aspnetcore-10.0) · [NuGet-Paket des Providers](https://www.nuget.org/packages/Microting.EntityFrameworkCore.MySql/10.0.14)

## Build und automatisierte Tests

Benötigt werden das .NET 10 SDK und Zugriff auf die NuGet-Paketquelle. Die PowerShell-Befehle laufen ab dem Repository-Stamm. Die HTTP-Tests benötigen keinen Datenbankserver. Der Testlauf überspringt die MariaDB-Tests, solange `BUERGERBUS_TEST_MARIADB` leer ist.

```powershell
dotnet --list-sdks
dotnet restore .\backend\BuergerbusAPI.sln
dotnet build .\backend\BuergerbusAPI.sln -c Release --no-restore
dotnet test .\backend\BuergerbusAPI.sln -c Release --no-build
```

Für die Frontend-Prüfung in `frontend` Node.js 24.24.0 LTS verwenden und `npm ci`, `npm run lint`, `npm run test:ride-time` sowie `npm run build` ausführen. Für einen Browserlauf muss `VITE_API_BASE_URL` beim Build auf die Adresse des Test-Backends oder Test-Proxys zeigen. Beide Frontend-Images binden Node 24.24.0 fest ein und installieren die Versionen aus `package-lock.json`. Der Patch enthält die Sicherheitskorrekturen vom 09.12.2026. [Node.js-Sicherheitsmeldung](https://nodejs.org/en/blog/vulnerability/december-2026-security-releases) · [Offizielle Node-Docker-Images](https://hub.docker.com/_/node)

Für den MariaDB-Lauf wird ein separater lokaler Datenbankserver benötigt. Die Suite legt pro Test ein eigenes Schema mit künstlichen Daten an und räumt es wieder auf. Die Verbindung muss deshalb eine Anmeldung mit Rechten zum Erstellen und Löschen dieser Schemas erlauben. Das Beispiel startet dafür einen kurzlebigen Docker-Container auf Port 3307. [MariaDB-Container-Healthcheck](https://mariadb.com/kb/en/using-healthcheck-sh/)

```powershell
docker run --rm -d --name buergerbus-p6-db -e MARIADB_ROOT_PASSWORD=p6-test-only -p 127.0.0.1:3307:3306 mariadb:11.4.5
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

Eine lokale `.env` mit künstlichen Zugangsdaten und Mailpit wie im [README](../README.md#development-starten) vorbereiten. Für einen vollständigen Lauf zwei Testinitiativen und Konten für Admin, Disposition, Fahrer und Gast anlegen.

```powershell
docker compose --profile dev config --quiet
docker compose --profile dev build --pull backend-dev frontend-dev
docker compose --profile dev up -d backend-dev mailpit
docker compose --profile dev up -d --no-deps --force-recreate --renew-anon-volumes frontend-dev
docker compose --profile dev exec frontend-dev node --version
docker compose --profile dev logs --tail 100 backend-dev
Invoke-RestMethod 'http://localhost:5000/swagger/v1/swagger.json' | Select-Object openapi, info
```

`--renew-anon-volumes` erneuert beim Umstieg das anonyme `node_modules`-Volume des Dev-Frontends. Für den Produktionsbuild mit der Staging-Konfiguration `docker compose --progress plain --profile staging build --pull --no-cache frontend-prod` ausführen und die im Build-Log ausgegebene Node-Version kontrollieren.

- Unter `/swagger` das API-Dokument und die JWT-Autorisierung prüfen. Eine geschützte Anfrage an `GET /api/v1/rides` ohne Token erhält HTTP 401. [ASP.NET-Core-OpenAPI-Dokumentation](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/openapi/using-openapi-documents?view=aspnetcore-10.0)
- Mit dem Admin Initiativen und Rollen abrufen. Als Disposition eine Fahrt anlegen und bearbeiten. Bei einem direkten API-Aufruf für eine fremde Initiative prüfen, dass der Zugriff abgewiesen wird.
- Als Fahrer die zugewiesene Fahrt öffnen und als Gast die Kalenderübersicht prüfen. Die Gastansicht enthält ausschließlich die für diese Rolle vorgesehenen Angaben.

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

## Gemeinsamer Prüfstand vom 10.12.2026

| Prüfung | Ergebnis |
| --- | --- |
| Frontend unter Node.js 24.24.0 | `npm ci`, Lint, Zeittests und Produktionsbuild bestanden. Nach der Lockfile-Korrektur stimmten alle 64 Build-Dateien per SHA-256 mit dem im Browser geprüften Build überein. |
| Backend unter .NET 10 | Release-Build und Publish erfolgreich, 7 von 7 API- und MariaDB-Tests bestanden. |
| Browser und SMTP | Edge prüfte Login, Zugriff auf das Dashboard, Sitzungserneuerung mit Cookie-Rotation und Logout. Der Passwort-Reset erreichte den lokalen SMTP-Testserver. Die Outbox in MariaDB meldete `Sent`. |
| Offizielle Node-Images | Die Registry lieferte `node:24.24.0` und `node:24.24.0-alpine` für den Abruf. |
| Compose-Konfiguration | `config --quiet` für Dev, Staging und Prod mit den jeweiligen Beispiel-Umgebungsdateien bestanden. |
| npm-Audit | `cross-spawn` wurde im Lockfile von 7.0.6 auf 7.1.2 aktualisiert. Der erneute Audit meldete 0 kritische, 9 hohe und 10 mittlere Befunde. Bei `--omit=dev` meldete er 7 hohe Befunde. [Advisory zu cross-spawn](https://github.com/advisories/GHSA-ghv9-86vm-4v8m) |
| Linux-Container-Build und Compose-Start | Auf dem Prüfhost fehlt eine Docker-Engine. Der Lauf auf dem Docker-Testhost steht aus. |

## Rückkehr zur vorherigen Version

Vor der ersten Auslieferung das bisherige Backend-Image und eine wiederherstellbare MariaDB-Sicherung bereithalten. Wenn das Schema zum alten Backend kompatibel ist, kann dessen Image mit der vorhandenen Datenbank erneut gestartet werden. Falls eine Datenbankwiederherstellung erforderlich ist, die Sicherung in eine separate Instanz einspielen, seit der Sicherung erfolgte Schreibvorgänge berücksichtigen und erst nach erfolgreichem Smoke-Test umschalten. Die bestehende Migrationstabelle bleibt Teil der Sicherung. [Microsoft zu Schemaänderungen und Rückmigrationen](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying)
