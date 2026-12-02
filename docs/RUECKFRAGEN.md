# Rückfragen

So funktioniert es:
- Jede Frage hat eine Nummer (`F-001` …) und den Status **offen** oder **beantwortet**.
- Bei jeder Frage steht, **ab wann sie wichtig wird** und **was ich vorschlage**.
- Du schreibst deine Antwort direkt unter **Antwort:**. Ein „ok“ reicht, wenn du meinem Vorschlag zustimmst.
- Beantwortete Fragen bleiben hier stehen, damit der Verlauf nachvollziehbar ist. Was daraus folgt, steht in [ENTSCHEIDUNGEN.md](ENTSCHEIDUNGEN.md).

---

## Offen

Fragen für die VPS-Phase (Phase 9, bis E-061 „Phase 8“). Sie ersetzen F-008 („vorerst“). **Zurückgestellt** heißt: Die Frage kommt wieder, wenn der Umzug in die Cloud ansteht (27.11.). Preise sind Netto-Richtwerte von November 2026, bitte vor der Bestellung auf der Seite des Anbieters prüfen.

### F-022 · VPS · zurückgestellt
**Wichtig ab:** Schritt 9.4.
**Vorschlag:**
- Hetzner Cloud **CX23** (2 vCPU, 4 GB RAM, 40 GB SSD, x86), Standort Deutschland (Nürnberg oder Falkenstein), Ubuntu 24.04 LTS. Laut Vergleichsseiten seit der Preisanpassung im Juni 2026 etwa 5,50 €/Monat, mit IPv4 etwa 6 €/Monat.
- **x86, nicht ARM (CAX):** Unsere Images werden nur für x86 gebaut.
- **Speicher:** 4 GB reichen für Production mit Monitoring und Staging, geschätzt 2 GB Bedarf.
- **Falls CX23 nicht bestellbar ist:** der nächstgrößere x86-Tarif.
- **Einrichtung:** Du legst den Server an und hinterlegst deinen SSH-Schlüssel. Die Einrichtung nach `docs/SERVER.md` machen wir zusammen: Du führst die Befehle aus, oder ich mache es per SSH nach deinem OK pro Befehl.

**Antwort (27.11.):** Wahrscheinlich Hetzner, noch nicht entschieden. Kommt beim Umzug in die Cloud wieder auf den Tisch.

