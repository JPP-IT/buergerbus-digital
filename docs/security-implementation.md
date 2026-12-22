# Sicherheits- und Architekturentscheidungen

## Sitzung und Refresh

Die Anwendung verwendet kurzlebige signierte JWTs als Bearer-Token ausschließlich im
Arbeitsspeicher des Browsers. Nach Ablauf oder nach einem Neuladen der Seite holt ein
Refresh-Cookie (14 Tage, HttpOnly, Secure, SameSite=Strict, nur für `/api/v1/auth`) ein neues
Token; das Cookie wird dabei jedes Mal ausgetauscht. Das vorige Cookie gilt noch eine Minute,
falls eine Antwort verloren geht oder zwei Tabs gleichzeitig laden. Danach beendet seine
Verwendung alle Sitzungen des Kontos, solange die alte Sitzung gespeichert ist: bis 30 Tage nach ihrem
Ablauf, danach löscht sie der tägliche Lauf (siehe [data-retention.md](data-retention.md)).

Jedes Token gehört zu einer Anmeldung (`RefreshSession.FamilyId`), die der Server bei jedem Aufruf prüft.
Abmelden beendet diese Anmeldung samt allen ihren Tokens, auch in anderen Tabs. Andere Geräte bleiben
angemeldet. Erreicht das Abmelden den Server nicht, steht das auf der Anmeldeseite. Der Browser meldet
sich dann nicht über das Cookie wieder an und holt das Abmelden beim nächsten Laden nach.

Zu einer Sitzung speichert der Server weder IP-Adresse noch Browser. Ein neues Passwort beendet alle
Sitzungen des Kontos, und eine serverseitig geprüfte `AuthVersion` macht bereits ausgegebene Tokens
ungültig. Auch deaktivierte Konten haben sofort keinen Zugriff mehr.

## Passwörter

Ein neues Passwort braucht mindestens 8 Zeichen. `PasswordRules` lehnt außerdem ab, was sich leicht
erraten lässt: häufige Wörter, Zahlen- und Tastaturfolgen sowie Name oder E-Mail-Adresse der Person, auch
mit angehängten Ziffern oder ersetzten Buchstaben (`P@ssw0rd`). Vorgaben zu Großbuchstaben oder
Sonderzeichen gibt es nicht. Ein Passwort gilt genau so, wie es eingegeben wurde, auch mit Leerzeichen am
Rand. Bestehende Passwörter gelten weiter, die Regeln greifen beim nächsten Wechsel.

Gespeichert wird nur ein Hash (PBKDF2 mit HMAC-SHA-512, 220.000 Durchläufe wie von OWASP empfohlen).
Ältere Hashes ersetzt die Anwendung bei der nächsten Anmeldung.

## Grenzen gegen Durchprobieren

Anmeldung, „Passwort vergessen“, Links und der Passwortwechsel im Profil sind serverseitig begrenzt.
Streng gezählt wird je Konto und Client-Adresse, großzügig je Client-Adresse, weil sich Schulungsräume
und Büros eine Adresse teilen:

| Vorgang | Strenge Grenze | Je Client-Adresse |
| --- | --- | --- |
| Login | 5 je Minute für Konto und Client-Adresse | 60 je Minute |
| Passwort vergessen | 3 je 15 Minuten für Konto und Client-Adresse | 60 je 15 Minuten |
| Link aus Einladung oder Reset | 5 je 15 Minuten für den Link | 60 je 15 Minuten |
| Passwort im Profil ändern | 5 je 15 Minuten für das Konto | – |

Danach antwortet die API mit 429, der Wartezeit im Text und `Retry-After`. Unbekannte Adressen
zählen genauso wie vorhandene. Die Zähler liegen im Arbeitsspeicher (`AuthAttemptLimiter`,
`Program.cs`): Sie beginnen nach einem Neustart von vorn und gelten je Instanz des Backends.

Weil auch die Client-Adresse zählt, sperrt niemand ein fremdes Konto aus, indem er falsche Passwörter
eingibt. Gegen verteilte Versuche gilt je Konto zusätzlich eine Grenze für alle Adressen zusammen:
60 Anmeldungen je Minute und 6 Reset-Mails je 15 Minuten.

