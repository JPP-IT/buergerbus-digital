# Sicherheits- und Architekturentscheidungen

## Sitzung und Refresh

Die Anwendung verwendet kurzlebige signierte JWTs als Bearer-Token ausschließlich im
Arbeitsspeicher des Browsers. Nach Ablauf oder nach einem Neuladen der Seite holt ein
Refresh-Cookie (14 Tage, HttpOnly, Secure, SameSite=Strict, nur für `/api/v1/auth`) ein neues
Token; das Cookie wird dabei jedes Mal ausgetauscht. Spätestens 30 Tage nach der Anmeldung ist Schluss, dann
muss sich die Person neu anmelden, egal wie oft erneuert wurde. Das vorige Cookie gilt noch eine Minute,
falls eine Antwort verloren geht oder zwei Tabs gleichzeitig laden. Danach beendet seine
Verwendung alle Sitzungen des Kontos, solange die alte Sitzung gespeichert ist: bis 30 Tage nach ihrem
Ablauf, danach löscht sie der tägliche Lauf (siehe [data-retention.md](data-retention.md)).

Jedes Token gehört zu einer Anmeldung (`RefreshSession.FamilyId`), die der Server bei jedem Aufruf prüft.
Abmelden beendet diese Anmeldung samt allen ihren Tokens, auch in anderen Tabs. Andere Geräte bleiben
angemeldet. Erreicht das Abmelden den Server nicht, steht das auf der Anmeldeseite. Der Browser meldet
sich dann nicht über das Cookie wieder an und holt das Abmelden beim nächsten Laden oder vor der nächsten
Anmeldung nach. Erneuern und Abmelden warten am Konto aufeinander (`RefreshSessionService`), damit ein
gleichzeitig ladender Tab die Sitzung nicht fortsetzt. Das gilt auch, wenn jemand gerade die eigene Rolle ändert.

Alle Tabs eines Browsers teilen sich das Cookie und damit eine Anmeldung:

* Eine neue Anmeldung beendet die vorige in diesem Browser. Gehört sie einer anderen Person, zeigen die
  übrigen Tabs sofort die Anmeldeseite.
* Nach 30 Minuten ohne Eingabe in irgendeinem Tab meldet die Oberfläche ab, nach dem Ruhezustand des Rechners
  bei der ersten Eingabe. Beim Abmelden zeigen auch die
  übrigen Tabs sofort die Anmeldeseite.
* Hat sich inzwischen eine andere Person angemeldet, sendet ein übrig gebliebener Tab nichts in deren
  Namen, sondern verlangt eine neue Anmeldung (`httpClient.ts`).

Kann der Server ein abgelaufenes Token wegen einer kurzen Störung nicht erneuern, bleibt die Person
angemeldet und sieht eine Fehlermeldung.

Zu einer Sitzung speichert der Server weder IP-Adresse noch Browser. Ein neues Passwort beendet alle
Sitzungen des Kontos, und eine serverseitig geprüfte `AuthVersion` macht bereits ausgegebene Tokens
ungültig. Wer es im eigenen Profil ändert, bleibt nur auf diesem Gerät angemeldet. Auch deaktivierte Konten haben sofort keinen Zugriff mehr.

## Passwörter

Ein neues Passwort hat 8 bis 200 Zeichen. `PasswordRules` lehnt außerdem ab, was sich leicht
erraten lässt: häufige Wörter, Zahlen- und Tastaturfolgen sowie Name oder E-Mail-Adresse der Person, auch
mit angehängten Ziffern oder ersetzten Buchstaben (`P@ssw0rd`). Vorgaben zu Großbuchstaben oder
Sonderzeichen gibt es nicht. Ein Passwort gilt genau so, wie es eingegeben wurde, auch mit Leerzeichen am
Rand. Bestehende Passwörter gelten weiter, die Regeln greifen beim nächsten Wechsel.

Gespeichert wird nur ein Hash (PBKDF2 mit HMAC-SHA-512, 220.000 Durchläufe wie von OWASP empfohlen).
Ältere Hashes ersetzt die Anwendung bei der nächsten Anmeldung.

## Grenzen gegen Durchprobieren

