# Betrieb

Für die Person, die Bürgerbus Digital auf dem Server aktualisiert. Installation und Konfiguration stehen im [README](../README.md#installation-und-deployment). Alle Befehle laufen im Ordner der Installation.

## Aktualisieren

1. **Laufende Version notieren.** Sie steht auch in der Anwendung unter „Einstellungen“ ganz unten (nur für Admins).

   ```bash
   git describe --tags --always
   ```

2. **Änderungen lesen.** [CHANGELOG.md](../CHANGELOG.md) nennt, was neu ist und worauf beim Aktualisieren zu achten ist.
3. **Datenbank sichern.** Die Ausgabe nennt die Datei. Lege sie zusammen mit `.env` an einen geschützten Ort außerhalb des Servers.

   ```bash
   ./start.sh --backup
   ```

4. **Neue Version holen.** Für einen bestimmten Stand statt `git pull` erst `git fetch --tags` und dann `git switch --detach <Version>`.

   ```bash
   git pull --ff-only
   ```

5. **Starten.** Der Assistent baut die Container neu. Das Backend bringt die Datenbank beim Start selbst auf den neuen Stand. Während des Wechsels ist die Anwendung kurz nicht erreichbar.

   ```bash
   ./start.sh --start
   ```

6. **[Kurzprüfung](#kurzprüfung) machen.** Wer die Anwendung noch offen hat, lädt die Seite neu.

Startet die neue Version nicht oder fällt die Kurzprüfung durch, geh zurück.

## Zurückgehen

Eine ältere Version kennt die Änderungen einer neueren an der Datenbank nicht. Ob es welche gab, zeigt dieser Befehl mit den beiden Versionen:

```bash
git diff --stat <alte Version> <neue Version> -- backend/Migrations
```

**Keine Ausgabe:** Die Datenbank passt zu beiden Versionen, es geht nichts verloren. Weiter mit Schritt 2.

**Es erscheinen Dateien:** Die Datenbank muss mit zurück. Was seit der Sicherung eingegeben wurde, fehlt danach.

1. Sicherung von vor dem Update einspielen, siehe [unten](#sicherung-einspielen). Noch mit dem `start.sh` der neuen Version, denn ältere können das nicht.
2. Zur alten Version wechseln und starten:

   ```bash
   git switch --detach <alte Version>
   ./start.sh --start
   ```

3. [Kurzprüfung](#kurzprüfung) machen. Um später wieder zu aktualisieren, zuerst `git switch main`.

## Sicherung einspielen

```bash
./start.sh --restore backups/<Datei>.sql.gz
```

Der Assistent prüft zuerst, ob die Datei vollständig ist und zur Datenbank dieser Installation gehört, und fragt dann nach. Danach stoppt er das Backend, sichert den jetzigen Stand und ersetzt die ganze Datenbank. Schlägt etwas fehl, lässt sich diese letzte Sicherung genauso einspielen.

Das Backend bleibt danach gestoppt. Wechsle zu der Version, zu der die Sicherung gehört, und starte mit `./start.sh --start`. Eine neuere Version geht auch, sie bringt die Datenbank beim Start auf ihren Stand.

Mit dem alten Stand kommt auch zurück, was seitdem gelöscht oder geändert wurde:

- Konten, die seitdem gelöscht oder inaktiv gesetzt wurden, sind wieder da und aktiv, ebenso alte Rollen und Passwörter. Setze sie erneut inaktiv.
- Daten, deren [Löschfrist](data-retention.md) inzwischen um ist, löscht der nächste tägliche Lauf wieder. Fahrgäste, die jemand von Hand gelöscht hat, musst du noch einmal löschen.
- Mails, die beim Sichern noch warteten, gehen noch einmal hinaus.

**Auf einem neuen Server:** Repository klonen, die gesicherte `.env` in den Ordner legen, einmal `./start.sh --start`, dann die Sicherung einspielen und noch einmal starten.

## Sicherungen aufbewahren

`./start.sh --backup` sichert nur auf Aufruf und löscht keine alten Dateien. Für regelmäßige Sicherungen richtest du auf dem Server einen Zeitplan ein, zum Beispiel mit `cron`. Kopiere die Dateien auf ein anderes System und lösche sie nach der Frist, die für die Daten darin vereinbart ist. Probiere das Einspielen ab und zu auf einer Testumgebung aus.

## Kurzprüfung

Nach jeder Lieferung, zuerst auf der Testumgebung:

| Prüfung | Erwartet |
| --- | --- |
| Vor dem Update gesichert, Liste der Änderungen gelesen | Datei liegt in `backups/` und außerhalb des Servers |
| `https://<Domain>/health/ready` | HTTP 200 |
| Anmelden als Admin, Disposition, Fahrer und Gast | Jede Rolle landet auf ihrer Startseite |
| Als Disposition eine Fahrt mit einem Fahrgast anlegen, danach löschen | Sie erscheint im Kalender und verschwindet wieder |
| Als Admin unter „E-Mail“ eine Vorlage öffnen und eine Testmail schicken | Sie kommt an, in Staging mit Mailpit im Testpostfach |
| Einstellungen, ganz unten | Dort steht die neue Version. Notiere sie mit Datum |

## Testdaten

Für eine Testumgebung legt ein Skript drei erfundene Initiativen an, jede mit vier Konten (Disposition, zwei Fahrer, Gast), zwei Fahrzeugen, sechs Stammgästen, zwei Zieladressen und sechs Fahrten der nächsten Tage. Es läuft auf dem eigenen Rechner, braucht nur Node ab Version 22 und fragt nach der Anmeldung eines Admins:

```bash
node tests/testdaten.mjs https://<Testumgebung>
```

Passwörter vergibt es nicht. Jedes Konto bekommt eine Einladung an eine Adresse unter `example.invalid`, die es nicht gibt. Mit Mailpit liegen die Einladungen im [Testpostfach](../README.md#e-mail--und-smtp-konfiguration), dort öffnest du den Link und vergibst das Passwort. Der Link gilt sieben Tage. Einen weiteren Satz gibt es mit `--zusatz=<Kürzel>`. Zum Aufräumen löscht ein Admin zuerst die Konten und dann die drei Initiativen, sonst kommen die Konten zur Initiative „Default“.

In Production gehören keine Testdaten.