Bei Login und Passwort vergessen zählt die eingegebene Adresse oder der Benutzername. Ein Konto lässt
sich aber über Benutzername, E-Mail und mehrere Schreibweisen (é wie e) ansprechen. Deshalb gelten beim
Login für Konto und Client-Adresse höchstens 10 Versuche je Minute, gleich in welcher Schreibweise.
Bei diesen Grenzen je Konto kommt absichtlich die übliche Antwort statt 429, damit sie nicht zeigt, ob es
das Konto gibt. Beim Login steht dann im Audit-Log der Grund `too_many_attempts`, bei Passwort vergessen
geht keine Mail hinaus.

Eine abgelehnte Anmeldung antwortet immer mit demselben Text. Sie prüft auch immer genau ein Passwort,
ohne nutzbares Konto gegen einen Ersatzwert. „Passwort vergessen“ antwortet sofort und sucht das Konto
erst danach im Hintergrund (`BackgroundWork`). So verrät auch die Antwortzeit nicht, ob es das Konto gibt.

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

`./start.sh` lehnt dieselben Platzhalter schon bei der Eingabe ab und erzeugt zufällige Werte. Die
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
zum letzten fehlgeschlagenen Versuch. Die Fristen stehen in `PasswordResetTokenHelper`.

Der Token steht im Link hinter `#`. Diesen Teil schickt der Browser an keinen Server, er taucht also in
keinem Zugriffsprotokoll auf. Links aus älteren Mails mit `?token=` öffnen dieselbe Seite.

Mails verlassen den Server nur verschlüsselt: Bietet der Mailserver kein STARTTLS an, bricht der Versand
ab (`SmtpEmailService.GetEncryption`). Ausgenommen ist nur das Testpostfach: Mailpit im Docker-Netz oder
auf demselben Rechner (`localhost`, `127.0.0.1`).

Nutzerliste und Profil zeigen den Kontostatus: „Eingeladen“ (noch kein Passwort gesetzt), „Aktiv“
oder „Inaktiv“ (deaktiviert). Eingeladenen schickt `POST /api/v1/users/{id}/invitation` eine neue
Einladung. Das dürfen Administration und Disposition, die Disposition nur in der eigenen Initiative.

Name und E-Mail-Adresse gibt es über alle Initiativen hinweg nur einmal, und der letzte aktive Admin kann
die Admin-Rolle nicht abgeben. Damit das auch bei gleichzeitigen Anfragen gilt, holen Anlegen, Umbenennen
und Rollenänderung vor der Prüfung dieselbe Sperre (`LockAccountRulesAsync`).

## Antworten und Protokolle

Alle Antworten der API tragen `Cache-Control: no-store`, damit auf einem gemeinsam genutzten Rechner keine
Personendaten im Zwischenspeicher des Browsers bleiben.

Auf einen unerwarteten Fehler antwortet die API außerhalb der Entwicklungsumgebung mit `500` und ohne
Einzelheiten. Die Ursache steht nur im Log. Die Oberfläche sagt dann, was nicht geklappt hat, und bittet, es
später noch einmal zu versuchen.

Das Zugriffsprotokoll des Frontend-Nginx nennt nur Zeit, Adresse ohne Abfrageteil, Status und Größe. Das
Fehlerprotokoll von Nginx enthält bei einer Störung die ganze Anfrage samt Client-Adresse. Docker hält je
Container höchstens fünf Protokolldateien mit je 10 MB vor. Für einen eigenen TLS-Proxy davor gelten
dessen Einstellungen.

Scheitert der Versand einer Mail, stehen im Log des Backends die Nummer des Eintrags im Mailausgang, die Art des
Fehlers und der Statuscode des Mailservers. Dessen Antwort steht dort nicht, denn sie wiederholt oft die Adresse
(`EmailBackgroundWorker`). Auch das erste Admin-Konto steht nur mit seiner Nummer im Log.

Das Änderungsprotokoll in der Datenbank übernimmt von jedem Text höchstens 500 Zeichen (`AuditService`). Wie
lang Angaben zu Konten sein dürfen, steht in [api-structure.md](api-structure.md#höchstlängen).

## Noch erforderliche Ausbaustufen

MFA, Concurrency-Tokens und ein externer Address-Provider benötigen migrations- und betriebsspezifische
Entscheidungen (z. B. Schlüsselverwaltung und Provider-Vertrag). Sie sind nicht ohne diese
produktionsrelevanten Festlegungen sicher aktivierbar.

Löschfristen stellt die Administration selbst ein, siehe [data-retention.md](data-retention.md).
Die Fristen für Stammgäste gehören zur Fahrgastverwaltung und folgen dort.
