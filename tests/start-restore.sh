#!/usr/bin/env bash
# Sichert mit start.sh eine Wegwerf-Datenbank und spielt die Sicherung wieder ein. Nur künstliche Daten.
# Braucht Docker, Bash ab 4.2 und gzip. Aufruf ohne Argumente, auch in der Pipeline.
set -Eeuo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
work="$(mktemp -d "${TMPDIR:-/tmp}/start-restore.XXXXXX")"
export COMPOSE_PROJECT_NAME="buergerbus-restore-test-$$"

cleanup() {
  # Aufräumen ändert das Ergebnis nicht.
  set +e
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
# Sonst legt ihn unter Linux der Docker-Dienst als root an, und das Aufräumen darf ihn nicht löschen.
mkdir -p docker/mariadb/init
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
backend="$(docker run --detach --label "com.docker.compose.project=$COMPOSE_PROJECT_NAME" --label com.docker.compose.service=backend-prod \
  --entrypoint sleep "$image" 600)"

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
# Das Passwort im Datenbestand passt nicht mehr zu dem, mit dem der Container gestartet ist.
root_password() {
  docker compose exec -T db sh -c 'MYSQL_PWD="$1" exec mariadb --user=root' sh "$1" <<< "ALTER USER root@localhost IDENTIFIED BY '$2'"
}
root_password synthetic-root-password synthetic-changed-password
refused 'Ein falsches Passwort für root' 'DB_ROOT_PASSWORD' --restore "$archive"
root_password synthetic-changed-password synthetic-root-password

output="$(./start.sh --restore "$archive" <<< n)"
[[ "$(state)" == "$after" ]] && backend_runs || die 'Trotz Nein geändert.'
passed 'Ohne Bestätigung bleibt alles, wie es ist'

[[ "$output" != *Achtung* ]] || die "Warnung bei einer eigenen Sicherung: $output"
foreign="$(basename "${archive/_/-staging_}")"
cp "$archive" "$foreign"
output="$(./start.sh --restore "$foreign" <<< n)"
[[ "$output" == *"Achtung"*"${COMPOSE_PROJECT_NAME}_"* ]] || die "Keine Warnung vor einer fremden Sicherung: $output"
passed 'Vor einer Sicherung mit fremdem Projektnamen wird gewarnt'

# Ein Stellvertreter für docker beendet start.sh mitten in einem Schritt, wie es Strg+C oder ein Neustart täte.
real_docker="$(command -v docker)"
export real_docker
mkdir bin
cat > bin/docker <<'SH'
#!/usr/bin/env bash
if [[ "$*" != "$ABORT_AT "* ]]; then exec "$real_docker" "$@"; fi
if [[ "$ABORT_AT" == 'exec -i' ]]; then
  # Nur die erste Zeile kommt an: Die alte Datenbank ist weg, die neue noch nicht angelegt.
  head -n 1 | "$real_docker" "$@"
else
  "$real_docker" "$@"
fi
kill -TERM "$PPID"
SH
chmod +x bin/docker
aborted() { ABORT_AT="$1" PATH="$work/bin:$PATH" ./start.sh --restore "$2" <<< j 2>&1; }
saved_in() { sed -n 's/^Datenbank-Backup erstellt\. Datei //p' <<< "$1"; }

if output="$(aborted stop "$archive")"; then die "Trotz Abbruch durchgelaufen: $output"; fi
[[ "$(state)" == "$after" && "$(archives)" == 1 ]] || die 'Beim Anhalten des Backends schon etwas geändert.'
[[ "$output" == *'Das Backend steht'*'./start.sh --start'* ]] || die "Kein Hinweis auf das angehaltene Backend: $output"
docker start "$backend" >/dev/null
passed 'Nach einem Abbruch beim Anhalten steht da, dass das Backend steht'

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

if output="$(aborted 'exec -i' "$archive")"; then die "Trotz Abbruch durchgelaufen: $output"; fi
saved="$(saved_in "$output")"
[[ -f "$saved" && -z "$(state)" ]] || die "Der Abbruch kam an der falschen Stelle: $output"
[[ "$output" == *'unvollständig'*"$saved"* && "$output" != *'./start.sh --start'* ]] || die "Kein Hinweis auf die unvollständige Datenbank: $output"
passed 'Nach einem abgebrochenen Einspielen steht da, welche Sicherung zuerst einzuspielen ist'

# Jetzt fehlt die Datenbank ganz. Die zweite Frage bleibt einmal ohne Eingabe und einmal bei der Vorgabe.
for answers in j $'j\n'; do
  if output="$(./start.sh --restore "$saved" <<< "$answers" 2>&1)"; then die "Ohne zweites Ja angenommen: $output"; fi
  [[ "$output" == *'nicht sichern'*"$saved" && "$output" != *'./start.sh --start'* && -z "$(state)" ]] || die "Kein Hinweis auf die fehlende Sicherung: $output"
done
passed 'Lässt sich der jetzige Stand nicht sichern, wird ohne zweites Ja nichts eingespielt'
if ./start.sh --backup >/dev/null 2>&1; then die 'Eine gescheiterte Sicherung meldet Erfolg.'; fi
passed 'Eine gescheiterte Sicherung meldet einen Fehler'
restored_without_backup() {
  local output
  output="$(./start.sh --restore "$saved" <<< $'j\nj' 2>&1)" || die "$1: nicht eingespielt. $output"
  [[ "$output" == *'nicht sichern'* && "$(state)" == "$after" ]] || die "$1: falscher Stand. $output"
  passed "$1: Mit zweitem Ja ist der alte Stand wieder da"
}
restored_without_backup 'Fehlende Datenbank'
sql 'CREATE VIEW Kaputt AS SELECT Id FROM NachUpdate; DROP TABLE NachUpdate;'
# Der Abbruch kommt hier mitten in der zweiten Frage.
mkfifo antworten
./start.sh --restore "$saved" < antworten > ausgabe.txt 2>&1 &
exec 3> antworten
echo j >&3
for _ in {1..300}; do ! grep -q 'nicht sichern' ausgabe.txt || break; sleep 0.1; done
kill -TERM "$!"
exec 3>&-
if wait "$!"; then die 'Trotz Abbruch durchgelaufen.'; fi
output="$(cat ausgabe.txt)"
[[ "$output" == *'Das Backend steht'* && "$output" != *'./start.sh --start'* ]] || die "Kein Hinweis nach dem Abbruch bei der zweiten Frage: $output"
passed 'Auch nach einem Abbruch bei dieser Frage steht da, dass das Backend steht'
restored_without_backup 'Beschädigte Datenbank'

# Reißt die Verbindung zum Server ab, liest niemand mehr mit, und jede Ausgabe scheitert.
(trap '' PIPE; aborted 'exec -i' "$archive") | sed '/^Datenbank-Backup erstellt/q' >/dev/null || true
[[ -z "$(state)" ]] || die 'Der Abbruch kam an der falschen Stelle.'
[[ ! -e .buergerbus-start.lock ]] || die 'Die Sperre ist geblieben, das nächste Einspielen würde abgelehnt.'
restored_without_backup 'Abgerissene Verbindung'

# Diese Datei besteht alle Prüfungen, erst die Datenbank lehnt sie ab.
gzip -dc "$archive" | sed 's/^CREATE TABLE/KAPUTT/' | gzip > "${archive#backups/}"
if output="$(./start.sh --restore "${archive#backups/}" <<< j 2>&1)"; then die "Fehler nicht erkannt: $output"; fi
saved="$(saved_in "$output")"
[[ "$output" == *'Das Einspielen ist fehlgeschlagen'*'unvollständig'*"$saved" && "$output" != *'./start.sh --start'* ]] || die "Kein Hinweis nach dem Fehler: $output"
# Der zweite Versuch sichert vorher den unvollständigen Stand. Zu empfehlen bleibt die Sicherung von davor.
if output="$(./start.sh --restore "${archive#backups/}" <<< j 2>&1)"; then die "Fehler nicht erkannt: $output"; fi
[[ -f "$(saved_in "$output")" && "$output" == *'unvollständig'*"$saved" ]] || die "Der zweite Versuch nennt nicht mehr die gute Sicherung: $output"
passed 'Nach zwei gescheiterten Versuchen steht da noch die Sicherung von vor dem ersten'
if output="$(./start.sh --start <<< n 2>&1)"; then die "Mit unvollständiger Datenbank gestartet: $output"; fi
[[ "$output" == *'unvollständig'*"$saved"*'Nichts gestartet'* ]] || die "Keine Warnung vor dem Starten: $output"
passed 'Vor dem Starten mit unvollständiger Datenbank wird gewarnt'
if output="$(./start.sh --restore "$archive" <<< n 2>&1)"; then :; else die "Ablehnen ist kein Fehler: $output"; fi
[[ "$output" == *'unvollständig'*"$saved"*'Nichts geändert'* ]] || die "Bei einer anderen Sicherung fehlt der Hinweis auf die richtige: $output"
output="$(./start.sh --restore "$saved" <<< n 2>&1)" || die "Ablehnen ist kein Fehler: $output"
[[ "$output" != *'Ein früheres Einspielen'* ]] || die "Der Hinweis kommt auch bei der richtigen Sicherung: $output"
passed 'Wer eine andere Sicherung nimmt, erfährt vorher, welche die richtige ist'
./start.sh --restore "$saved" <<< j >/dev/null
[[ "$(state)" == "$after" ]] || die 'Der Stand vor dem Fehler lässt sich nicht wieder einspielen.'
passed 'Nach einem gescheiterten Einspielen bringt die genannte Sicherung den alten Stand zurück'
if output="$(./start.sh --start <<< n 2>&1)"; then die "Unerwartet gestartet: $output"; fi
[[ "$output" == *'In .env fehlen Angaben'* && "$output" != *'unvollständig'* ]] || die "Die Warnung vor dem Starten ist geblieben: $output"
passed 'Danach warnt der Start nicht mehr'
printf '%s\n' "$saved" > backups/.unvollstaendig
if output="$(./start.sh --start <<< j 2>&1)"; then die "Unerwartet gestartet: $output"; fi
[[ "$output" == *'unvollständig'*"$saved"* && ! -e backups/.unvollstaendig ]] || die "Nach dem Ja gilt die alte Sicherung weiter als die richtige: $output"
passed 'Wer trotzdem startet, bekommt die alte Sicherung später nicht mehr empfohlen'
