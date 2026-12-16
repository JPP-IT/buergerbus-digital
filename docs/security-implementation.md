# Sicherheits- und Architekturentscheidungen

## Sitzung und Refresh

Die Anwendung verwendet kurzlebige signierte JWTs als Bearer-Token ausschließlich im
Arbeitsspeicher des Browsers. Nach Ablauf oder nach einem Neuladen der Seite holt ein
Refresh-Cookie (14 Tage, HttpOnly, Secure, SameSite=Strict, nur für `/api/v1/auth`) ein neues
Token; das Cookie wird dabei jedes Mal ausgetauscht. Das vorige Cookie gilt noch eine Minute,
falls eine Antwort verloren geht oder zwei Tabs gleichzeitig laden. Danach beendet seine
Verwendung alle Sitzungen des Kontos, solange die alte Sitzung gespeichert ist: bis 30 Tage nach ihrem
Ablauf, danach löscht sie der tägliche Lauf (siehe [data-retention.md](data-retention.md)).

Abmelden verwirft das Token in diesem Tab und sperrt das Refresh-Cookie in diesem Browser. Ein
neues Passwort beendet alle Sitzungen des Kontos: Eine serverseitig geprüfte `AuthVersion`
macht bereits ausgegebene Tokens ungültig. Auch deaktivierte Konten haben sofort keinen
Zugriff mehr.

Login, Passwort-vergessen und Reset sind serverseitig begrenzt, streng je Konto oder Link und
großzügig je Client-Adresse, weil sich Schulungsräume und Büros eine Adresse teilen:

| Vorgang | Je Konto oder Link | Je Client-Adresse |
| --- | --- | --- |
| Login | 5 je Minute | 60 je Minute |
| Passwort vergessen | 3 je 15 Minuten | 60 je 15 Minuten |
| Link aus Einladung oder Reset | 5 je 15 Minuten | 60 je 15 Minuten |

Danach antwortet die API mit 429, der Wartezeit im Text und `Retry-After`. Unbekannte Adressen
zählen genauso wie vorhandene. Die Zähler liegen im Arbeitsspeicher (`AuthAttemptLimiter`,
`Program.cs`): Sie beginnen nach einem Neustart von vorn und gelten je Instanz des Backends.

Bei Login und Passwort vergessen zählt die eingegebene Adresse oder der Benutzername. Zusätzlich
gilt je Konto die doppelte Anzahl, weil sich ein Konto über Benutzername, E-Mail und mehrere
Schreibweisen (é wie e) ansprechen lässt. Darüber kommt absichtlich die übliche Antwort statt 429,
damit sie nicht zeigt, ob es das Konto gibt. Beim Login steht dann im Audit-Log der Grund
`too_many_attempts`, bei Passwort vergessen geht keine Mail hinaus.

Diese drei Endpunkte nehmen Anfragen bis 16 KB an, größere beantwortet die API mit 413.

Als Client-Adresse dient die IP-Adresse der Gegenstelle. Hinter einem Reverse Proxy
akzeptiert ASP.NET `X-Forwarded-For` und `X-Forwarded-Proto` von genau der in
`ReverseProxy:KnownProxy` konfigurierten Gegenstelle. Die Middleware verarbeitet die Header vor der HTTPS-Umleitung
und dem Rate-Limit. Im externen Modus nimmt der Frontend-Nginx Anfragen vom konfigurierten
zentralen Proxy entgegen. Die [Deployment-Anleitung](../README.md#staging-und-production)
beschreibt die Kette und den privaten App-Zugang.

## Einladung und Passwort-Links

Ein neues Konto hat noch kein Passwort. Die Person setzt es selbst über einen Link aus der E-Mail,
niemand vergibt Passwörter für andere.

| Link | Seite | Gültig | Neuer Link |
| --- | --- | --- | --- |
| Einladung | `/konto-aktivieren` | 7 Tage | frühere Einladungen gelten bis zu ihrem Ablauf weiter |
| Passwort vergessen | `/reset-password` | 60 Minuten | ersetzt frühere Reset-Links, eine offene Einladung bleibt gültig |

Jeder Link gilt einmal. Sobald ein Passwort gesetzt ist, sind alle offenen Links des Kontos
verbraucht. Zum Prüfen speichert die Datenbank nur den SHA-256-Hash des Links. Der Link selbst
steht im Mail-Ausgang (`EmailOutbox`), bis die Mail verschickt ist, bei Einladungen höchstens bis
zum letzten fehlgeschlagenen Versuch. Die Fristen stehen in `PasswordResetTokenHelper`.

Nutzerliste und Profil zeigen den Kontostatus: „Eingeladen“ (noch kein Passwort gesetzt), „Aktiv“
oder „Inaktiv“ (deaktiviert). Eingeladenen schickt `POST /api/v1/users/{id}/invitation` eine neue
Einladung. Das dürfen Administration und Disposition, die Disposition nur in der eigenen Initiative.

## Bewusst unverändert

* Passwort-Mindestlänge und Passwortvalidierung wurden nicht geändert.

## Noch erforderliche Ausbaustufen

MFA, Concurrency-Tokens und ein externer Address-Provider benötigen migrations- und betriebsspezifische
Entscheidungen (z. B. Schlüsselverwaltung und Provider-Vertrag). Sie sind nicht ohne diese
produktionsrelevanten Festlegungen sicher aktivierbar.

Löschfristen stellt die Administration selbst ein, siehe [data-retention.md](data-retention.md).
Die Fristen für Stammgäste gehören zur Fahrgastverwaltung und folgen dort.
