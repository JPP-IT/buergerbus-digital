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
| Versand | je Empfänger ein Eintrag in der Warteschlange | unverändert |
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

- Zur Auswahl stehen nur Personen der eigenen Initiative, mit Name und Rolle, ohne E-Mail-Adresse. Trägt ein Konto seine Adresse als Namen, steht dort dieser Name. Eine andere Initiative in der Anfrage ergibt `403`.
- Unter „Gesendete Rundmails“ stehen die Rundmails, die die Disposition dieser Initiative gesendet hat, auch die der Kollegen. Rundmails der Admins und Mails des Systems, zum Beispiel Einladungen, stehen dort nicht. Dafür trägt `Notification.InitiativeId` die Initiative. Bei Admins ist sie leer.
- Rundmails der Disposition aus der Zeit davor gibt es nicht, sie durfte nicht senden.
- Adressen sind im Verlauf für alle verkürzt (`m***@example.org`), auch wenn sie als Name eingetragen sind.

## Versand und Protokoll

- Alle Empfänger werden eingereiht oder niemand. Scheitert ein Schritt, geht keine Mail hinaus.
- Geht die Antwort verloren, zum Beispiel im Funkloch, darf man es noch einmal versuchen: Die Oberfläche gibt jeder Rundmail eine eigene `id` mit. Kennt der Server sie schon, reiht er nichts ein und antwortet wie beim ersten Mal. Ein anderer Text oder andere Empfänger ergeben eine neue Rundmail. Ist unklar, ob sie eingereiht ist, sagt die Seite das und verweist auf „Gesendete Rundmails“.
- Eingereiht heißt noch nicht gesendet. Bei 100 Mails in der Minute dauert eine Rundmail an 1.700 Personen etwa 17 Minuten. Dringende Mails gehen dazwischen hinaus.
- Der Verlauf nennt zu jeder Person, ob die Mail wartet, gesendet ist, nicht gesendet werden konnte oder ob unklar ist, ob sie angekommen ist. Im Änderungsprotokoll stehen Absender, Art und Zahl der Empfänger, keine Adressen.

## Tests

| Was | Wo |
| --- | --- |
| Welche Auswahl eindeutig ist, ohne Datenbank | `BroadcastChoiceTests`, in der Oberfläche `recipients.test.ts` |
| Empfänger, Rechte, Initiativen, Warteschlange, Verlauf und Protokoll | `BroadcastApiTests` |
| Wer die Wege überhaupt aufrufen darf | `EndpointRulesApiTests` |
| Versand bis ins Testpostfach, auch mit zwei Servern | `MailDeliveryTests` |
| Minutenlimit, abgelehnte Mails, Abbruch beim Senden | `MailQueueTests`, `MailInterruptionTests` |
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
- Die Disposition kann auch Admins anschreiben, deren Konto zu ihrer Initiative gehört.
