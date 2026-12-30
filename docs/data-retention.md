# Löschfristen

Die Administration stellt die Fristen unter **Einstellungen › Löschfristen** selbst ein
(`GET`/`PUT /api/v1/admin/settings`, nur `Admin`). Die Startwerte sind Vorschläge; geändert wird nur dort,
nicht im Code. Wer eine Frist verkürzt, bestätigt das vorher. Jede Änderung steht im Änderungsprotokoll als
`SETTINGS_CHANGED`, je geändertem Feld mit altem und neuem Wert (z. B. `auditLogRetentionDays: 180 → 30`).

| Daten | Frist | Startwert | Grenzen |
|---|---|---|---|
| Änderungsprotokoll (`AuditLogs`), damit auch der Verlauf einer Fahrt | Tage ab dem Eintrag | 180 | 30–3650 |
| Versandprotokoll der Benachrichtigungen (`Notifications` samt `NotificationRecipients`) | Tage ab dem Anlegen | 180 | 1–3650 |
| Hinweise im Dashboard (`AdminNotifications`) | dieselbe Frist wie die Benachrichtigungen, gezählt wie unten beschrieben | 180 | 1–3650 |
| Mailverlauf (`EmailOutbox`, versendet, gescheitert oder abgebrochen) | Tage ab dem Anlegen | 180 | 1–3650 |
| Anmeldesitzungen (`RefreshSessions`) | fest 30 Tage nach Ablauf | – | – |
| Links für Einladung und neues Passwort (`PasswordResetTokens`) | fest 30 Tage nach Ablauf | – | – |
| Einmalige Fahrgäste (`FahrtTeilnehmer` ohne Stammgast) | Tage nach einer abgeschlossenen Fahrt, dann anonymisiert, gezählt wie unten beschrieben | 7 | 1–365 |

Protokolle der Container (Anwendung, Webserver, Datenbank) löscht Docker nach Größe, nicht nach Tagen:
höchstens fünf Dateien mit je 10 MB je Container.

Alles bis auf die einmaligen Fahrgäste löscht `RetentionCleanupService`. Die einmaligen Fahrgäste
anonymisiert `TemporaryParticipantCleanupService`, heute nur bei Fahrten mit Status „Abgeschlossen“.
Fristen für Stammgäste und für Fahrgäste anderer Fahrten gehören zur Fahrgastverwaltung und folgen dort.

Für **Mietanfragen** (`Mietanfragen`, F16) gibt es noch keine Frist. Sie enthalten Name, Telefonnummer und Zweck
und werden mit dem Konto des Gasts oder mit der Initiative gelöscht. Eine angenommene Anfrage steht außerdem als
Vermietung im Kalender, die bleibt.

Auch für **Abwesenheiten der Fahrer** (`Abwesenheiten`, F04) gibt es noch keine Frist. Vergangene zeigt die Oberfläche
nicht mehr, sie bleiben aber gespeichert, auch mit der Art „Krank“. Gelöscht werden sie mit dem Konto des Fahrers.
Dasselbe gilt für seine **Dienstzeiten** (`Dienstzeiten`, F04), die bis dahin gelten oder gelöscht werden.

Auch für **Sperrzeiten** (`Sperrzeiten`, F19) gibt es keine Frist. Sie nennen Fahrzeug, Zeitraum und Grund und sollen
keine Namen enthalten, darauf weist das Formular hin. Gelöscht werden sie von Hand, mit dem Fahrzeug oder mit der Initiative.

**Vorgemerkte Meldungen** (`WaitingNews`, F12) brauchen keine Frist: Sie werden gelöscht, sobald daraus eine Mail
geworden ist, in der Regel nach höchstens einer Stunde. Darin stehen Nummer, Zeiten und Ziel der Fahrt und die
Nummern des Fahrers, der benachrichtigten Konten und der Person, die die Fahrt selbst geöffnet oder übernommen hat,
keine Namen, Telefonnummern oder Hinweise von Fahrgästen. Übernimmt ein Fahrer eine Fahrt selbst (F18), steht dort und
in der Mail auch, ob er in dieser Zeit schon eingeplant oder abwesend ist, bei einer Abwesenheit ohne ihre Art.