Anmeldung, „Passwort vergessen“, Links, Einladungen und der Passwortwechsel im Profil sind serverseitig begrenzt.
Streng gezählt wird je Konto und Client-Adresse, großzügig je Client-Adresse, weil sich Schulungsräume
und Büros eine Adresse teilen:

| Vorgang | Strenge Grenze | Je Client-Adresse |
| --- | --- | --- |
| Login | 5 je Minute für Konto und Client-Adresse | 60 je Minute |
| Passwort vergessen | 3 je 15 Minuten für Konto und Client-Adresse | 60 je 15 Minuten |
| Link aus Einladung oder Reset | 5 je 15 Minuten für den Link | 60 je 15 Minuten |
| Passwort im Profil ändern | 5 je 15 Minuten für das Konto | – |
| Einladung erneut senden | 3 je 15 Minuten für das eingeladene Konto | – |
| Einladungen insgesamt, auch mit einem neuen Konto | 60 je 15 Minuten für die Person, die einlädt | – |

Danach antwortet die API mit 429, der Wartezeit im Text und `Retry-After`. Unbekannte Adressen
zählen genauso wie vorhandene. Die Zähler liegen im Arbeitsspeicher (`AuthAttemptLimiter`,
`Program.cs`): Sie beginnen nach einem Neustart von vorn und gelten je Instanz des Backends.

Weil auch die Client-Adresse zählt, sperren falsche Passwörter von einer einzelnen anderen Adresse ein Konto
nicht aus. Hinter derselben Adresse ist das Konto höchstens eine Minute gesperrt. Gegen verteilte Versuche
gilt je Konto zusätzlich eine Grenze für alle Adressen zusammen: 60 Anmeldungen je Minute und 6 Reset-Mails je
15 Minuten. Ist sie erreicht, lehnt der Server bis zum Ablauf auch das richtige Passwort ab.

Bei Login und Passwort vergessen zählt die eingegebene Adresse oder der Benutzername. Ein Konto lässt
sich aber über Benutzername, E-Mail und mehrere Schreibweisen (é wie e) ansprechen. Deshalb gelten beim
Login für Konto und Client-Adresse höchstens 10 Versuche je Minute, gleich in welcher Schreibweise.
Bei diesen Grenzen je Konto kommt absichtlich die übliche Antwort statt 429, damit sie nicht zeigt, ob es
das Konto gibt. Beim Login steht dann im Audit-Log der Grund `too_many_attempts`, bei Passwort vergessen
geht keine Mail hinaus.

Eine abgelehnte Anmeldung antwortet immer mit demselben Text. Sie prüft auch immer genau ein Passwort,
ohne nutzbares Konto gegen einen Ersatzwert. „Passwort vergessen“ antwortet sofort und sucht das Konto
erst danach im Hintergrund (`BackgroundWork`). So verrät auch die Antwortzeit nicht, ob es das Konto gibt.
Nur ein Konto mit älterem Hash antwortet bis zu seiner nächsten Anmeldung etwas schneller.

Login, Passwort vergessen und Links nehmen Anfragen bis 16 KB an, alle übrigen Endpunkte bis 1 MB
(`Program.cs`). Größere beantwortet die API mit 413.

