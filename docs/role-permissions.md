# Rollen und Rechte

Der Server prüft die Rechte bei jedem Aufruf. Die Oberfläche blendet nur aus, was die Rolle nicht braucht.

## Zwei Rollen je Konto

Ein Konto kann zwei Rollen haben. Es zählt immer die höhere: Admin, Disponent, Fahrer, Gast. Die zweite Rolle fügt Rechte hinzu und nimmt keine weg. Ein Disponent mit der Rolle Fahrer plant also weiter alle Fahrten und kann zusätzlich selbst Fahrten übernehmen.

Im Code wird deshalb zuerst das höchste Recht gefragt (`AuthUtils.CanManageRides` usw.), dann `AuthUtils.IsFahrer`. Alle übrigen Konten bekommen nur, was ein Gast sehen darf. Eine Prüfung auf „ist Gast“ gibt es bewusst nicht.

## Wer sieht was

| Daten | Admin, Disponent | Fahrer | Gast |
| --- | --- | --- | --- |
| Fahrten | alle, auch Entwürfe | veröffentlichte | veröffentlichte, gekürzt |
| Fahrt im Detail | ja | veröffentlichte | nein (403) |
| Fahrgast abhaken | alle Fahrten, keine Entwürfe | eigene Fahrten, keine Entwürfe | nein (403) |
| Fahrt selbst übernehmen oder abgeben | nur mit der Rolle Fahrer | ja, keine Entwürfe | nein (403) |
| `GET /api/v1/drivers` | alle Fahrer der Initiative | nur der eigene Eintrag | nein (403) |
| `GET /api/v1/vehicles` | vollständig | ohne interne Bemerkung | nur Bezeichnung und Kennzeichen |
| Wartungen und Schäden | ja | nein (403) | nein (403) |
| Fahrgäste, Benutzer | ja | nein (403), eigenes Profil ja | nein (403), eigenes Profil ja |

Disponenten, Fahrer und Gäste sehen nur Daten ihrer Initiative, siehe [initiative-filtering.md](initiative-filtering.md).

## Neue Endpunkte

Ohne weitere Angabe verlangt jeder Pfad eine Anmeldung (`FallbackPolicy` in `Program.cs`). Das gilt auch für Pfade, die es nicht gibt: Ohne Anmeldung antworten sie mit `401`. Ein öffentlicher Endpunkt braucht `.AllowAnonymous()` und einen Eintrag in der Liste im Test `OnlyTheseEndpointsWorkWithoutLogin`.

Die Standardregel prüft nur die Anmeldung. Welche Rolle den Endpunkt nutzen darf, legt der Endpunkt selbst fest.

## Änderungen an Rollen

- Rollen werden nur zusammen mit dem Eintrag im Audit-Log gespeichert. Scheitert der Eintrag, bleibt die Rolle, wie sie war. Dasselbe gilt für neue Konten.
- Eine geänderte Rolle gilt sofort: Die betroffene Person muss sich neu anmelden. Bei der eigenen Rolle bleibt die Anmeldung bestehen, die Oberfläche lädt das Profil neu.
- Über das eigene Profil lässt sich ein deaktiviertes Fahrerprofil nicht wieder einschalten. Es wird wieder aktiv, wenn ein Admin das Konto reaktiviert oder wenn ein Admin oder Disponent die Rolle Fahrer neu vergibt (siehe [driver-role-coupling.md](driver-role-coupling.md)). Über die Schnittstelle kann ein Admin es auch einzeln einschalten, sofern das Konto aktiv ist.

## Erster Admin

Beim Start legt `SeedData` das Konto aus `SEED_ADMIN_EMAIL` nur an, wenn es noch keinen aktiven Admin gibt. Besteht das Konto schon, bekommt es in diesem Fall die Rolle Admin. Beides steht im Audit-Log mit „System“ als Benutzer.

Gibt es einen aktiven Admin, ändert ein Neustart nichts an Konten und Rollen. Weitere Admins werden dann in der Anwendung angelegt, nicht über `SEED_ADMIN_EMAIL`. Eine nur eingeladene Person zählt erst, wenn sie ihr Passwort gesetzt hat.

Ist das Konto aus `SEED_ADMIN_EMAIL` deaktiviert, bleibt es gesperrt. Gibt es dann keinen aktiven Admin, steht eine Warnung im Anwendungslog. Abhilfe: eine andere Adresse eintragen und neu starten.
