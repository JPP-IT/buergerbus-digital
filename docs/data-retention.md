# Löschfristen

Die Administration stellt die Fristen unter **Einstellungen › Löschfristen** selbst ein
(`GET`/`PUT /api/v1/admin/settings`, nur `Admin`). Die Startwerte sind Vorschläge; geändert wird nur dort,
nicht im Code. Jede Änderung steht im Änderungsprotokoll als `SETTINGS_CHANGED` mit Feld, altem und neuem Wert.

| Daten | Frist | Startwert | Grenzen | Wo gelöscht |
|---|---|---|---|---|
| Änderungsprotokoll (`AuditLogs`) | Tage ab dem Eintrag | 180 | 30–3650 | `RetentionCleanupService` |
| Versandprotokoll der Benachrichtigungen (`Notifications` samt `NotificationRecipients`) | Tage ab dem Anlegen | 180 | 1–3650 | `RetentionCleanupService` |
| Hinweise im Dashboard (`AdminNotifications`) | dieselbe Frist, gezählt ab „gültig bis“ oder ab dem Ausschalten | 180 | 1–3650 | `RetentionCleanupService` |
| Anmeldesitzungen (`RefreshSessions`) | fest 30 Tage nach Ablauf | – | – | `RetentionCleanupService` |
| Links für Einladung und neues Passwort (`PasswordResetTokens`) | fest 30 Tage nach Ablauf | – | – | `RetentionCleanupService` |
| Mailverlauf (`EmailOutbox`, versendet oder gescheitert) | Tage ab dem Anlegen | 180 | 1–3650 | `EmailBackgroundWorker` |
| Einmalige Fahrgäste (`FahrtTeilnehmer` ohne Stammgast) | Tage nach der Fahrt, dann anonymisiert | 7 | 1–365 | `TemporaryParticipantCleanupService` |

- Ein Hinweis im Dashboard ohne „gültig bis“ bleibt, solange er eingeschaltet ist.
- Sitzungen und Links bleiben einen Monat über ihren Ablauf hinaus, damit ein schon benutzter Link noch
  „Passwort schon gesetzt“ meldet statt „ungültig“. Danach sind sie für niemanden mehr nutzbar.
- Stammgäste haben eigene Regeln (inaktiv nach längerer Zeit ohne Fahrt, Löschen mit Anonymisierung in
  vergangenen Fahrten); sie gehören zur Fahrgastverwaltung und nicht zu diesem Lauf.

## Ablauf

`RetentionCleanupBackgroundService` startet mit der Anwendung und läuft danach einmal am Tag. Er löscht über alle
Initiativen hinweg, in Schritten von höchstens 1000 Zeilen über den Primärschlüssel, damit ein großer Rückstand
(z. B. beim ersten Lauf nach einer Übernahme) keine Tabelle lange sperrt. Ein Lauf, der etwas gelöscht hat,
schreibt `RETENTION_CLEANUP` mit der Anzahl je Datenart ins Änderungsprotokoll.

Bestehende Datenbanken bekommen bei der Migration die Startwerte (nicht 0). Fehlt ein Wert trotzdem, gilt der
Startwert; eine fehlende Frist bedeutet nie „alles löschen“.

## Tests

`tests/BuergerbusAPI.Tests/RetentionCleanupTests.cs`: Startwerte, Grenzen, Protokoll der Änderung, je Datenart
alt gelöscht und knapp innerhalb der Frist behalten, großer Rückstand, Lauf beim Start, Werte nach der Migration.
