# Betrieb

Für die Person, die Bürgerbus Digital auf dem Server aktualisiert. Installation und Konfiguration stehen im [README](../README.md#installation-und-deployment). Alle Befehle laufen im Ordner der Installation.

## Aktualisieren

1. **Laufende Version notieren.** Sie steht auch in der Anwendung unter „Einstellungen“ ganz unten (nur für Admins).

   ```bash
   git describe --tags --always
   ```

2. **Neue Version holen.** Die Container laufen bis Schritt 5 unverändert mit der alten Version weiter.

   Nur wenn bisher 1.1.0 läuft: Unter Linux gehört der Ordner `docker` dort root, weil Docker ihn angelegt hat, und `git` würde mitten im Wechsel abbrechen. Mach ihn vorher zu deinem:

   ```bash
   sudo chown "$USER" docker
   ```

   Für einen bestimmten Stand statt `git pull` erst `git fetch --tags` und dann `git switch --detach <Version>`.

   ```bash
   git pull --ff-only
   ```

3. **Änderungen lesen.** [CHANGELOG.md](../CHANGELOG.md) nennt, was neu ist und worauf beim Aktualisieren zu achten ist.
4. **Datenbank sichern.** Das geht erst jetzt, mit dem `start.sh` der neuen Version: Das von 1.1.0 kennt `--backup` nicht und öffnet stattdessen den Einrichtungsassistenten. Die Ausgabe nennt die Datei. Lege sie zusammen mit `.env` an einen geschützten Ort außerhalb des Servers.

   ```bash
   ./start.sh --backup
   ```

5. **Starten.** Der Assistent baut die Container neu. Das Backend bringt die Datenbank beim Start selbst auf den neuen Stand. Während des Wechsels ist die Anwendung kurz nicht erreichbar.

   ```bash
   ./start.sh --start
   ```

6. **[Kurzprüfung](#kurzprüfung) machen.** Wer die Anwendung noch offen hat, lädt die Seite neu. Fehlt beim Wechsel auf eine andere Seite eine Datei der alten Version, lädt sich die Anwendung einmal selbst neu.

Startet die neue Version nicht oder fällt die Kurzprüfung durch, geh zurück.

## Zurückgehen

Eine ältere Version kennt die Änderungen einer neueren an der Datenbank nicht. Ob es welche gab, zeigt dieser Befehl mit den beiden Versionen:

```bash
git diff --stat <alte Version> <neue Version> -- backend/Migrations
```

**Keine Ausgabe:** Die Datenbank passt zu beiden Versionen, es geht nichts verloren. Weiter mit Schritt 2.

**Es erscheinen Dateien:** Die Datenbank muss mit zurück. Was seit der Sicherung eingegeben wurde, fehlt danach.

1. Sicherung von vor dem Update einspielen, siehe [unten](#sicherung-einspielen). Noch mit dem `start.sh` der neuen Version, denn ältere können das nicht.
2. Zur alten Version wechseln und starten, für 1.1.0 [anders](#zurück-auf-110):

   ```bash
   git switch --detach <alte Version>
   ./start.sh --start
   ```

3. [Kurzprüfung](#kurzprüfung) machen. Um später wieder zu aktualisieren, zuerst `git switch main`.

### Zurück auf 1.1.0

Rufe das `start.sh` von 1.1.0 nicht auf, auch wenn der Assistent nach dem Einspielen dazu rät. Es kennt `--start` nicht und öffnet immer den Einrichtungsassistenten. Der startet in der Voreinstellung wieder die neue Version, und die aktualisiert die eben eingespielte Datenbank sofort. Statt Schritt 2 gelten diese Befehle. Lass diese Seite dabei offen, in 1.1.0 gibt es sie nicht.

```bash
git switch --detach v1.1.0
docker compose up -d --build --force-recreate --remove-orphans
```

Sie bauen die alte Version neu, entfernen den Container von Caddy und starten den Nginx Proxy Manager wieder, künftig auch nach einem Neustart des Servers. Datenbank und Zertifikate bleiben erhalten. Was in `.env` dazugekommen ist, stört nicht.

**Mit externem Proxy** müssen die Ports 80 und 443 auf dem Server vorher frei sein, weil 1.1.0 dort immer den Nginx Proxy Manager startet. Der externe Proxy muss danach dorthin weiterleiten statt an `EXTERNAL_PORT`.

**Die Kurzprüfung ist hier kürzer:** `/health/ready` und die Versionsanzeige gibt es in 1.1.0 nicht. Die Adresse antwortet dort auch dann mit HTTP 200, wenn das Backend steht. Prüfe stattdessen mit `docker compose ps`, ob das Backend läuft, und melde dich an.

## Sicherung einspielen

```bash
./start.sh --restore backups/<Datei>.sql.gz
```

Der Assistent prüft zuerst, ob die Datei vollständig ist und der Name der Datenbank darin mit `DB_NAME` in `.env` übereinstimmt. Dieser Name ist überall gleich voreingestellt. Aus welcher Installation die Sicherung stammt, erkennt die Prüfung daran nicht. Beginnt der Dateiname nicht mit dem Projektnamen dieser Installation, warnt der Assistent. Zum Probieren auf einer Testumgebung ist das in Ordnung. Kann er sich nicht als root an der Datenbank anmelden, bricht er ab und ändert nichts.

Nach deinem Ja stoppt er das Backend, sichert den jetzigen Stand und ersetzt die ganze Datenbank. Lässt sich der jetzige Stand nicht sichern, weil die Datenbank fehlt oder beschädigt ist, fragt er noch einmal, ob er trotzdem weitermachen soll.

**Bricht das Einspielen ab oder schlägt es fehl,** ist die Datenbank unvollständig. Starte dann noch nichts, sondern spiele zuerst die Sicherung ein, die der Assistent nennt. Bis ein Einspielen gelingt, merkt er sie sich in `backups/.unvollstaendig`, nennt sie auch bei weiteren Versuchen und fragt vor jedem Start nach. Ist die Verbindung zum Server abgerissen, steht in dieser Datei, welche Sicherung es ist. Ist die Datenbank auf anderem Weg wieder in Ordnung, starte trotzdem, dann vergisst er sie.

Das Backend bleibt danach gestoppt. Wechsle zu der Version, zu der die Sicherung gehört, und starte mit `./start.sh --start`. Eine neuere Version geht auch, sie bringt die Datenbank beim Start auf ihren Stand.

Mit dem alten Stand kommt auch zurück, was seitdem gelöscht oder geändert wurde:

- Konten, die seitdem gelöscht oder inaktiv gesetzt wurden, sind wieder da und aktiv, ebenso alte Rollen und Passwörter. Setze sie erneut inaktiv.
- Daten, deren [Löschfrist](data-retention.md) inzwischen um ist, löscht der nächste tägliche Lauf wieder. Fahrgäste, die jemand von Hand gelöscht hat, musst du noch einmal löschen.
- Mails und vorgemerkte Meldungen, die beim Sichern noch warteten, gehen noch einmal hinaus. Auch die Tagesübersicht kann an diesem Tag noch einmal kommen.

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
| Auf der Anmeldeseite Impressum, Datenschutz und Kontakt öffnen | Dort stehen die eigenen Texte, kein Platzhalter. Ändern: als Admin unter „Einstellungen“ › „Öffentliche Inhalte“ › „Seiten“ |
| Als Disposition eine Fahrt mit einem Fahrgast anlegen, danach löschen | Sie erscheint im Kalender und verschwindet wieder |
| Als Admin unter „E-Mail“ eine Vorlage öffnen und eine Testmail schicken | Sie kommt an, in Staging mit Mailpit im Testpostfach |
| Einstellungen, ganz unten | Dort steht die neue Version. Notiere sie mit Datum |

## Testdaten

Für eine Testumgebung legt ein Skript drei erfundene Initiativen an, jede mit vier Konten (Disposition, zwei Fahrer, Gast), zwei Fahrzeugen, sechs Stammgästen, zwei Zieladressen und sechs Fahrten der nächsten Tage. Es läuft auf dem eigenen Rechner, braucht nur Node ab Version 22 und fragt nach der Anmeldung eines Admins:

```bash
node tests/testdaten.mjs https://<Testumgebung>
```

Passwörter vergibt es nicht. Jedes Konto bekommt eine Einladung an eine Adresse unter `example.invalid`, die es nicht gibt. Mit Mailpit liegen die Einladungen im [Testpostfach](../README.md#e-mail--und-smtp-konfiguration), dort öffnest du den Link und vergibst das Passwort. Der Link gilt sieben Tage. Einen weiteren Satz gibt es mit `--zusatz=<Kürzel>`. Zum Aufräumen löscht ein Admin zuerst die Konten und dann die drei Initiativen. Solange noch Konten dazugehören, lässt sich eine Initiative nicht löschen, ebenso wenig, wenn es keine Initiative mit dem Namen „Default“ gibt.

In Production gehören keine Testdaten.