**Stammgäste inaktiv setzen** (`inactivePassengerRetentionDays`, Startwert 60, Grenzen 1–3650) ist keine
Löschfrist und steht deshalb neben der Standardfahrtdauer, nicht bei den Löschfristen. `FahrgastCleanupService`
setzt Stammgäste, deren letzte Fahrt länger her ist, alle 5 Minuten auf inaktiv. Gelöscht wird dabei nichts;
unter „Fahrgastinfos“ lassen sie sich wieder aktiv setzen. Auch dieser Dienst liest die Frist direkt aus der
Datenbank. Eine kürzere Frist braucht keine Rückfrage. Jeder Stammgast, der so inaktiv wird, steht im
Änderungsprotokoll (`Updated`, `Passenger`, ohne Konto, `reason: period_without_ride`).

- **Einmalige Fahrgäste:** Die Frist zählt ab dem Abschluss der Fahrt oder ab ihrem geplanten Ende, je nachdem, was
  später liegt. Sind alle Fahrgäste schon vor der Fahrt abgehakt, bleiben ihre Daten also trotzdem bis nach der Fahrt.
  Ohne Endzeit gilt das geplante Ende wie im Kalender. Wird eine Initiative gelöscht, zählen ihre Stammgäste in Fahrten
  anderer Initiativen ab dann als einmalige Fahrgäste. Ist die Frist einer solchen Fahrt schon vorbei, entfernt der
  nächste Löschlauf die Namen.
- **Hinweise im Dashboard:** Mit Enddatum zählt die Frist ab dem Enddatum. Ohne Enddatum bleibt ein Hinweis,
  solange er eingeschaltet ist; ausgeschaltet zählt sie ab der letzten Änderung oder ab seinem Beginn, je
  nachdem, was später liegt. Ein ausgeschaltet vorbereiteter Hinweis für später bleibt also stehen.
- **Benachrichtigungen,** deren Mails noch versendet werden (`Pending`, `Processing`), bleiben, bis der Versand
  abgeschlossen ist. Noch nicht versendete Mails löscht der Lauf nie.
- **Mailverlauf:** Der Schalter `enableEmailHistoryCleanup` (nur über die API, Standard „an“) schaltet das
  Löschen des Mailverlaufs ab. Die Einstellungsseite zeigt dann einen Hinweis.
- **Sitzungen und Links** bleiben einen Monat über ihren Ablauf hinaus, damit ein schon benutzter Link noch
  „Passwort schon gesetzt“ meldet statt „ungültig“. Danach sind sie für niemanden mehr nutzbar; ein gelöschter
  Link meldet „ungültig“ und verweist auf „Passwort vergessen“. Anmeldung verlängern, abmelden, neue Passwörter
  und neue Links ändern nur Sitzungen und Links, die noch nicht abgelaufen sind, und kommen dem Lauf so nicht
  in die Quere. Eine abgelaufene Einladung eines schon aktiven Kontos meldet „Passwort schon gesetzt“.
- **Mails an ein gelöschtes Konto:** Mit dem Konto verschwinden Text und volle Adresse aller Mails, die noch warten oder
  gescheitert sind. Sie werden nicht mehr versendet und stehen bis zum Ende der Frist mit gekürzter Adresse als gescheitert
  im Mailverlauf. Bei einer Mail, die genau während des Löschens entsteht, geschieht das spätestens, wenn sie an der Reihe ist. Den Text einer gesendeten Mail löscht schon der Versand. Unberührt bleibt das Versandprotokoll der
  Benachrichtigungen mit seiner eigenen Frist.
- **Verlauf einer Fahrt (F13):** Er kommt aus dem Änderungsprotokoll und endet mit dessen Frist. Weil das Protokoll
  länger bleibt als die Fahrgastdaten, enthalten seine Einträge zu Fahrten keine Namen, Adressen, Telefonnummern,
  Titel oder Bemerkungen. Einträge von vor F13 können noch den Titel einer Fahrt enthalten und laufen mit der Frist aus.
