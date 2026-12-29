# Sammelbenachrichtigung (F17)

Eine Rundmail ist eine E-Mail an viele Personen auf einmal. Admins und Disponenten schreiben sie im Menü unter „Rundmail“.

## Prüfung des Stands vom 23.12.2026 (F17.1)

Geprüft wurden die E-Mail-Benachrichtigungen (F12.1) und die Sammelbenachrichtigung (F17.1), bevor F12 und F17 dazukamen.

| Punkt | Stand am 23.12.2026 | Heute |
| --- | --- | --- |
| Wer senden darf | nur Admins | auch Disponenten, nur an die eigene Initiative (F17.2) |
| Auswahl | nach Initiative und Rolle; einzelne Personen waren vorgesehen | alle, Rollen oder einzelne Personen (F17.2) |
| Bekannter Fehler | „nur einzelne Personen“ konnte auf alle aktiven Nutzer ausweiten | behoben, siehe [Auswahl der Empfänger](#auswahl-der-empfänger) |
| Personen und Filter zusammen | Filtermenge plus gewählte Personen | nicht möglich, die API lehnt es ab (F17.2) |
| Versand | je Empfänger ein Eintrag in der Warteschlange, einzeln gespeichert und einzeln protokolliert | je Empfänger ein Eintrag, alle zusammen gespeichert, ein Protokolleintrag je Rundmail (F17.4) |
| Minutenlimit | „je Durchlauf“, also bis etwa 600 Mails in der Minute | gilt seit dem 22.12.2026 wirklich je Minute, Standard 100 |
| Dringlichkeit, Sammelmail, Auswahl im Profil | gab es nicht | seit F12, siehe [api-structure.md](api-structure.md#dringende-e-mails); eine Rundmail ist nie dringend, wird nie gebündelt und lässt sich nicht abwählen |
| Mails bei Absage und Fahrerwechsel | gab es nicht | seit F12 |

Die Prüfung war in drei Punkten nicht mehr aktuell oder nicht vollständig:

- Die Auswahl einzelner Personen gab es am 23.12.2026 im Code nicht mehr. Die API lehnte die Angabe ab, damit sie nicht unbemerkt wegfällt.
- Das Minutenlimit galt schon seit dem Tag davor je Minute.
- Es fehlten die drei Mails zu Mietanfragen (F16): neue Anfrage, angenommen, abgelehnt.

Die Standardwerte sind geblieben: höchstens 5 Versuche je Mail nach 0, 1, 5, 30 und 120 Minuten, 180 Tage Mailverlauf, und alle 10 Sekunden sieht der Versand nach neuen Mails.

## Auswahl der Empfänger

Eine Anfrage nennt genau eine der drei Angaben. Nichts davon ist voreingestellt.

| Angabe | Wer die Mail bekommt | Zusammen mit `initiativeIds` |
| --- | --- | --- |
| `everybody: true` | alle aktiven Nutzer, auch Gäste | nur Admins: nur diese Initiativen |
| `roles` | alle aktiven Nutzer mit mindestens einer dieser Rollen | nur Admins: nur diese Initiativen |
| `userIds` | genau diese Personen | nicht möglich |

- Eine leere, unbekannte oder widersprüchliche Auswahl ergibt `400`. Es geht keine Mail hinaus. Fehlende Angaben heißen nie „alle“.
- Ist eine der gewählten Personen inzwischen gesperrt, gelöscht oder in einer anderen Initiative, bekommt niemand die Mail. Die Meldung sagt nicht, wer es ist und warum. Die Oberfläche lädt die Liste neu und nimmt die Person aus der Auswahl.
- Aktiv ist, wessen Konto nicht gesperrt ist. Dazu gehören auch eingeladene Personen, die noch kein Passwort gesetzt haben.
- Jede Person bekommt die Mail einmal, auch mit zwei Rollen.

## Was die Disposition darf

Die Grenze zieht der Server (`MayBroadcast` in `AdminNotificationEndpoints.cs`, `Reachable` in `NotificationService.cs`), die Oberfläche zeigt sie nur.

- Zur Auswahl stehen nur Personen der eigenen Initiative, mit Name und Rolle, ohne E-Mail-Adresse. Eine andere Initiative in der Anfrage ergibt `403`.
- Unter „Gesendete Rundmails“ stehen die Rundmails, die die Disposition dieser Initiative gesendet hat, auch die der Kollegen. Rundmails der Admins und Mails des Systems, zum Beispiel Einladungen, stehen dort nicht. Dafür trägt `Notification.InitiativeId` die Initiative. Bei Admins ist sie leer.
- Rundmails der Disposition aus der Zeit davor gibt es nicht, sie durfte nicht senden.
- Adressen sind im Verlauf für alle verkürzt (`m***@example.org`). „Gesendet von“ nennt der Disposition niemanden, dessen Konto gelöscht ist oder inzwischen zu einer anderen Initiative gehört; die Seite sagt das so, ohne zu wissen, was von beidem stimmt.

### Namen

Auswahl, Zusammenfassung und Verlauf nennen Vor- und Nachname und dahinter den Benutzernamen: „Erika Beispiel (ebeispiel70)“ (`NameOf` in `NotificationService.cs`). Fehlt der Name im Profil, steht dort nur der Benutzername.

- Die Suche findet jedes Wort in Name, Benutzername und Rolle, auch „Beispiel, Erika“.
- Ist der Benutzername eine E-Mail-Adresse, steht nur Vor- und Nachname da. Eine Adresse, die im Profil im falschen Feld steht, ist verkürzt. Fehlen auch die, steht dort die verkürzte Adresse. Zwei solche Konten lassen sich in der Auswahl dann kaum unterscheiden; Abhilfe ist ein Name im Profil.
- Bei den Empfängern behält der Verlauf den Namen vom Tag des Versands, bis die [Frist](data-retention.md) abläuft, auch wenn das Konto vorher gelöscht wird. Rundmails von früher nennen dort weiter den Benutzernamen. „Gesendet von“ zeigt immer den heutigen Namen des Kontos.
- Die Mail selbst begrüßt wie alle anderen mit dem Benutzernamen.

## Versand und Protokoll

- Alle Empfänger werden eingereiht oder niemand. Scheitert ein Schritt oder stürzt der Server ab, geht keine Mail hinaus.
- Die Anfrage reiht die Mails nur ein. Das Senden übernimmt danach der Mailversand im Hintergrund (`EmailBackgroundWorker`), auch nach einem Neustart.
- Geht die Antwort verloren, zum Beispiel im Funkloch, darf man es noch einmal versuchen: Die Oberfläche gibt jeder Rundmail eine eigene `id` mit. Kennt der Server sie schon, reiht er nichts ein und antwortet wie beim ersten Mal. Ein anderer Text oder andere Empfänger ergeben eine neue Rundmail. Ist unklar, ob sie eingereiht ist, sagt die Seite das und verweist auf „Gesendete Rundmails“.
- Zwischen „Versand vorbereiten“ und „Jetzt senden“ liegen mindestens 0,7 Sekunden, damit ein doppeltes Tippen nichts sendet. Die Zusammenfassung nennt alle einzeln gewählten Personen.
- Eingereiht heißt noch nicht gesendet. Bei 100 Mails in der Minute dauert eine Rundmail an 1.700 Personen etwa 17 Minuten. Dringende Mails gehen dazwischen hinaus.
- Der Verlauf nennt zu jeder Person, ob die Mail wartet, gesendet ist, nicht gesendet werden konnte oder ob unklar ist, ob sie angekommen ist. Wird ein Konto gesperrt oder gelöscht, solange die Mail noch wartet, geht sie nicht mehr hinaus; der Grund steht im Verlauf. Im Änderungsprotokoll steht jede Rundmail einmal, mit Absender, Art und Zahl der Empfänger, ohne Adressen. Dazu kommt nur, was beim Senden schiefgeht (`EMAIL_RETRY`, `EMAIL_FAILED`), und wer eine gescheiterte oder unklare Mail unter „E-Mail“ erneut sendet (`EMAIL_RETRY_MANUAL`). Die Person steht im Verlauf dann wieder auf „wartet“ und die Rundmail auf „Wird versendet“, damit ihr niemand noch einmal schreibt.

### Viele Empfänger (F17.4)

Gemessen am 26.12.2026 auf einem Entwickler-PC, mit MariaDB 11.4 in Docker und 1.700 erfundenen Empfängern:

| | Vorher | Heute |
| --- | --- | --- |
| Zeit bis zur Antwort, kurzer Text | 23 bis 47 s | 0,9 bis 1,6 s |
| Zeit bis zur Antwort, längster Text (4.000 Zeichen, nur Zeilenumbrüche) | 25 bis 28 s | 1,9 bis 4,8 s |
| Datenbankbefehle | 3.447 | 88 |
| Einträge im Änderungsprotokoll beim Einreihen | 1.701 | 1 |

- Die Antwort kommt erst, wenn alle Mails in der Warteschlange stehen. Die Vorgaben, höchstens 5 Sekunden bis zur Antwort und höchstens 30 Sekunden bis zum Einreihen, erfüllt also dieselbe Messung.
- Mit nur einem Viertel eines Prozessorkerns für die Datenbank waren es etwa 1 Sekunde bei kurzem und etwa 3 Sekunden beim längsten Text.
- Der Datenbanktreiber teilt die Mails selbst in Pakete zu 42. Das ist wichtig, weil MariaDB höchstens 16 MB je Befehl annimmt (`max_allowed_packet`) und eine lange Rundmail an 1.700 Personen über 40 MB hat.

## Tests

| Was | Wo |
| --- | --- |
| Welche Auswahl eindeutig ist, ohne Datenbank | `BroadcastChoiceTests`, in der Oberfläche `recipients.test.ts` |
| Empfänger, Rechte, Initiativen, Warteschlange, Verlauf und Protokoll | `BroadcastApiTests` |
| 1.700 Empfänger, Abbruch mittendrin, ein Protokolleintrag je Rundmail | `LargeBroadcastApiTests` |
| Wer die Wege überhaupt aufrufen darf | `EndpointRulesApiTests` |
| Versand bis ins Testpostfach, auch mit zwei Servern | `MailDeliveryTests` |
| Minutenlimit, abgelehnte Mails, Abbruch beim Senden, Stand nach „Erneut senden“ | `MailQueueTests`, `MailInterruptionTests` |
| Wer inzwischen gesperrt oder gelöscht ist, bekommt nichts mehr | `HeldBackMailApiTests` |
| Dringende Mails gehen vor, eine Rundmail lässt sich nicht abwählen | `UrgentMailApiTests`, `MailSelectionDeliveryApiTests` |
| Bedienung im Browser | `frontend/e2e/broadcast.spec.ts` |

Die Tests zu Rundmails auf dem Server tragen die Kennung F17. Ohne sie sind nur Tests, die viele Wege zusammen prüfen, vor allem `EndpointRulesApiTests`:

```bash
dotnet test backend/BuergerbusAPI.sln -c Release --filter "Anforderung=F17"
```

## Annahmen

Diese Punkte sind noch nicht mit dem Auftraggeber abgestimmt:

- Auch Gäste lassen sich anschreiben.
- Auch wer eingeladen ist und noch kein Passwort gesetzt hat, bekommt Rundmails.
- Rollen und einzelne Personen lassen sich nicht in einer Rundmail verbinden.
- Die Disposition sieht nicht, was die Admins an ihre Initiative geschickt haben.
- Im Änderungsprotokoll steht nicht mehr zu jeder Mail einer Rundmail, dass sie gesendet ist. Das steht im Verlauf der Rundmail bei jeder Person.
- Die Disposition kann auch Admins anschreiben, deren Konto zu ihrer Initiative gehört.
- Vor- und Nachname der Empfänger bleiben im Verlauf bis zum Ende der Löschfrist, auch nach dem Löschen des Kontos.