Als Client-Adresse dient die IP-Adresse der Gegenstelle. Bei IPv6 zählt das /64-Netz zusammen, weil
ein Anschluss meist ein ganzes solches Netz hat. Hinter einem Reverse Proxy
akzeptiert ASP.NET `X-Forwarded-For` und `X-Forwarded-Proto` von genau der in
`ReverseProxy:KnownProxy` konfigurierten Gegenstelle. Die Middleware verarbeitet die Header vor der HTTPS-Umleitung
und dem Rate-Limit. Im externen Modus nimmt der Frontend-Nginx Anfragen vom konfigurierten
zentralen Proxy entgegen. Die [Deployment-Anleitung](../README.md#staging-und-production)
beschreibt die Kette und den privaten App-Zugang.

## Regeln für den Browser

Der Frontend-Nginx schickt eine `Content-Security-Policy` mit: Der Browser lädt Skripte, Stile, Bilder und
Schriften nur von der eigenen Adresse, spricht nur mit ihr und zeigt die Anwendung nicht in fremden Seiten.
Wer einen fremden Dienst einbindet, ergänzt ihn in `frontend/nginx.conf`. Die API muss unter derselben
Adresse erreichbar sein wie die Oberfläche, so richtet `./start.sh` es ein. Auf dem Entwicklungsserver von
Vite gilt die Regel nicht.

## Rechte der Container

Backend und Frontend laufen in Staging und Production ohne root und ohne Sonderrechte des Betriebssystems.
Sie und die Datenbank können sich auch keine weiteren Rechte holen (`no-new-privileges`). Der Port 80 im
Frontend-Container braucht deshalb Docker ab Version 20.10. Die Datenbank ist nur im Docker-Netz erreichbar.

## Start nur mit eigenen Werten

Die Konfigurationsvorlagen stehen in einem öffentlichen Repository. Wer den Schlüssel für die Tokens
kennt, kann sich als jede Person anmelden. Deshalb startet das Backend nicht,

* wenn `JWT_SECRET` ein Wert aus einer Vorlage ist, in jeder Umgebung, auch in Development,
* wenn `SEED_ADMIN_EMAIL`, `SEED_ADMIN_PASSWORD` oder `SEED_INITIATIVE_NAME` außerhalb von
  Development einen Platzhalter oder das frühere Beispielpasswort enthalten, und
* wenn einer dieser Werte beim ersten Start außerhalb von Development fehlt. Gibt es schon eine
  Initiative und einen aktiven Admin, werden sie nicht mehr gebraucht.

`./start.sh` erzeugt zufällige Werte und lehnt die Platzhalter der Vorlagen und das frühere
Beispielpasswort schon bei der Eingabe ab, in jeder Umgebung. Die
Prüfung im Backend greift auch, wenn jemand Compose oder das Programm direkt startet
(`ExampleValues`, `Program.cs`, `SeedData.cs`).

Fehlt außerhalb von Development `ReverseProxy:KnownProxy`, startet das Backend mit einer Warnung:
Hinter einem Proxy zählen die Grenzen je Client-Adresse dann für alle zusammen.

## Einladung und Passwort-Links

Ein neues Konto hat noch kein Passwort. Die Person setzt es selbst über einen Link aus der E-Mail,
niemand vergibt Passwörter für andere.

| Link | Seite | Gültig | Neuer Link |
| --- | --- | --- | --- |
| Einladung | `/konto-aktivieren` | 7 Tage | frühere Einladungen gelten bis zu ihrem Ablauf weiter |
| Passwort vergessen | `/reset-password` | 60 Minuten | frühere Links und offene Einladungen gelten bis zu ihrem Ablauf weiter |

Jeder Link gilt einmal. Sobald ein Passwort gesetzt ist, sind alle offenen Links des Kontos
verbraucht. Zum Prüfen speichert die Datenbank nur den SHA-256-Hash des Links. Der Link selbst
steht im Mail-Ausgang (`EmailOutbox`), bis die Mail verschickt ist, bei Einladungen höchstens bis
zum letzten fehlgeschlagenen Versuch. Die Fristen stehen in `PasswordResetTokenHelper`. Ist ein Link für
ein neues Passwort abgelaufen, bevor die Mail hinausging, wird sie nicht mehr verschickt, auch nicht mit
„Erneut senden“ (siehe [api-structure.md](api-structure.md#zuverlässiger-versand)).

Der Token steht im Link hinter `#`. Diesen Teil schickt der Browser an keinen Server, er taucht also in
keinem Zugriffsprotokoll auf. Links aus älteren Mails mit `?token=` öffnen dieselbe Seite. Impressum,
Datenschutz und die übrigen Links öffnen von dort aus immer in einem neuen Tab und ohne Referrer
(`LoginFooter` mit `alwaysInNewTab`): Die Seite mit dem Token bleibt offen, und niemand erfährt ihre Adresse.

Mails verlassen den Server nur verschlüsselt: Bietet der Mailserver kein STARTTLS an, bricht der Versand
ab (`SmtpEmailService.GetEncryption`). Ausgenommen ist nur das Testpostfach: Mailpit im Docker-Netz oder
auf demselben Rechner (`localhost`, `127.0.0.1`).

Nutzerliste und Profil zeigen den Kontostatus: „Eingeladen“ (noch kein Passwort gesetzt), „Aktiv“
oder „Inaktiv“ (deaktiviert). Eingeladenen schickt `POST /api/v1/users/{id}/invitation` eine neue
Einladung. Das dürfen Administration und Disposition, die Disposition nur in der eigenen Initiative.

Name und E-Mail-Adresse gibt es über alle Initiativen hinweg nur einmal, und es bleibt immer ein aktiver
Admin. Eingeladene zählen dabei erst, wenn sie ihr Passwort gesetzt haben. Damit das auch bei gleichzeitigen
Anfragen gilt, holen Anlegen, Umbenennen, Rollenänderung, Deaktivieren und Löschen vor der Prüfung dieselbe
Sperre (`LockAccountRulesAsync`).

## Antworten und Protokolle

Alle Antworten der API tragen `Cache-Control: no-store`, damit auf einem gemeinsam genutzten Rechner keine
Personendaten im Zwischenspeicher des Browsers bleiben.

Das Backend komprimiert seine Antworten, das Frontend-Nginx Seite, Skripte und Stile. Aus der Größe einer
komprimierten Antwort lässt sich ein Geheimnis erraten, wenn es neben Text steht, den ein Angreifer bestimmt, und
er den Browser des Opfers immer neue Anfragen stellen lassen kann (BREACH). Deshalb gilt:

- Komprimiert werden nur Antworten auf `GET`. Tokens stehen nur in Antworten auf `POST` und `PUT`: beim Anmelden,
  beim Erneuern der Anmeldung und wenn jemand die eigenen Rollen ändert.
- Eine fremde Seite kann keine angemeldete Anfrage auslösen: Die API nimmt nur den Bearer-Token an, den die
  Anwendung im Arbeitsspeicher hält. Das Refresh-Cookie gilt nur unter `/api/v1/auth` und ist `SameSite=Strict`.
- Ein Proxy davor darf Antworten der API nicht selbst komprimieren. Das mitgelieferte Caddyfile tut es nicht.

Ein neuer Endpunkt darf deshalb auf `GET` keinen Token und kein anderes Geheimnis zurückgeben.

Auf einen unerwarteten Fehler antwortet die API außerhalb der Entwicklungsumgebung mit `500` und ohne
Einzelheiten. Die Ursache steht nur im Log. Die Oberfläche sagt dann, was nicht geklappt hat, und bittet, es
später noch einmal zu versuchen.

Das Zugriffsprotokoll des Frontend-Nginx nennt nur Zeit, Adresse ohne Abfrageteil, Status und Größe. Das
Fehlerprotokoll von Nginx enthält bei einer Störung die ganze Anfrage samt Abfrageteil, als Client-Adresse
aber nur die des Proxys davor. Der eingebaute Caddy protokolliert dann auch die Client-Adresse. Docker hält je
Container höchstens fünf Protokolldateien mit je 10 MB vor. Für einen eigenen TLS-Proxy davor gelten
dessen Einstellungen.

Scheitert der Versand einer Mail, stehen im Log des Backends die Nummer des Eintrags im Mailausgang, die Art des
Fehlers und der Statuscode des Mailservers. Dessen Antwort steht dort nicht, denn sie wiederholt oft die Adresse
(`EmailBackgroundWorker`). Auch das erste Admin-Konto steht nur mit seiner Nummer im Log.

Das Änderungsprotokoll in der Datenbank übernimmt von jedem Text höchstens 500 Zeichen (`AuditService`). Wie
lang Angaben zu Konten sein dürfen, steht in [api-structure.md](api-structure.md#pflichtangaben-und-höchstlängen).

## Noch erforderliche Ausbaustufen

MFA und ein externer Address-Provider benötigen migrations- und betriebsspezifische
Entscheidungen (z. B. Schlüsselverwaltung und Provider-Vertrag). Sie sind nicht ohne diese
produktionsrelevanten Festlegungen sicher aktivierbar.

Löschfristen stellt die Administration selbst ein, siehe [data-retention.md](data-retention.md).
Die Fristen für Stammgäste gehören zur Fahrgastverwaltung und folgen dort.
