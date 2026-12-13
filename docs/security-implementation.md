# Sicherheits- und Architekturentscheidungen

## Sitzung und Refresh

Die Anwendung verwendet kurzlebige signierte JWTs als Bearer-Token im Arbeitsspeicher
des Browsers. Die Sitzung wird mit einem rotierenden `HttpOnly`-Cookie erneuert. Eine
serverseitig geprüfte `AuthVersion` macht bereits ausgegebene Tokens bei Passwortänderung
oder Kontodeaktivierung ungültig.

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

Als Client-Adresse dient die IP-Adresse der Gegenstelle. Hinter einem Reverse Proxy akzeptiert ASP.NET
`X-Forwarded-For` und `X-Forwarded-Proto` von genau der in `ReverseProxy:KnownProxy`
konfigurierten Gegenstelle. Die Middleware verarbeitet die Header vor der HTTPS-Umleitung
und dem Rate-Limit. Im externen Modus nimmt der Frontend-Nginx Anfragen vom konfigurierten
zentralen Proxy entgegen. Die [Deployment-Anleitung](../README.md#staging-und-production)
beschreibt die Kette und den privaten App-Zugang.

## Bewusst unverändert

* Passwort-Mindestlänge und Passwortvalidierung wurden nicht geändert.

## Noch erforderliche Ausbaustufen

MFA, Datenschutz-Aufbewahrung, Concurrency-Tokens
und ein externer Address-Provider benötigen migrations- und betriebsspezifische Entscheidungen
(z. B. Schlüsselverwaltung, Provider-Vertrag und Datenaufbewahrungsfristen). Sie sind nicht
ohne diese produktionsrelevanten Festlegungen sicher aktivierbar.