### F-023 · Domain und DNS · zurückgestellt
**Wichtig ab:** Schritt 9.5 (Let's Encrypt braucht eine echte Domain).
**Kontext:** `pubpot.games` ist laut Auftrag noch nicht registriert. `.games` kostet je nach Anbieter etwa 25–45 €/Jahr. Wichtig ist der Verlängerungspreis, nicht das Angebot fürs erste Jahr.
**Vorschlag:** Domain bei einem Anbieter deiner Wahl registrieren, DNS kostenlos bei Hetzner (alles an einem Ort). Einträge: `pubpot.games`, `www` und `staging` als A- und AAAA-Eintrag auf den VPS.
**Frage:** Ist die Domain schon registriert, und wenn ja, wo?
**Antwort (27.11.):** Noch nicht registriert. Kommt, sobald es eine schöne Version gibt.

### F-024 · SMTP-Anbieter für Production · zurückgestellt
**Wichtig ab:** Schritt 9.6 (Staging schickt nur an Mailpit).
**Kontext:**
- Production braucht echten Mailversand: Bestätigungsmails, Hinweise an dich, Alarme.
- Hetzner sperrt bei neuen Servern ausgehend die Ports 25 und 465. Wir nehmen deshalb Port 587 mit StartTLS, das ist ohnehin unser Standard.
- Der Anbieter braucht SPF, DKIM und DMARC für die Domain, sonst landen die Mails im Spam.

**Vorschlag:** **Brevo** (Frankreich, EU). Der kostenlose Tarif erlaubt 300 Mails am Tag, für die Landingpage reicht das weit. Laut Brevo-Hilfe tragen Mails im Gratis-Tarif einen Brevo-Hinweis. Ob das auch für einzelne Mails über SMTP gilt, prüfen wir beim Einrichten.

**Alternative:** ein anderer EU-Anbieter (z. B. Scaleway Transactional Email), bezahlt pro Mail.
**Antwort (27.11.):** Für den Anfang etwas Kostenloses. Entscheidung beim Umzug in die Cloud.

### F-025 · Backups außerhalb des Servers · zurückgestellt
**Wichtig ab:** Schritt 9.8.
**Kontext:** Der Auftrag verlangt externen Speicher. Heute liegen die Backups nur auf demselben Server: Ist er weg, sind sie es auch.
**Vorschlag:**
- **Hetzner Storage Box BX11** (1 TB, etwa 3,20 €/Monat), erreichbar per SSH.
- Darauf **restic**: verschlüsselt auf deinem Rechner bzw. dem VPS, bevor etwas den Server verlässt (Anmeldedaten sind personenbezogen). Hetzner sieht nur verschlüsselte Blöcke.
- Aufbewahrung wie lokal.
- **Wichtig:** Das restic-Passwort gehört zusätzlich in deinen Passwort-Manager. Ohne es sind die Backups wertlos.

**Alternative:** S3-kompatibler Speicher (z. B. Hetzner Object Storage), ebenfalls mit restic.
**Antwort (27.11.):** Noch Zukunft. Bis dahin bleiben die Backups lokal (E-013).

### F-027 · Worker auf Production · zurückgestellt
**Wichtig ab:** Schritt 9.6.
**Kontext:** Deine Studie läuft bis etwa 03.12. mit deinen Twitch-Zugangsdaten (F-001, F-016). Zwei Worker mit derselben Client-ID teilen sich das Twitch-Limit.
**Möglichkeiten:**
- **(a)** Worker auf dem VPS erst nach Ende der Studie einschalten, mit deinen bisherigen Zugangsdaten.
- **(b)** Eine zweite Twitch-App (kostenlos) nur für den Server anlegen, dann sofort.
- **(c)** In V1 gar nicht auf dem Server.

**Vorschlag:** (b). Eigene Zugangsdaten pro Umgebung sind ohnehin sauberer, und ein Leck auf dem Server betrifft dann nicht deine Studie.
**Antwort (27.11.):** Zweite Twitch-App kommt, sobald der Umzug in die Cloud ansteht.

---

## Beantwortet

### F-001 · Der laufende Worker · beantwortet
**Kontext:** Dein Twitch-Worker läuft gerade in Docker (`twitch-worker-worker-1`, seit etwa 5 Stunden, `StopAfterHours=168`). Das ist vermutlich die einwöchige Marktstudie. Die Daten liegen im Volume `twitch-worker_pgdata`.
**Vorschlag:** Ich **kopiere** den Quellcode ins neue Repo und lasse `C:\Timo\Docker\twitch-worker` samt Containern völlig unangetastet, bis die Studie fertig ist. Die gesammelten Daten übernehmen wir später per `pg_dump` in die neue Datenbank, falls du sie behalten willst.
**Antwort (26.11.):** Ja, den Worker als eigenes Projekt mit ins Repo aufnehmen.

### F-002 · Echte Zugangsdaten in `.env.example` · beantwortet
**Kontext:** In `twitch-worker/.env.example` stehen Werte für `Twitch__ClientId`, `Twitch__ClientSecret` und `POSTGRES_PASSWORD`, die nach echten Daten aussehen. Die Beispieldatei ist dafür gedacht, ins Repo zu kommen.
**Vorschlag:** Im neuen Repo bekommt `.env.example` nur Platzhalter. Zusätzlich solltest du das Client Secret in der Twitch-Entwicklerkonsole **neu erzeugen**, falls die Datei je geteilt oder hochgeladen wurde. Das neue Secret kommt nur in die `.env`. Ich fasse die alten Dateien nicht an.
**Antwort (26.11.):** Ja, die `.env` kommt nicht ins Repo, sondern direkt in `.gitignore`.

### F-003 · Ort des Repos und GitHub · beantwortet
**Kontext:** Ich habe das Repo unter `C:\Timo\Docker\pubpot` angelegt, getrennt vom laufenden Worker. Für CI/CD brauchen wir später ein GitHub-Repo.
**Vorschlag:** Ein privates Repo `pubpot` unter deinem Konto. Hinweis: Manuelle Freigaben für Environments gibt es bei privaten Repos nur in kostenpflichtigen GitHub-Plänen, bei öffentlichen Repos sind sie kostenlos (siehe F-005).
**Antwort (26.11.):** Unter deinem eigenen Konto, **öffentlich**, auch als Showcase. Den Zugang klären wir über die GitHub CLI (siehe F-011).

### F-004 · .NET-10-SDK fehlt lokal · beantwortet
**Kontext:** Auf deinem Rechner sind die SDKs 9.0 und 11.0 installiert, aber kein 10.0. Baut lokal ein anderes SDK als in der CI, können sich `dotnet format` und die Analyzer unterschiedlich verhalten.
**Ursprünglicher Vorschlag:** Das .NET-10-SDK installieren und per `global.json` festlegen.
**Rückfrage (26.11.):** „Wäre es schlimm, es einfach mit 11 zu machen?“
**Erklärung:** Nachgeprüft: Die Laufzeit .NET 10 (10.0.15) ist bei dir installiert, nur das SDK 10 fehlt. Das ist kein Problem. Es gibt zwei Wege:
- **A (Vorschlag):** Die Projekte zielen weiter auf `net10.0` (LTS, wie im Auftrag), gebaut wird überall mit **SDK 11**: lokal, in der CI und im Docker-Build-Image. `global.json` legt SDK 11 fest, dadurch ist alles einheitlich. Ein SDK kann ältere Zielversionen problemlos bauen. Der einzige Nachteil ist ein kleiner Mehraufwand: Dependabot schlägt Paket-Updates auf 11.x vor, das unterbinde ich mit einer Regel. Die Laufzeit-Images bleiben bei `aspnet:10.0`.
- **B:** Komplett auf `net11.0` umsteigen. Seit .NET 9 hat auch die STS-Version (Standard Term Support) 24 Monate Support. .NET 11 und .NET 10 laufen deshalb beide etwa im November 2028 aus. Das wäre aber eine Abweichung vom Auftrag, und .NET 11 ist erst wenige Wochen alt.
**Antwort (26.11.):** Version A.

### F-005 · Manuelle Freigabe für Production · beantwortet
**Kontext:** Für Production verlangt der Auftrag eine manuelle Freigabe im GitHub-Environment „production“. Diese Funktion („Required reviewers“) gibt es für private Repos nur mit GitHub Team/Enterprise (kostet Geld).
**Optionen:** (a) Repo öffentlich machen: Freigabe kostenlos. (b) Privat bleiben und den Production-Deploy nur per Tag **und** manuell gestartetem Workflow (`workflow_dispatch`) erlauben. Das ist fast gleichwertig, aber ohne Freigabe-Button. (c) GitHub Team buchen.
**Antwort (26.11.):** Rückfrage „Was wäre die Alternative?“ Durch F-003 (öffentliches Repo) ist die Frage erledigt: Wir nutzen die echte, kostenlose Freigabe im Environment „production“, genau wie im Auftrag.

### F-006 · Datenbank des Workers: Schema per EF-Migration? · beantwortet
**Kontext:** Der Worker legt seine Tabellen beim Start selbst an (`CREATE TABLE IF NOT EXISTS`). Laut Auftrag laufen Migrationen als EF-Bundle vor dem App-Start. Der Worker nutzt aber gar kein EF, sondern direkt Npgsql mit `COPY`, und das ist für Massen-Inserts genau richtig.
**Vorschlag:** Web und Worker bekommen jeweils eine eigene Datenbank (`pubpot`, `twitch`) mit eigenem DB-Benutzer in derselben Postgres-Instanz. Das EF-Bundle gilt nur für die Web-App. Der Worker behält sein SQL-Schema als kleine versionierte SQL-Datei. Kein EF im Worker.
**Antwort (26.11.):** Getrennt, wie vorgeschlagen. → E-011

### F-007 · Externe Erreichbarkeitsprüfung · beantwortet
**Kontext:** Uptime Kuma läuft auf demselben VPS. Fällt der ganze Server aus, kann es dich nicht mehr warnen.
**Vorschlag:** Zusätzlich ein kostenloser externer Check (z. B. Healthchecks.io oder UptimeRobot), der nur `/health` von außen abfragt.
**Antwort (26.11.):** Nein, nur Uptime Kuma. → E-012

### F-008 · Kostenpflichtige Dienste · beantwortet (vorerst, abgelöst durch F-022 bis F-025)
**Kontext:** Folgende Dinge kosten Geld. Ich führe sie nur nach deinem OK ein:
- Hetzner VPS: Empfehlung **CX23 oder vergleichbar (2 vCPU, 4 GB RAM)**, ca. 4–6 €/Monat.
- Backup-Ziel: Hetzner Storage Box BX11 (1 TB), ca. 3–4 €/Monat, oder S3-kompatibler Speicher.
- Domain `pubpot.games`: Preis je nach Registrar.
- SMTP-Anbieter in der EU: oft gibt es einen Gratis-Tarif mit wenigen hundert Mails am Tag.
**Antwort (26.11.):** Einen VPS gibt es noch nicht, den legst du an, sobald wir mit dem Deploy beginnen. Das Backup-Ziel entscheiden wir später, bis dahin gehen Backups in einen lokalen Ordner. → E-013. Die Frage kommt vor dem Deploy wieder auf den Tisch.

### F-009 · Zugang zum Monitoring · beantwortet
**Vorschlag:** Grafana, Prometheus und Uptime Kuma nur an `127.0.0.1` binden und per SSH-Tunnel erreichen. Die Alternative wäre Caddy mit Basic Auth.
**Antwort (26.11.):** SSH-Tunnel. Aber erst einmal soll alles zum Testen lokal auf deinem PC laufen und danach auf den VPS umziehen.
**Folgefrage (26.11.):** Monitoring, Alarme und Backups also lokal **vor** dem Deploy auf den VPS bauen? → **Ja.** → E-013

### F-010 · Alarm-Kanal · beantwortet
**Frage:** Discord-Webhook für Alarme und neue Anmeldungen, oder zunächst nur E-Mail?
**Antwort (26.11.):** Nur E-Mail. → E-014

### F-011 · GitHub-Zugang und öffentliches Repo · beantwortet
**Kontext:** Du hast angeboten, mir einen Schlüssel zu geben.
**Vorschlag:** Bitte **keinen Token in den Chat** kopieren. Stattdessen meldest du dich selbst über die GitHub CLI an.
**Bei einem öffentlichen Repo zu beachten:**
1. Die Commits enthalten deine E-Mail-Adresse. Vorschlag: die anonyme GitHub-Adresse verwenden, und zwar **vor dem ersten Push**.
2. `docs/AUFTRAG.md` (dein Geschäftskonzept inkl. Pilotplan) wäre öffentlich.
3. Was einmal gepusht ist, bleibt in der Git-Historie. Deshalb prüfe ich vor jedem Push auf Secrets und richte in Phase 6 zusätzlich GitHub Secret Scanning ein.
**Antwort (26.11.):** 1. Anonym klingt gut. 2. `AUFTRAG.md` gehört in `.gitignore`.
**Umgesetzt:** Für dieses Repo ist `54796926+TidragoUnity@users.noreply.github.com` eingestellt (gilt nur hier). Die Historie wurde vor dem ersten Push umgeschrieben. `gh` ist mit einem Fine-grained-Token angemeldet, der nur für `pubpot` gilt.

### F-012 · Texte der Website prüfen · beantwortet
**Kontext:** Die Texte der Startseite und der Anmeldeseiten habe ich aus dem Auftrag abgeleitet (Deutsch und Englisch).
**Offene Punkte, die ich bewusst nicht erfunden habe:** Ablauf des Pilots rund um das Next Fest, Definition „Steam-Nettoerlös“, Messung der „Reichweite“, Größenordnung im Rechenbeispiel, Marken-Hinweis in der Fußzeile.
**Antwort (26.11.):** Die Texte passen erst einmal so. Die fünf Punkte können bei Bedarf später ergänzt werden, spätestens bei der anwaltlichen Prüfung vor dem Go-live.

### F-013 · Wie lange bleiben bestätigte Anmeldungen gespeichert? · beantwortet
**Kontext:** Unbestätigte Anmeldungen löscht die App nach 30 Tagen automatisch, Mails nach 7 Tagen. Für **bestätigte** Anmeldungen gibt es noch keine Frist. Sie bleiben, bis jemand sie im Admin-Bereich löscht (Phase 4). Die DSGVO verlangt aber, Daten nur so lange zu speichern, wie es für den Zweck nötig ist.
**Mögliche Regeln:** (a) 12 Monate nach dem letzten Kontakt bzw. der letzten Änderung, (b) bis Ende des Pilots plus X Monate, (c) unbefristet bis zum Widerruf, das müsste aber in der Datenschutzerklärung stehen.
**Vorschlag:** (a) als Startpunkt. Technisch ist das eine Zeile im Aufräum-Job. Die Entscheidung gehört aber zu den Rechtstexten und sollte mit dem Anwalt abgestimmt werden.
**Antwort (26.11.):** Ein Jahr ohne Aktivität klingt gut. Dann eine Mail, dass die Daten in den nächsten 30 Tagen gelöscht werden, falls keine Rückmeldung kommt. Und eine Mail, sobald man die Löschung verhindert hat, damit man weiß, dass es geklappt hat.
**Rückfragen dazu (26.11.):**
- Was zählt als Aktivität? → **Nur der Link „Ich möchte dabei bleiben“ in der Warnmail.** Ein erneut abgeschicktes Formular zählt nicht.
- Zählt ein aktiver Admin-Status? → **Ja.** Die Status „kontaktiert“, „Gespräch“ und „Pilot“ bzw. eine Änderung im Admin-Bereich setzen die Frist zurück.
- Wann bauen? → **Nach Phase 4**, weil der Admin-Status hineinspielt. → E-023

### F-014 · Admin-Bereich nur auf Deutsch? · beantwortet
**Wichtig ab:** Schritt 4.2.
**Kontext:** Die Regel lautet bisher: Alle Texte stehen in `.resx`, auf Deutsch und Englisch. Den Admin-Bereich nutzt aber nur eine Person, nämlich du.
**Vorschlag:** Der Admin-Bereich ist **nur auf Deutsch**, die Texte stehen direkt in den Razor-Seiten und er hat keine `/de`- oder `/en`-Route. Das spart etwa ein Drittel der Arbeit in Phase 4. Der Paritätstest bleibt für die öffentlichen Seiten wie gehabt.
**Antwort (26.11.):** Ja, Deutsch reicht.

### F-015 · Zählt der Status „Pilot“ dauerhaft als Aktivität? · beantwortet
**Wichtig ab:** Schritt 4.9.
**Kontext:** Laut E-023 zählen ein aktiver Admin-Status („kontaktiert“, „Gespräch“, „Pilot“) oder eine Änderung im Admin-Bereich als Aktivität. Unklar ist, ob ein Eintrag, der seit 12 Monaten unverändert auf „Pilot“ steht, trotzdem eine Warnmail bekommt.
**Möglichkeiten:** (a) Nur die **Änderung** zählt. Wer 12 Monate nichts ändert, bekommt die Warnmail, egal welcher Status. (b) Solange ein aktiver Status gesetzt ist, gibt es **nie** eine Warnmail.
**Vorschlag:** (a). Das ist eindeutig, die Frist hängt nicht davon ab, ob du vergisst, einen Status zurückzusetzen, und eine kurze Notiz reicht, um die 12 Monate neu zu starten.
**Antwort (26.11.):** Ja, auch „Pilot“ bekommt die Warnmail.

### F-016 · Worker lokal neben der laufenden Studie · beantwortet
**Wichtig ab:** Schritt 5.4.
**Kontext:** Deine Studie läuft noch bis etwa 03.12. mit deinen Twitch-Zugangsdaten. Startet der Worker aus `compose.yaml` mit denselben Daten, laufen zwei Worker gegen dasselbe Twitch-Limit (pro Client-ID). Das kann die Studie stören. Ohne Zugangsdaten startet der Worker gar nicht (er prüft sie beim Start).
**Möglichkeiten:** (a) Der Worker hat ein **Compose-Profil** `worker`. `docker compose up` startet ihn nicht, `docker compose --profile worker up` schon. Auf dem VPS wird das Profil per `COMPOSE_PROFILES=worker` in der `.env` eingeschaltet. (b) Der Worker startet immer mit, und du trägst bis zum Ende der Studie keine Zugangsdaten ein (Container startet dann ständig neu).
**Vorschlag:** (a). Die Abnahme in 5.8 prüft beim Worker dann Image, Schema-Skript und Healthcheck, aber keine echte Runde gegen Twitch. Eine echte Runde machen wir, wenn die Studie fertig ist oder du eine zweite Twitch-App (kostenlos) für Tests anlegst.
**Antwort (27.11.):** Planung passt, also Vorschlag (a): Profil `worker`.

### F-017 · HTTPS lokal mit Caddy · beantwortet
**Wichtig ab:** Schritt 5.6.
**Kontext:** Lokal kann Caddy kein Let's-Encrypt-Zertifikat für `localhost` holen. Er stellt sich dann selbst eins aus (eigene Zertifizierungsstelle). Der Browser warnt davor, bis du Caddys Stammzertifikat in Windows als vertrauenswürdig einträgst (ein Befehl, jederzeit wieder entfernbar).
**Möglichkeiten:** (a) Lokal **HTTPS** unter `https://localhost`, Zertifikat vertrauen ist optional und steht als Anleitung in der README. (b) Lokal nur **HTTP** über Caddy. Dann lassen sich HSTS, Secure-Cookies und das Admin-Cookie (`__Host-`) lokal nicht so testen wie auf dem Server.
**Vorschlag:** (a). Lokal läuft dann dasselbe wie später auf dem VPS, nur mit anderem Zertifikat. Ob du das Zertifikat einträgst, entscheidest du selbst. Ohne Eintrag klickst du einmal „Trotzdem fortfahren“.
**Antwort (27.11.):** HTTPS, die Zertifikatswarnung klicke ich vorerst weg.

### F-018 · Images in GHCR öffentlich oder privat? · beantwortet
**Wichtig ab:** Schritt 6.3.
**Kontext:** Die CI legt die Images in der GitHub Container Registry ab. Neue Images sind dort zunächst privat. Der VPS bräuchte dann ein eigenes Token zum Herunterladen.
**Möglichkeiten:** (a) **öffentlich:** jeder kann die Images ziehen, kein Token auf dem Server nötig. In den Images steckt nur, was ohnehin im öffentlichen Repo liegt, keine Secrets. (b) **privat:** nur du, der VPS braucht ein Token mit `read:packages`, das alle 90 Tage erneuert werden muss.
**Vorschlag:** (a). Das Repo ist ohnehin öffentlich, die Images verraten nichts Neues, und auf dem Server liegt ein Geheimnis weniger. Umstellen geht einmalig per Klick auf GitHub (Package settings → Change visibility). Das steht dann in der Checkliste.
**Antwort (27.11.):** Ja, öffentlich, wenn es kein Aufwand ist (sonst wäre auch das Token in Ordnung). → Einmal ein Klick pro Image nach dem ersten Push, also öffentlich.

### F-019 · Arbeitsweise mit Pull Requests ab Schritt 6.7 · beantwortet
**Wichtig ab:** Schritt 6.7.
**Kontext:** Bisher committe ich direkt auf `main`. Mit den Regeln aus 6.7 geht das nur noch über Pull Requests mit grüner CI. Das ist der eigentliche Sinn der CI: Nichts kommt ungeprüft auf `main`.
**Möglichkeiten:** (a) Pro Roadmap-Schritt ein Branch und ein PR. Ist die CI grün, merge ich per „Squash and merge“. Auf `main` bleibt ein Commit `x.y: …` pro Schritt wie bisher. Du kannst jeden PR vorher auf GitHub ansehen. (b) Wie (a), aber **du** mergst jeden PR selbst. (c) Weiter direkt auf `main`, mit einer Ausnahme für dich in den Regeln.
**Vorschlag:** (a). So lernst du den üblichen Ablauf kennen, die CI hat das letzte Wort, und du musst nicht bei jedem Schritt klicken. Hinweis: Jeder Push braucht im Moment deine Freigabe. Wenn du willst, erlaube ich in den Einstellungen `git push` auf Branches außer `main`.
**Antwort (27.11.):** Genau, jedes Feature entsteht in einem eigenen Branch und wird dann auf `main` gemergt. → Vorschlag (a), ab 6.1.

### F-020 · Prometheus-Endpunkt: Paket noch in der Vorschau · beantwortet
**Wichtig ab:** Schritt 7.2.
**Kontext:** Der Auftrag verlangt „Metriken über OpenTelemetry mit Prometheus-Endpunkt“. OpenTelemetry selbst ist stabil (1.21.0). Das Paket für den Prometheus-Endpunkt (`OpenTelemetry.Exporter.Prometheus.AspNetCore`) gibt es aber nur als Vorschau (`1.21.0-beta.1`), schon seit Jahren. Es kommt vom OpenTelemetry-Projekt selbst und ist weit verbreitet. „Beta“ heißt vor allem, dass sich die Schnittstelle bei einem Update noch ändern darf.
**Möglichkeiten:** (a) **Das Vorschau-Paket**, genau wie im Auftrag: Prometheus holt die Werte regelmäßig ab („Pull“). Fällt die App aus, merkt Prometheus das sofort (`up = 0`). (b) **OTLP statt Prometheus-Endpunkt:** Die App schickt die Werte mit dem stabilen OTLP-Exporter an Prometheus, das sie seit Version 3 direkt annimmt („Push“). Alles stabil, aber ohne `/metrics`-Endpunkt, und einen Ausfall erkennt man nur indirekt („keine Daten mehr“).
**Vorschlag:** (a). Sie entspricht dem Auftrag und dem üblichen Aufbau, den du später überall wiederfindest. Das Risiko ist klein: Ändert sich bei einem Update etwas, fällt es in der CI auf (Phase 6).
**Antwort (27.11.):** Ja, passt, das Vorschau-Paket nehmen. → (a)

### F-021 · Erreichbarkeit: Uptime Kuma oder Blackbox-Exporter? · beantwortet
**Wichtig ab:** Schritt 7.5.
**Kontext:** Der Auftrag nennt „Uptime Kuma (oder vergleichbar)“ für die Erreichbarkeit der Website und als Push-Monitor für den Worker. Uptime Kuma hat eine schöne Oberfläche, wird aber **nur dort eingerichtet**, per Klick. Es gibt keine offizielle Konfiguration als Datei. Außerdem hat es eigene Benachrichtigungen, also gäbe es zwei Stellen, an denen Alarme entstehen.
**Möglichkeiten:** (a) **Uptime Kuma:** Container im Profil `monitoring`, du richtest die zwei Monitore und die Mail-Benachrichtigung einmal nach meiner Anleitung ein (etwa 5 Minuten). Die Einstellungen liegen in seinem Volume. (b) **Blackbox-Exporter von Prometheus:** prüft die Website über Caddy (Status, HTTPS, Zertifikat). Den Worker überwacht Prometheus über seine Metriken aus 7.3. Alles steht als Datei im Repo, ist getestet und läuft über **einen** Alarmweg (Alertmanager). Die Push-URL des Workers gibt es trotzdem, für einen externen Dienst in Phase 8 (heute Phase 9).
**Vorschlag:** (b). Alles als Code, nichts muss von Hand nachgebaut werden, wenn ein Volume verloren geht, und alle Alarme kommen aus einer Quelle. Wenn dir eine Status-Oberfläche wie bei Kuma wichtig ist, nehmen wir (a).
**Antwort (27.11.):** Klingt gut, der Blackbox-Exporter gefällt mir. → (b)

### F-026 · Externer Wächter für den Ausfall des ganzen Servers · beantwortet
**Wichtig ab:** Schritt 9.7.
**Kontext:**
- In F-007 hast du einen externen Check abgelehnt (E-012). Damals war Uptime Kuma geplant.
- Heute überwacht Prometheus alles auf demselben Server. Fällt der VPS ganz aus, kommt **kein** Alarm.
- Der Auftrag nennt eine Push-URL für den Worker. Gebaut ist sie (`Worker__PushUrl`), aber niemand empfängt sie.

**Möglichkeiten:**
- **(a) wie entschieden, nichts Externes:** Die Push-URL bleibt leer. Den Worker überwacht weiter der Alarm „WorkerOhneVollstaendigeRunde“ aus Prometheus.
- **(b) kostenloser „Totmannschalter“ bei healthchecks.io** (EU-Firma, Gratis-Tarif):
  - Prometheus hat einen Alarm „Watchdog“, der immer feuert. Alertmanager meldet ihn alle paar Minuten an healthchecks.io.
  - Bleibt die Meldung aus (Server weg, Prometheus weg, Alertmanager weg), schickt healthchecks.io dir eine Mail.
  - Dazu ein zweiter Check für `Worker__PushUrl`.
  - Übertragen wird nur ein „Ping“, keine Daten.

**Vorschlag:** (b). Es kostet nichts und deckt genau die Lücke ab, die wir in E-058 gefunden haben.
**Antwort (27.11.):** Klingt gut. → (b), Totmannschalter bei healthchecks.io, umgesetzt mit Schritt 9.7. → E-060

### F-028 · Production vor der Prüfung der Rechtstexte · beantwortet
**Wichtig ab:** Schritt 9.6.
**Kontext:** Impressum, Datenschutzerklärung und Einwilligung sind noch Platzhalter („anwaltlich prüfen lassen“). Eine öffentlich erreichbare Seite, die Anmeldungen (personenbezogene Daten) sammelt, sollte vorher geprüfte Texte haben.
**Möglichkeiten:**
- **(a) Vorschau-Modus:** Production läuft, ist aber bis zum Go-live hinter einem Passwort (Caddy, Basic Auth, per `.env` abschaltbar). Deploy, Monitoring und Backups laufen damit schon echt.
- **(b)** Production erst deployen, wenn die Texte geprüft sind. Bis dahin nur Staging.
- **(c)** Ohne Schutz live gehen. Das ist dein Risiko, ich rate davon ab.

**Vorschlag:** (a). So ist die ganze Kette vor dem Next Fest (22.02.2027) getestet, und das Go-live ist nur noch eine Zeile in der `.env`.
**Antwort (27.11.):** Ja, Vorschau-Modus. → (a) → E-060

### F-029 · Was soll der Twitch-Login können? · beantwortet
**Wichtig ab:** Schritt 8.2.
**Vorschlag:**
- **Freiwillig und nur für Creator:** „Mit Twitch verbinden“ im Creator-Formular. Der Kanal ist damit nachweislich echt, niemand kann sich als fremder Streamer ausgeben. YouTuber und alle ohne Twitch nutzen das Formular wie bisher.
- **Double-Opt-in bleibt.** Auch wenn Twitch die E-Mail-Adresse schon bestätigt hat: Ein einheitlicher Ablauf, und die Einwilligung ist sauber belegt. Wer eine andere Adresse als bei Twitch angibt, muss sie ohnehin bestätigen.
- **„Mein Bereich“:** Angemeldete Creator sehen ihre Daten und den Status, ändern Angaben, laden ihre Daten herunter und löschen alles selbst.
- **Nicht dabei:** Login für Entwickler (z. B. später „Mit Steam anmelden“) und ein Admin-Login über Twitch. Der Admin-Login bleibt getrennt.

**Frage:** Passt das so, oder soll der Login etwas anderes können (z. B. ohne Formular, nur mit Twitch)?
**Antwort (27.11.):** Nur für Creator. Sie sollen sehen, für welche Spiele sie Zuschauer gebracht und Verkäufe ausgelöst haben und was sie verdienen.
**Daraus folgt (Plan, Schritt 8.6):**
- **Zuschauer pro Spiel sind echt:** Der Worker speichert für jeden gesehenen Stream die Twitch-ID, das Spiel und die Zuschauerzahl. Daraus entstehen Stunden live, Ø- und Spitzen-Zuschauer und Zuschauerstunden pro Spiel.
- **Verkäufe und Einnahmen gibt es noch nicht:** Es fehlen Kampagnen, Verkaufszahlen der Entwickler und Abrechnung. Sie erscheinen deshalb als **Beispielrechnung** in einer Vorschau im Admin-Bereich.
  - Pool: 25 % des Nettoerlöses für 3 Monate.
  - Annahme für das Beispiel: Verteilung nach Zuschauerstunden.
- **Echte Creator** sehen in „Mein Bereich“ nur echte Zahlen und bei Einnahmen „noch keine“.

### F-030 · Wer sieht den Spielekatalog? · beantwortet
**Wichtig ab:** Schritt 8.5.
**Kontext:** CS2 oder Dota 2 machen bei PubPot nicht mit. Stünden sie öffentlich auf der Seite, sähe das nach einer Partnerschaft mit Valve aus. Das wäre irreführend und markenrechtlich heikel.
**Vorschlag:** Der Katalog ist vorerst **nur im Admin-Bereich** sichtbar, als Entwurf für deine Gestaltung. Öffentlich wird er erst mit echten Pilot-Spielen und ihrer Zustimmung. Bilder liegen auf unserem Server, nicht bei Valve verlinkt.
**Antwort (27.11.):** Nur im Admin-Bereich, zum Ausprobieren, wie es aussehen soll.

### F-031 · Was soll beim Feinschliff passieren? · beantwortet
**Wichtig ab:** Schritt 8.6.
**Frage:** Was stört dich an der Seite oder am Admin-Bereich? Texte, Design, Abläufe, alles ist möglich. Schreib einfach eine Liste, gern auch nach und nach. Ich ordne sie dann in Schritt 8.6 ein. Wenn dir nichts einfällt, schaue ich die Seiten mit Screenshots durch und schlage dir selbst eine Liste vor.
**Antwort (27.11.):** Kein konkretes Problem. Mit Feinschliff waren vor allem mehr Funktionen gemeint. → Kein eigener Schritt, stattdessen die Creator-Übersicht (8.6).

### F-032 · Woraus wird der Anteil eines Test-Creators berechnet? · beantwortet
**Wichtig ab:** Schritt 10.2.
**Vorschlag:** Anteil unter den Zugeschalteten (wie später der echte Pot), nicht an allen Zuschauern der Kategorie wie in der Beispielrechnung aus 8.6.
**Antwort (29.11.):** Unter den Zugeschalteten. → E-069

### F-033 · Abnahmekurve schon jetzt? · beantwortet
**Wichtig ab:** Schritt 10.3.
**Vorschlag:** Ja, als Vergleich neben der Rechnung ohne Kurve, die Kurve per Konfiguration änderbar.
**Antwort (29.11.):** Ja, als Vergleich. → E-069

### F-034 · Welche Kurve zum Start? · beantwortet
**Wichtig ab:** Schritt 10.3.
**Optionen:** streng (ab Stunde 11 je −10 %, mindestens 20 %), sanft (je −5 %, mindestens 50 %) oder beide.
**Antwort (29.11.):** Beide, umschaltbar. → Kurven A und B, E-069

### F-039 · Admin-Seiten im Lasttest? · beantwortet
**Wichtig ab:** Schritt 12.3.
**Vorschlag:** Ja, als eigenes Szenario. Das Passwort kommt nur als Umgebungsvariable aus deiner Shell.
**Antwort (30.11.):** Ja, als eigenes Szenario. → E-080

### F-040 · CPU und RAM im Lasttest begrenzen? · beantwortet
**Wichtig ab:** Schritt 12.2.
**Vorschlag:** Standardmäßig an, ungefähr wie der VPS (CX23), mit `--ohne-grenzen` zum Vergleich.
**Antwort (30.11.):** Standardmäßig an. → E-080

### F-041 · Kurzer Lasttest in der CI? · beantwortet
**Wichtig ab:** Schritt 12.1.
**Vorschlag:** Ja, 30 Sekunden im Smoke-Test.
**Antwort (30.11.):** Nein, nur von Hand. → E-080

### F-042 · Login für Entwickler? · beantwortet
**Wichtig ab:** Schritt 13.1.
**Optionen:** E-Mail mit Passwort, Link per Mail ohne Passwort oder „Mit Steam anmelden“.
**Antwort (02.12.):** Mit Steam anmelden, weil PubPot dann nie ein Passwort sieht. → E-085

### F-043 · Wie weist ein Entwickler nach, dass ihm ein Spiel gehört? · beantwortet
**Wichtig ab:** Schritt 13.3.
**Vorschlag:** Code an die Support-Adresse aus dem Steam-Shop (A), sonst Freigabe von Hand durch den Admin (C). Verworfen: Code in einer öffentlichen Steam-Ankündigung (B), sicher, aber umständlich und für alle sichtbar.
**Antwort (02.12.):** Ja, A und sonst C. → E-085

### F-044 · Soll der Vault „eingelöst“ verfolgen? · beantwortet
**Wichtig ab:** Phase 15.
**Kontext:** PubPot kann nicht sehen, ob ein Key bei Steam eingelöst wurde. Möglich wäre nur, dass Creator oder Entwickler es von Hand markieren.
**Antwort (02.12.):** Nein, nur „vergeben“. → E-085

### F-045 · Was passiert mit dem Key, wenn ein Creator sein Konto löscht? · beantwortet
**Wichtig ab:** Phase 15.
**Vorschlag:** Key bleibt als „vergeben“ stehen, nur die Verbindung zum Creator wird gelöscht. Der Entwickler bekommt eine Mail mit dem Namen und den letzten Zeichen des Keys. Den Key ganz zu löschen hieße, dass er nach einem erneuten Hochladen wieder als frei gälte.
**Antwort (02.12.):** Ja. → E-085

### F-036 · Wo steht der Reichweiten-Rechner? · beantwortet
**Wichtig ab:** Schritt 11.3.
**Vorschlag:** Erst nur im Admin-Bereich, weil die Schätzung zuerst geprüft werden muss.
**Antwort (30.11.):** Ja, erst nur im Admin-Bereich. → E-075

### F-037 · Wie viele Kanäle machen in der Schätzung mit? · beantwortet
**Wichtig ab:** Schritt 11.3.
**Vorschlag:** Ein einstellbarer Anteil der Kanäle einer Kategorie, Start mit 5 %.
**Antwort (30.11.):** Keine Annahme. Teilnehmer sind die manuell zugeschalteten Test-Creator wie in Phase 10, das sind dann einfach alle, die mitmachen. → E-075

### F-038 · Lasttest in Phase 11? · beantwortet
**Wichtig ab:** Planung Phase 11.
**Vorschlag:** Eigene Phase, er hat mit Steam und Rechner nichts zu tun.
**Antwort (30.11.):** Ja, später als eigene Phase, für eine bessere Trennung. → Phase 12 (grob), E-075

### F-035 · Woher kommen genug Daten für die Kurve? · beantwortet
**Wichtig ab:** Schritt 10.4.
**Kontext:** Die 30 Minuten aus 8.6 reichen nicht: Alle Kanäle liegen unter 5 Stunden, die Kurve hätte keine Wirkung.
**Vorschlag:** Den Worker lokal einige Stunden mit der Login-App laufen lassen.
**Antwort (29.11.):** Die Daten aus dem laufenden Worker der Studie laden. → Lesende Kopie (E-069), die Studie bleibt unverändert.
