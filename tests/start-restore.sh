#!/usr/bin/env bash
# Sichert mit start.sh eine Wegwerf-Datenbank und spielt die Sicherung wieder ein. Nur künstliche Daten.
# Braucht Docker, Bash ab 4.2 und gzip. Aufruf ohne Argumente, auch in der Pipeline.
set -Eeuo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
work="$(mktemp -d "${TMPDIR:-/tmp}/start-restore.XXXXXX")"
export COMPOSE_PROJECT_NAME="buergerbus-restore-test-$$"

cleanup() {
  docker ps --all --quiet --filter "label=com.docker.compose.project=$COMPOSE_PROJECT_NAME" | while read -r id; do
    docker rm --force --volumes "$id" >/dev/null
  done
  docker volume rm "${COMPOSE_PROJECT_NAME}_mariadb_data" >/dev/null 2>&1 || true
  docker network rm "${COMPOSE_PROJECT_NAME}_default" >/dev/null 2>&1 || true
  rm -rf -- "$work"
}
trap cleanup EXIT

die() { printf 'NICHT BESTANDEN: %s\n' "$*" >&2; exit 1; }
passed() { printf 'ok  %s\n' "$*"; }

cp "$root/start.sh" "$root"/docker-compose*.yml "$work/"
cp -R "$root/docker" "$work/docker"
cd "$work"
cat > .env <<'ENV'
ASPNETCORE_ENVIRONMENT=Staging
COMPOSE_PROFILES=staging
DB_NAME=restore_test
DB_USER=restore_user
DB_PASSWORD=synthetic-user-password
DB_ROOT_PASSWORD=synthetic-root-password
ENV
printf 'COMPOSE_PROJECT_NAME=%s\n' "$COMPOSE_PROJECT_NAME" >> .env

sql() {
  docker compose exec -T db sh -c 'MYSQL_PWD="$MYSQL_PASSWORD" exec mariadb --user="$MYSQL_USER" --default-character-set=utf8mb4 --skip-column-names "$MYSQL_DATABASE"' <<< "$1" 2>/dev/null
}
state() { sql 'SELECT Id, Name, HEX(Bild) FROM Probe ORDER BY Id; SHOW TABLES;'; }
backend_runs() {
  [[ -n "$(docker ps --quiet --filter "label=com.docker.compose.project=$COMPOSE_PROJECT_NAME" --filter 'label=com.docker.compose.service=backend-prod')" ]]
}
archives() { find backups -name '*.sql.gz' | wc -l | tr -d ' '; }

docker compose up --detach --wait db >/dev/null 2>&1 || die 'Die Datenbank startet nicht.'
image="$(docker compose images --quiet db)"
docker run --detach --label "com.docker.compose.project=$COMPOSE_PROJECT_NAME" --label com.docker.compose.service=backend-prod \
  --entrypoint sleep "$image" 600 >/dev/null

sql "CREATE TABLE Probe (Id INT PRIMARY KEY, Name VARCHAR(50), Bild BLOB); INSERT INTO Probe VALUES (1, 'Jörg „Test“', X'00FF27');"
before="$(state)"
./start.sh --backup >/dev/null
archive="$(find backups -name '*.sql.gz')"
# Seit der Sicherung: ein neuer Eintrag und eine Tabelle, wie sie ein Update der Anwendung anlegt.
sql "INSERT INTO Probe VALUES (2, 'Später', NULL); UPDATE Probe SET Name = 'Geändert' WHERE Id = 1; CREATE TABLE NachUpdate (Id INT);"
after="$(state)"

refused() {
  local label=$1 reason=$2 output
  shift 2
  if output="$(./start.sh "$@" <<< j 2>&1)"; then die "$label: angenommen. $output"; fi
  [[ "$output" == *"$reason"* ]] || die "$label: anderer Grund. $output"
  [[ "$(state)" == "$after" ]] && backend_runs && [[ "$(archives)" == 1 ]] || die "$label: trotzdem etwas geändert."
  passed "$label wird abgelehnt, nichts ist geändert"
}
printf 'kein Archiv' > kaputt.sql.gz
gzip -dc "$archive" | sed 's/restore_test/andere/g' | gzip > andere.sql.gz
gzip -dc "$archive" | head -n 20 | gzip > halb.sql.gz
refused 'Eine fehlende Datei' 'gibt es nicht' --restore fehlt.sql.gz
refused 'Eine beschädigte Datei' 'beschädigt' --restore kaputt.sql.gz
refused 'Die Sicherung einer anderen Datenbank' 'gehört nicht zur Datenbank restore_test' --restore andere.sql.gz
refused 'Eine unvollständige Sicherung' 'unvollständig' --restore halb.sql.gz
refused 'Ein Aufruf ohne Datei' '--restore <Sicherung>' --restore

./start.sh --restore "$archive" <<< n >/dev/null
[[ "$(state)" == "$after" ]] && backend_runs || die 'Trotz Nein geändert.'
passed 'Ohne Bestätigung bleibt alles, wie es ist'

# Aus einem anderen Ordner mit einem relativen Pfad.
output="$(cd backups && ../start.sh --restore "${archive#backups/}" <<< j)" || die "Einspielen gescheitert. $output"
[[ "$(state)" == "$before" ]] || die "Falscher Stand nach dem Einspielen: $(state)"
passed 'Der alte Stand ist zurück, die Tabelle des Updates ist weg'
if backend_runs; then die 'Das Backend läuft noch.'; fi
[[ "$output" == *'./start.sh --start'* ]] || die "Kein Hinweis auf den Start: $output"
passed 'Das Backend steht, bis jemand die passende Version startet'

[[ "$(archives)" == 2 ]] || die 'Der ersetzte Stand ist nicht gesichert.'
replaced="$(find backups -name '*.sql.gz' ! -name "${archive#backups/}")"
./start.sh --restore "$replaced" <<< j >/dev/null
[[ "$(state)" == "$after" ]] || die 'Der ersetzte Stand lässt sich nicht wieder einspielen.'
passed 'Der ersetzte Stand war vorher gesichert und lässt sich wieder einspielen'