- **Nachweise:** Einträge `SETTINGS_CHANGED` und `RETENTION_CLEANUP` belegen, wer eine Frist geändert hat und
  was gelöscht wurde. Dazu zählen die früheren Einträge `EMAIL_SETTINGS_CHANGED` bestehender Installationen, die
  nur die Feldnamen nennen. Sie alle bleiben unabhängig von der Frist für das Änderungsprotokoll 3650 Tage. Eine
  geänderte Einstellung und ihr Nachweis werden gemeinsam gespeichert oder gar nicht; Speichern ohne Änderung
  schreibt keinen. Der Nachweis eines Löschlaufs entsteht erst an dessen Ende, siehe [Ablauf](#ablauf).
- **Konten im Änderungsprotokoll:** Einträge zu einem Konto nennen den Benutzernamen. Er bleibt bis zum Ende der Frist für
  das Änderungsprotokoll, auch wenn das Konto vorher gelöscht wird.
- **Konten im Verlauf der Rundmails (F17):** Zu jedem Empfänger stehen dort Vor- und Nachname, Benutzername und die
  verkürzte Adresse. Sie bleiben bis zum Ende der Frist für die Benachrichtigungen, auch wenn das Konto vorher gelöscht
  wird.
- **Verkürzen:** Die Einstellungsseite vergleicht vor dem Speichern mit den Werten auf dem Server und fragt nach,
  wenn eine Frist kürzer wird. Gespeichert wird genau das, was die Rückfrage nennt.
- **Zwischenspeicher:** Einstellungsseite, Nachweis und Löschlauf lesen die Fristen direkt aus der Datenbank,
  nicht aus dem Zwischenspeicher der Einstellungen.

## Ablauf

`RetentionCleanupBackgroundService` startet mit der Anwendung und läuft danach einmal am Tag. Er löscht über alle
Initiativen hinweg in Schritten über den Primärschlüssel: höchstens 1000 Einträge je Schritt, bei
Benachrichtigungen kommen deren Empfänger dazu. So sperrt auch ein großer Rückstand (z. B. beim ersten Lauf
nach einer Übernahme) keine Tabelle lange.

Ein Lauf, der etwas gelöscht hat, schreibt an seinem Ende `RETENTION_CLEANUP` mit der Anzahl je Datenart ins
Änderungsprotokoll, nicht zusammen mit der einzelnen Löschung. Ist die Datenbank dann nicht erreichbar oder stürzt die
Anwendung vorher ab, fehlt dieser Nachweis. Scheitert eine Datenart, laufen die anderen weiter; der Eintrag hat dann das Ergebnis
`failure` und nennt sie unter `failed`. Nach einem Fehler folgt der nächste Lauf nach einer Stunde, dann nach
jeweils der doppelten Zeit bis höchstens einen Tag (`DailyRun`). Wird die Anwendung mitten im Lauf
beendet, lautet das Ergebnis `cancelled`. Gezählt wird immer, was schon endgültig gelöscht ist.

Den gleichen Nachweis schreibt die Anonymisierung der einmaligen Fahrgäste am Ende eines Laufs, wenn er jemanden
anonymisiert hat oder es bei einer Fahrt nicht ging (Ergebnis `failure`, auch ohne anonymisierte Fahrgäste):
`temporaryParticipants` ist ihre Anzahl, `failedRides` die Zahl der Fahrten, bei denen es nicht ging. Hat ein Admin den
Lauf von Hand gestartet, steht das Konto dabei.

Bestehende Datenbanken bekommen bei der Migration die Startwerte (nicht 0). Fehlt ein Wert trotzdem, gilt der
Startwert; eine fehlende Frist bedeutet nie „alles löschen“.

## Tests

`tests/BuergerbusAPI.Tests/RetentionCleanupTests.cs`: Startwerte, Grenzen, Protokoll der Änderung in der
Detailansicht, je Datenart alt gelöscht und innerhalb der Frist behalten (auch auf die Stunde), eigene Frist je
Datenart, Nachweise, offene Mails, großer Rückstand, ein scheiternder Schritt (auch mittendrin), Abbruch,
Änderung nur zusammen mit ihrem Nachweis, veralteter Zwischenspeicher, gleichzeitiges Abmelden und neue Passwörter, Lauf beim Start, Werte
nach der Migration und fehlende Werte. `frontend/src/features/settings/retention.test.ts` (`npm run
test:settings`): wann die Einstellungsseite nachfragt.
