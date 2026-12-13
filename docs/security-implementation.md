# Sicherheits- und Architekturentscheidungen

## Sitzung und Refresh

Die Anwendung verwendet kurzlebige signierte JWTs als Bearer-Token im Arbeitsspeicher
des Browsers. Die Sitzung wird mit einem rotierenden `HttpOnly`-Cookie erneuert. Eine
serverseitig geprüfte `AuthVersion` macht bereits ausgegebene Tokens bei Passwortänderung
oder Kontodeaktivierung ungültig.

Login, Passwort-vergessen und Reset sind serverseitig rate-limitiert.
Der Rate-Limiter verwendet die Client-IP. Hinter einem Reverse Proxy akzeptiert ASP.NET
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
