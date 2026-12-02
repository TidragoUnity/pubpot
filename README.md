# PubPot

[![CI](https://github.com/TidragoUnity/pubpot/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/TidragoUnity/pubpot/actions/workflows/ci.yml)
[![CodeQL](https://github.com/TidragoUnity/pubpot/actions/workflows/codeql.yml/badge.svg?branch=main)](https://github.com/TidragoUnity/pubpot/actions/workflows/codeql.yml)

Landingpage mit Anmeldung für Entwickler und Creator, dazu Twitch-Worker, Docker, CI/CD und Monitoring.

> Im Aufbau. Plan und Status: [docs/ROADMAP.md](docs/ROADMAP.md)

## Aufbau

| Ordner | Inhalt |
|---|---|
| `src/PubPot.Web` | Landingpage (ASP.NET Core Razor Pages, Deutsch und Englisch) |
| `src/TwitchWorker` | Sammelt regelmäßig Stream-Daten von Twitch in PostgreSQL (.NET 10) |
| `tests/PubPot.Web.Tests` | Tests der Website (xUnit v3, Testcontainers) |
| `tests/TwitchWorker.Tests` | Tests des Workers (Healthcheck, Schema-Skripte im echten Postgres) |
| `deploy/` | Compose-Dateien, Caddyfile, Datenbank-Skripte |
| `.github/` | CI-Workflows, Dependabot, Regeln für `main` |
| `docs/` | Roadmap, Entscheidungen, Rückfragen, Journal, Checkliste |

## Bauen und testen

Voraussetzung: .NET SDK 11 (genaue Version in `global.json`). Die Projekte zielen auf .NET 10 (LTS).

```bash
dotnet build PubPot.slnx
dotnet test --solution PubPot.slnx
dotnet format PubPot.slnx --verify-no-changes
```

Alles auf einmal, so wie die CI prüft (bricht beim ersten Fehler ab): `./scripts/check.sh`.
Die Datenbank-Tests brauchen ein laufendes Docker, weil Testcontainers ein eigenes Postgres startet.

## CI und Arbeitsablauf

Jede Änderung kommt über einen **Pull Request** auf `main`. Direkt pushen geht nicht (Regeln in
[`.github/rulesets/main.json`](.github/rulesets/main.json)). Ein PR lässt sich erst mergen, wenn alle Prüfungen grün
sind, und zwar nur per „Squash and merge“: ein Commit pro Änderung.

| Workflow | Wann | Was |
|---|---|---|
| [CI](.github/workflows/ci.yml): Build und Tests | jeder PR, `main`, montags | `./scripts/check.sh` wie lokal: Build mit Warnungen als Fehler, Format, alle Tests |
| CI: Images und Smoke-Test | ebenso | baut die drei Images, startet den Stack wie auf dem Server (`./scripts/smoke-test.sh`), Trivy-Scan |
| CI: Push nach GHCR | nur nach Merge auf `main` | Images mit Tag `<commit-sha>` und `main` nach `ghcr.io/tidragounity/pubpot-{web,migrate,worker}`, mit SBOM und Provenance |
| [CodeQL](.github/workflows/codeql.yml) | jeder PR, `main`, mittwochs | Sicherheitsanalyse für C#, Workflows und JavaScript |
| [Dependabot](.github/dependabot.yml) | montags | Update-PRs für NuGet, SDK, Docker-Images und Actions |

Ablauf für eine Änderung:

```bash
git switch -c 6.8-kurzname          # Branch pro Roadmap-Schritt
# … ändern, ./scripts/check.sh …
git push -u origin 6.8-kurzname
gh pr create --fill                 # PR öffnen, die CI startet
gh pr checks --watch                # warten, bis alles grün ist
gh pr merge --squash --delete-branch
```

Die fertigen Images sind öffentlich: `docker pull ghcr.io/tidragounity/pubpot-web:main`.

## Lokale Hilfsdienste (Docker)

Datenbank, Mail-Fänger und Datenbank-Oberfläche laufen in Docker. Für die Entwicklung mit `dotnet run`
nur diese drei Dienste starten:

```bash
cd deploy
cp .env.example .env        # einmalig, dann Passwörter eintragen
docker compose up -d db mailpit adminer
```

Ein einfaches `docker compose up -d --build` startet zusätzlich die Web-App als Container, hinter Caddy unter
https://localhost (die Zertifikatswarnung des Browsers einmal wegklicken, F-017). **Nicht beides gleichzeitig** gegen dieselbe Datenbank
laufen lassen: Zwei Instanzen würden sich die Hintergrund-Jobs teilen und Mails doppelt verschicken (E-037).

| Dienst | Adresse | Zweck |
|---|---|---|
| PostgreSQL 16 | `127.0.0.1:5432` | Datenbanken `pubpot` (Web) und `twitch` (Worker) mit eigenen Benutzern |
| Mailpit | http://localhost:8025 | fängt alle Mails ab, die die App lokal verschickt (SMTP auf Port 1025) |
| Adminer | http://localhost:8081 | Datenbank im Browser ansehen (Server: `db`) |

Alle Ports sind nur auf `127.0.0.1` gebunden, also nur vom eigenen Rechner aus erreichbar.
Stoppen: `docker compose down`. Alles inklusive Daten löschen: `docker compose down -v` (auch die Daten des Workers, beide Datenbanken liegen im selben Volume).

## Alles in Docker starten

So läuft die Anwendung wie später auf dem Server: Caddy vor der Web-App, Migrationen als eigener Container,
alles hinter `https://localhost`.

```bash
cd deploy
cp .env.example .env              # einmalig: die drei DB-Passwörter eintragen, der Rest ist lokal optional
docker compose up -d --build      # baut die Images und startet alles
docker compose ps -a              # alle Dienste "healthy", migrate "Exited (0)" (-a zeigt auch beendete)
```

Dann https://localhost öffnen. Der Browser warnt vor dem Zertifikat, weil Caddy es lokal selbst ausstellt.
Einmal „Trotzdem fortfahren“ klicken (oder dem Zertifikat vertrauen, siehe unten). Alle Mails landen in Mailpit
unter http://localhost:8025.

| Dienst | Adresse | Was passiert |
|---|---|---|
| `caddy` | https://localhost (80 → 443) | Reverse Proxy mit HTTPS, einziger Eingang von außen |
| `web` | nur intern (`web:8080`) | die Website, Healthcheck mit `dotnet PubPot.Web.dll healthcheck` |
| `migrate` | – | spielt die EF-Migrationen ein und beendet sich, erst danach startet `web` |
| `db`, `mailpit`, `adminer` | wie oben | wie bei den Hilfsdiensten |
| `migrate-twitch`, `worker` | – | nur mit `--profile worker` (siehe [Worker-README](src/TwitchWorker/README.md)) |

Admin-Zugang im Container: Hash erzeugen (fragt das Passwort verdeckt ab), die ausgegebene Zeile in
`deploy/.env` eintragen und `web` neu starten:

```bash
docker compose run --rm --no-deps web hash-password
docker compose up -d web          # übernimmt die geänderte .env
```

Weitere Befehle:

```bash
docker compose logs -f web                     # Log der Website (eine JSON-Zeile pro Eintrag)
docker compose logs --no-log-prefix web | jq -r '"\(.Timestamp) \(.LogLevel) \(.Message)"'  # lesbar, mit jq
docker compose up -d --build web               # nach einer Code-Änderung neu bauen und starten
docker compose --profile worker up -d --build  # mit Twitch-Worker (Zugangsdaten in .env)
docker compose down                            # alles stoppen, Daten bleiben
```

Smoke-Test wie in der CI (startet den Stack ohne Override mit fertigen Images in einem eigenen Projekt, prüft ihn
und räumt wieder auf): `./scripts/smoke-test.sh`. Vorher die Images bauen (`docker compose build`).

Monitoring, Alarme und Backups: siehe [eigener Abschnitt](#monitoring-alarme-und-backups).

### Caddy-Zertifikat vertrauen (optional)

Damit die Warnung verschwindet, Caddys lokales Stammzertifikat für deinen Windows-Benutzer eintragen
(PowerShell, keine Admin-Rechte nötig). Chrome und Edge nutzen diesen Speicher, Firefox einen eigenen.

```powershell
cd deploy
docker compose cp caddy:/data/caddy/pki/authorities/local/root.crt $env:TEMP\caddy-root.crt
certutil -user -addstore Root $env:TEMP\caddy-root.crt
```

Wieder entfernen: `certutil -user -delstore Root "Caddy Local Authority - 2026 ECC Root"`. Das Zertifikat gilt nur
für dieses Caddy-Volume. Nach `docker compose down -v` erzeugt Caddy ein neues, dann das alte entfernen und neu eintragen.

### Umgebungsvariablen (`deploy/.env`)

Compose setzt die Werte aus `deploy/.env` in `compose.yaml` ein. Jeder Container bekommt nur seine eigenen (E-037).
Die Vorlage mit Kommentaren ist [`deploy/.env.example`](deploy/.env.example).

| Variable | Pflicht | Bedeutung |
|---|---|---|
| `POSTGRES_PASSWORD`, `PUBPOT_DB_PASSWORD`, `TWITCH_DB_PASSWORD` | ja | DB-Passwörter (Superuser, Web, Worker), nur Buchstaben und Ziffern |
| `SITE_DOMAIN` | Server | Domain für Caddy, Standard `localhost` |
| `BIND_ADDRESS` | Server | `0.0.0.0` auf dem Server, Standard `127.0.0.1` |
| `EDGE_SUBNET` | – | Subnetz zwischen Caddy und web, Standard `172.30.0.0/24`. Ein zweites Projekt auf demselben Rechner braucht ein eigenes |
| `Site__BaseUrl` | – | Adresse für Links in Mails, Standard `https://${SITE_DOMAIN}` |
| `Smtp__Host`, `Smtp__Port`, `Smtp__Security`, `Smtp__Username`, `Smtp__Password`, `Smtp__FromAddress`, `Smtp__FromName` | Server | Mailversand. Lokal Standard: Mailpit |
| `Admin__Username`, `Admin__PasswordHash` | – | Admin-Bereich, ohne Hash aus |
| `Notifications__Email`, `Notifications__DiscordWebhookUrl` | – | Hinweise auf neue Anmeldungen |
| `TwitchLogin__ClientId`, `TwitchLogin__ClientSecret` | – | Login für Creator, eigene Twitch-App (geheim), ohne beide aus |
| `SteamLogin__Enabled` | – | Login für Entwickler mit Steam (`true`), Standard aus. Kein Secret nötig |
| `COMPOSE_PROFILES` | – | `worker` schaltet den Twitch-Worker dauerhaft ein |
| `Twitch__ClientId`, `Twitch__ClientSecret` | mit Worker | Twitch-App (geheim) |
| `Worker__Languages`, `Worker__IntervalMinutes`, `Worker__StopAfterHours`, `Worker__GameIds`, `Worker__UserLogins` | – | was der Worker sammelt |
| `IMAGE_TAG` | Server | Image-Version, lokal `local` |

`Proxy__KnownNetworks` folgt automatisch aus `EDGE_SUBNET`. Weitere Einstellungen wie Spam-Schutz,
Aufräum-Job und Mail-Ausgang haben Standardwerte in `appsettings.json`. Compose reicht sie bewusst nicht durch.

## Monitoring, Alarme und Backups

Läuft im Compose-Profil `monitoring` neben der Website. Die ganze Konfiguration liegt als Dateien in
`deploy/monitoring/` (Entscheidungen E-050 bis E-057).

**Starten**

1. In `deploy/.env`: `GRAFANA_ADMIN_PASSWORD=<langes Passwort>` (ohne startet Grafana nicht). Optional `ALERT_EMAIL`
   für die Alarm-Mails, sonst gehen sie an `Notifications__Email`.
2. `cd deploy && docker compose --profile monitoring up -d`

| Was | Adresse | Zugang |
|---|---|---|
| Grafana, Dashboard „PubPot – Start“ | http://localhost:3000 | `admin` und `GRAFANA_ADMIN_PASSWORD` |
| Prometheus: Messwerte, Alarme, Ziele (Status → Targets) | http://localhost:9090 | ohne Login |
| Alertmanager: aktive Alarme, stummschalten | http://localhost:9093 | ohne Login |
| Mailpit: Alarm-Mails (lokal) | http://localhost:8025 | – |

Alle Ports hängen nur an `127.0.0.1`, auch auf dem Server. Dort geht der Zugang per SSH-Tunnel (Phase 9), z. B.
`ssh -L 3000:127.0.0.1:3000 <server>`.

**Was überwacht wird**

- **Website von außen:** Der Blackbox-Exporter prüft über Caddy mit HTTPS `/health/ready`, die Startseite und die
  Umleitung von http auf https.
- **Website intern:** Anfragen, Fehlerquote, Antwortzeiten, Anmeldungen, Mails, Spam. `/metrics` liegt auf Port 9464
  und ist nur im Docker-Netz erreichbar.
- **Twitch-Worker:** Runden, Streams, letzte vollständige Runde (ebenfalls Port 9464).
- **Server und Container:** CPU, Arbeitsspeicher, Festplatte (node-exporter, cAdvisor).
- **Backups:** Erfolg, Alter und Größe.

**Alarme** gehen per Mail über die SMTP-Werte der Website. Die Regeln stehen in
`deploy/monitoring/prometheus/rules/alerts.yml` und haben Unit-Tests (`promtool test rules` in `check.sh`).

| Alarm | Wann |
|---|---|
| WebsiteNichtErreichbar | Prüfung über Caddy schlägt 2 min lang fehl |
| AppNichtErreichbar | `/metrics` der Website antwortet 2 min lang nicht |
| FehlerquoteHoch | über 5 % Serverfehler (5xx) für 5 min, ab 10 Anfragen in 5 min |
| ZertifikatLaeuftAb | Zertifikat läuft in unter 14 Tagen ab (nur mit echter Domain) |
| SteamAbfragenFehlgeschlagen | 1 h keine erfolgreiche Abfrage von Spielerzahlen bei Steam |
| WorkerOhneVollstaendigeRunde | 15 min keine vollständige Runde (nicht nach geplantem Ende) |
| WorkerNichtErreichbar | `/metrics` des Workers antwortet 5 min lang nicht |
| FestplatteFastVoll | Festplatte über 80 % für 10 min |
| MonitoringTeilAusgefallen | ein Monitoring-Dienst antwortet 5 min lang nicht |
| BackupFehlgeschlagen | letzter Backup-Lauf ohne gültiges Backup (sofort) |
| BackupZuAlt | neuestes Backup älter als 26 h |
| BackupFehlt | 1 h lang keine Backup-Messwerte |

**Einen Alarm selbst auslösen** (so in der Abnahme 7.9 geprüft). Die Mails erscheinen in Mailpit:

- `docker compose stop web` → nach etwa 3 min „Alarm: AppNichtErreichbar“. Nach `docker compose start web` kommt
  „Behoben“.
- `docker compose stop db`, dann `docker compose exec backup sh backup.sh now`:
  - nach etwa 1 min „BackupFehlgeschlagen“
  - nach einigen Minuten „WebsiteNichtErreichbar“ und „FehlerquoteHoch“

  Danach `docker compose start db` und noch einmal `backup.sh now`.

**Gut zu wissen**

- **Grafana-Passwort:** Grafana speichert das Admin-Passwort beim ersten Start in seinem Volume. Ändert man es
  später in der `.env`, greift das nicht. Entweder das Passwort in Grafana ändern oder das Volume neu anlegen:
  `docker compose rm -sf grafana`, dann `docker volume rm pubpot_grafana_data`. Dashboards gehen dabei nicht
  verloren, sie kommen aus Dateien.
- **Dashboard ändern:** In Grafana bearbeiten, als JSON exportieren und
  `deploy/monitoring/grafana/dashboards/pubpot.json` ersetzen. Unter Docker Desktop danach
  `docker compose restart grafana`, sonst bemerkt Grafana die geänderte Datei nicht.
- **Worker ganz weg:** Ist der Worker-Container ganz entfernt, meldet kein Alarm etwas. Prometheus findet ihn per DNS
  nicht mehr, absichtlich, damit es ohne Profil `worker` kein rotes Ziel gibt. Solche Fälle und einen Ausfall des
  ganzen Servers fängt in Phase 9 ein externer Dienst über `Worker__PushUrl` ab.
- **Zeiten:** Alarm-Mails zeigen sie in UTC, Backup-Dateinamen in deutscher Zeit.

### Backups und Wiederherstellung

Der Dienst `backup` läuft immer mit, auch ohne Profil `monitoring`. Er sichert beim ersten Start sofort, danach
jede Nacht um 03:00. Ablage in `deploy/backups/` (nicht im Git), 7 Tage täglich und 4 Wochen wöchentlich.

```bash
docker compose exec backup sh backup.sh now            # sofort sichern
./scripts/restore.sh                                     # vorhandene Backups anzeigen
./scripts/restore.sh daily/pubpot-<Zeit>.dump            # Datenbank pubpot daraus wiederherstellen (fragt vorher)
```

**Restore von Hand prüfen**, ohne die echte Datenbank anzufassen. Der Smoke-Test macht dasselbe automatisch:

1. Frisches Backup: `docker compose exec backup sh backup.sh now`
2. Dateiname ansehen: `./scripts/restore.sh`
3. In eine Test-Datenbank einspielen: `./scripts/restore.sh daily/pubpot-<Zeit>.dump pubpot_restore_test`
4. Vergleichen, z. B. die Anzahl der Anmeldungen in beiden Datenbanken:
   `docker compose exec db psql -U postgres -d pubpot_restore_test -c "select count(*) from signups"` (und dasselbe mit
   `-d pubpot`). Oder in Adminer (http://localhost:8081, Server `db`) durch beide Datenbanken klicken.
5. Aufräumen: `docker compose exec db dropdb -U postgres pubpot_restore_test`

## Website lokal starten

Einmalig die Verbindung zur lokalen Datenbank hinterlegen. Das Passwort ist `PUBPOT_DB_PASSWORD` aus `deploy/.env`.
Die User Secrets liegen in deinem Benutzerprofil, nicht im Repo:

```bash
cd src/PubPot.Web
dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Port=5432;Database=pubpot;Username=pubpot;Password=<PUBPOT_DB_PASSWORD>"
dotnet tool restore            # installiert dotnet-ef in der Version aus dotnet-tools.json
dotnet ef database update      # legt die Tabellen an bzw. bringt sie auf den neuesten Stand
```

Dann starten:

```bash
dotnet run --project src/PubPot.Web
```

Danach http://localhost:5080 öffnen. `/` leitet je nach Browsersprache auf `/de` oder `/en` weiter.

### Admin-Zugang (optional)

Der Admin-Bereich ist aus, solange kein Passwort-Hash gesetzt ist. Hash erzeugen (das Passwort wird verdeckt abgefragt,
mindestens 12 Zeichen) und als User Secret hinterlegen. Der Befehl gibt die passende Zeile gleich mit aus:

```bash
dotnet run --project src/PubPot.Web -- hash-password
dotnet user-secrets set "Admin:PasswordHash" "<HASH>" --project src/PubPot.Web
```

| Einstellung | Umgebungsvariable | Bedeutung |
|---|---|---|
| `Admin:Username` | `Admin__Username` | Benutzername, Standard `admin` |
| `Admin:PasswordHash` | `Admin__PasswordHash` | Hash aus `hash-password`. Leer = Admin-Bereich aus. Ein ungültiger Wert verhindert den Start. |
| `Admin:MaxFailedLogins` / `Admin:LockoutDuration` | `Admin__MaxFailedLogins` / `Admin__LockoutDuration` | Sperre nach Fehlversuchen, Standard 5 und `00:15:00` |
| `Admin:IdleTimeout` / `Admin:MaxSessionLifetime` | `Admin__IdleTimeout` / `Admin__MaxSessionLifetime` | Sitzungsdauer, Standard `08:00:00` und `1.00:00:00` |
| `Admin:LoginPostsPerWindow` / `Admin:LoginWindow` | `Admin__LoginPostsPerWindow` / `Admin__LoginWindow` | Rate-Limit pro IP, Standard 10 in `00:10:00` |

Danach ist der Admin-Bereich unter http://localhost:5080/admin erreichbar.

### Login für Creator mit Twitch (optional)

Creator melden sich unter `/de/me` („Mein Bereich“) mit ihrem Twitch-Konto an (OpenID Connect, E-062). Dafür gibt es
eine **eigene Twitch-App** nur für den Login, nie die Zugangsdaten des Workers oder der Studie. Anlegen unter
https://dev.twitch.tv/console/apps (Kategorie „Website Integration“, Client-Typ „Confidential“). Das Client-Secret
zeigt Twitch nur einmal, danach gibt es nur „New Secret“.

Twitch erlaubt als Rücksprungadresse **nur https**:

| Start | Rücksprungadresse bei Twitch eintragen | Aufruf |
|---|---|---|
| Docker-Stack über Caddy | `https://localhost/signin-twitch` | https://localhost/de/me |
| `dotnet run` | `https://localhost:5081/signin-twitch` | https://localhost:5081/de/me |
| Server | `https://<SITE_DOMAIN>/signin-twitch` | `https://<SITE_DOMAIN>/de/me` |

Für `dotnet run` einmal dem Entwicklungszertifikat von .NET vertrauen und die Zugangsdaten als User Secrets hinterlegen
(für Docker stehen sie in `deploy/.env`):

```bash
dotnet dev-certs https --trust
dotnet user-secrets set "TwitchLogin:ClientId" "<CLIENT_ID>" --project src/PubPot.Web
dotnet user-secrets set "TwitchLogin:ClientSecret" "<CLIENT_SECRET>" --project src/PubPot.Web
```

> Lokal ohne `Site:BaseUrl` baut die App die Rücksprungadresse aus der aufgerufenen Adresse. Starte den Login also über
> https://localhost:5081, nicht über http://localhost:5080, sonst lehnt Twitch die Adresse ab.

| Einstellung | Umgebungsvariable | Bedeutung |
|---|---|---|
| `TwitchLogin:ClientId` / `TwitchLogin:ClientSecret` | `TwitchLogin__ClientId` / `TwitchLogin__ClientSecret` | Zugangsdaten der Login-App. **Secret geheim halten.** Beide leer = Login aus, nur einer gesetzt = die App startet nicht. |
| `TwitchLogin:IdleTimeout` / `TwitchLogin:MaxSessionLifetime` | `TwitchLogin__IdleTimeout` / `TwitchLogin__MaxSessionLifetime` | Sitzungsdauer, Standard `08:00:00` und `1.00:00:00` |
| `TwitchLogin:LoginsPerWindow` / `TwitchLogin:LoginWindow` | `TwitchLogin__LoginsPerWindow` / `TwitchLogin__LoginWindow` | Rate-Limit für den Login-Start pro IP, Standard 20 in `00:10:00` |

Was die App von Twitch bekommt: Twitch-ID, Login-Name, Anzeigename und E-Mail-Adresse (mit dem Hinweis, ob Twitch sie
bestätigt hat). Das steht nur im Login-Cookie `__Host-pubpot-creator`. Gespeichert wird erst mit der Anmeldung als
Creator (ab Schritt 8.2). Zugangs-Tokens von Twitch verwirft die App sofort.

### Login für Entwickler mit Steam (optional)

Entwickler melden sich unter `/de/dev` („Entwickler-Bereich“) mit ihrem Steam-Konto an (OpenID 2.0, E-086). Anders
als bei Twitch braucht es **keine App, kein Secret und keinen Steam-Web-API-Schlüssel**, nur den Schalter
`SteamLogin__Enabled=true` in `deploy/.env` (für `dotnet run`: `dotnet user-secrets set "SteamLogin:Enabled" "true"`).
Steam schickt den Browser an die Adresse zurück, über die der Login gestartet wurde, lokal also am besten über Caddy
(https://localhost/de/dev).

| Einstellung | Umgebungsvariable | Bedeutung |
|---|---|---|
| `SteamLogin:Enabled` | `SteamLogin__Enabled` | `true` = Login und Seite an, sonst 404 |
| `SteamLogin:IdleTimeout` / `SteamLogin:MaxSessionLifetime` | `SteamLogin__IdleTimeout` / `SteamLogin__MaxSessionLifetime` | Sitzungsdauer, Standard `08:00:00` und `1.00:00:00` |
| `SteamLogin:MaxResponseAge` | `SteamLogin__MaxResponseAge` | So alt darf die Bestätigung von Steam höchstens sein, Standard `00:05:00` |
| `SteamLogin:LoginsPerWindow` / `SteamLogin:LoginWindow` | `SteamLogin__LoginsPerWindow` / `SteamLogin__LoginWindow` | Rate-Limit für den Login-Start pro IP, Standard 20 in `00:10:00` |

Was die App von Steam bekommt: nur die Steam-ID (SteamID64). Sie steht im Login-Cookie `__Host-pubpot-dev`, getrennt
von den Cookies für Admin und Creator. Ein Passwort sieht PubPot nie.

Im Entwickler-Bereich legt der Entwickler ein Konto mit Name und E-Mail-Adresse an (E-087). Die Adresse gilt erst nach
dem Klick auf den Link in der Mail (`/de/dev/confirm`), bis dahin bleibt eine bisherige gültig. Er sieht seine Angaben,
lädt sie als Datei herunter und löscht das Konto selbst. Im Admin-Bereich stehen alle Konten unter `/admin/developers`.
Aufbewahrung: Ohne bestätigte Adresse wird ein Konto 30 Tage nach dem letzten Besuch gelöscht. Nach 12 Monaten ohne
Besuch kommt eine Warnmail, 30 Tage später wird gelöscht, außer der Entwickler meldet sich vorher an.

Unter `/de/dev/games` („Meine Spiele“) weist der Entwickler nach, dass ihm ein Spiel gehört (E-088): PubPot schickt
einen 8-stelligen Code an die Support-Adresse aus dem Steam-Shop (`support_info.email` in `appdetails`), der Entwickler
gibt ihn ein. Erst dann wird das Spiel in den Katalog geladen. Lokal landet die Mail in Mailpit, nie beim echten
Support-Postfach.

Ohne Support-Adresse (oder ohne Zugriff darauf) stellt der Entwickler auf derselben Seite einen Antrag mit Begründung
(E-089). Das Team bekommt einen Hinweis ohne persönliche Daten (wie bei Anmeldungen), der Admin nimmt unter
`/admin/developers` an oder lehnt ab und kann jede Zuordnung wieder entziehen. Der Entwickler bekommt jedes Mal eine Mail.

| Einstellung | Umgebungsvariable | Bedeutung |
|---|---|---|
| `GameClaims:CodeLifetime` | `GameClaims__CodeLifetime` | Gültigkeit eines Codes, Standard `00:30:00` |
| `GameClaims:MaxAttempts` | `GameClaims__MaxAttempts` | Eingaben pro Code, Standard 5 |
| `GameClaims:MaxCodesPerGamePerDay` / `GameClaims:MaxCodesPerAccountPerDay` | `GameClaims__MaxCodesPerGamePerDay` / `GameClaims__MaxCodesPerAccountPerDay` | Codes in 24 Stunden pro Spiel (über alle Konten) und pro Konto, Standard 3 und 10 |

### Spiele von Steam (Katalog-Entwurf, nur Admin)

Unter `/admin/games` lädt der Admin Spiele aus dem Steam-Shop: App-ID oder Steam-Link eingeben, höchstens 10 auf
einmal (E-065). Texte kommen auf Deutsch und Englisch, Titelbild und 4 Screenshots landen in der Datenbank. Die
Twitch-Kategorie sucht die App über den Namen (nur mit Twitch-Login, siehe oben). Passt sie nicht, lässt sich die ID
von Hand setzen.

Testdaten von der Kommandozeile:

```bash
dotnet run --project src/PubPot.Web -- import-steam 730 570 413150 367520 2379780
# im Docker-Stack:
cd deploy && docker compose exec web dotnet PubPot.Web.dll import-steam 730 570 413150 367520 2379780
```

| Einstellung | Umgebungsvariable | Bedeutung |
|---|---|---|
| `Steam:DelayBetweenApps` | `Steam__DelayBetweenApps` | Pause zwischen zwei Spielen, Standard `00:00:01.5` (Limit von Steam) |
| `Steam:MaxScreenshots` / `Steam:MaxImageBytes` | `Steam__MaxScreenshots` / `Steam__MaxImageBytes` | Standard 4 Screenshots, höchstens 2 MB pro Bild |

### „Deine Spiele“ und Creator-Vorschau (Zuschauerzahlen aus dem Worker)

Angemeldete Creator sehen in „Mein Bereich“ pro Spiel Stunden live, Ø- und Spitzen-Zuschauer und Zuschauerstunden,
aus den Daten des Twitch-Workers (E-067). Unter `/admin/creators` zeigt die Vorschau dasselbe für jeden Kanal aus den
Daten, mit Beispiel-Einnahmen für Spiele aus dem Katalog.

Die Web-App liest die Datenbank `twitch` mit ihrem eigenen Benutzer `pubpot`, nur lesend und nur zwei Tabellen. Im
Docker-Stack setzt Compose `ConnectionStrings__Twitch` selbst. Für `dotnet run` optional:

```bash
dotnet user-secrets set "ConnectionStrings:Twitch" "Host=localhost;Port=5432;Database=twitch;Username=pubpot;Password=<PUBPOT_DB_PASSWORD>" --project src/PubPot.Web
```

Ohne Worker bleiben die Tabellen leer („noch nicht live gesehen“). Zum Ausprobieren den Worker eine Weile laufen lassen,
mit einer eigenen Twitch-App, **nie mit den Zugangsdaten einer laufenden Studie** (F-001).

Oder vorhandene Daten aus einer anderen Worker-Datenbank kopieren. Die Quelle wird nur gelesen, die lokalen Daten werden
ersetzt (E-070):

```bash
./scripts/copy-worker-data.sh twitch-worker-db-1     # Name des PostgreSQL-Containers der Quelle
```

### Test-Creator im Katalog (nur Admin)

Auf der Spieleseite im Katalog (`/admin/catalog/<App-ID>`) lassen sich Kanäle aus den Worker-Daten als Test-Creator
zuschalten, nur Kanäle aus der Twitch-Kategorie des Spiels (E-070). So lässt sich die Verteilung des Pots mit echten
Zuschauerzahlen ausprobieren. Die Kanäle wissen davon nichts.

Die Seite zeigt den Beitrag jedes Test-Creators und seinen Anteil an einem Beispiel-Pot, verteilt nach Zuschauerstunden
auf den Cent genau (E-071). Den Pot kannst du auf der Seite ändern, z. B. `/admin/catalog/730?pot=5000`.

Zum Vergleich lässt sich eine **Abnahmekurve** einschalten (`?curve=A`, E-072, E-074): Die Zuschauerstunden eines
Creators zählen in Stufen wie bei einer Steuer, große Kanäle erreichen die unteren Stufen schneller. Die Kurven stehen
in `appsettings.json` unter `PayoutCurves` (`Step` = Zuschauerstunden pro Stufe, `Weights` = Wert pro Stufe,
1 = 100 %, der letzte Wert gilt weiter). Eine ungültige Kurve verhindert den Start.

### Lasttest (nur lokal)

Mit k6 in Docker, nichts zu installieren (E-080, E-081). Ziel ist immer der eigene Stack über `https://localhost`.

```sh
./scripts/loadtest.sh smoke                  # 1 Nutzer, 30 s: Antwortet alles?
./scripts/loadtest.sh last --nutzer 100      # langsam hoch auf 100 Nutzer, 3 Minuten halten
./scripts/loadtest.sh spitze --nutzer 50     # plötzlich 200 Nutzer für 30 s
./scripts/loadtest.sh admin                  # Admin-Bereich: 5 Nutzer auf Katalog und Spieleseite (fragt nach dem Passwort)
./scripts/loadtest.sh --help
```

Für `admin` meldet sich k6 einmal an, alle virtuellen Nutzer teilen sich die Sitzung (E-083). Das Passwort kommt aus
`LOADTEST_ADMIN_PASSWORD` oder wird verdeckt abgefragt, es steht nie in einer Datei. Das Spiel wählst du mit
`LOADTEST_GAME=<App-ID>` (Vorgabe 730).

Standardmäßig bekommen Website, Datenbank und Caddy nur so viel CPU und RAM wie auf dem geplanten VPS
(`deploy/compose.loadtest.yaml`, zusammen 1,5 CPU und gut 2 GB, E-082). Dafür starten die drei Container neu, danach
wieder ohne Grenzen, auch bei Strg+C. Mit `--ohne-grenzen` läuft der Test mit der vollen Leistung des PCs.

Die Zusammenfassung steht im Terminal, das Ergebnis als JSON in `loadtest/results/`. Grenzwerte: 95 % der Antworten
unter 300 ms, unter 1 % Fehler. Reißt einer, endet das Skript mit Code 99. CPU und RAM pro Container zeigt Grafana
(Profil `monitoring`). Nur Seitenaufrufe, es werden keine Formulare abgeschickt.

### Spielerzahlen von Steam (nur Admin)

Die Website fragt alle 15 Minuten die aktuelle Spielerzahl jedes Katalogspiels bei Steam ab, einmal am Tag auch die Zahl
der Reviews (E-076). Steam liefert keinen Verlauf: Gesammelt wird ab dem Start, Lücken entstehen, wenn die App nicht
läuft. An Steam gehen nur App-IDs.

Die Spieleseite im Katalog zeigt die Werte im Abschnitt **Erfolgsmessung** (E-077): Spieler auf Steam und darunter
Zuschauer auf Twitch in der Kategorie des Spiels, jeweils pro Stunde, für 7 oder 30 Tage (`?range=30`), dazu die
Reviews und eine Tabelle pro Tag.

Der **Reichweiten-Rechner** im Abschnitt Test-Creator rechnet die Zugeschalteten auf eine Kampagne hoch
(`?days=30`, 1 bis 365 Tage, E-078): erwartete Zuschauerstunden, Kosten pro 100 Zuschauerstunden und Einnahmen pro
Creator. Grundlage ist die Zeit, die der Worker wirklich gemessen hat (vollständige Runden × 5 Minuten).

| Einstellung | Umgebungsvariable | Bedeutung |
|---|---|---|
| `SteamStats:Enabled` | `SteamStats__Enabled` | `false` schaltet das Sammeln ab (Standard `true`) |
| `SteamStats:Interval` | `SteamStats__Interval` | Abstand zwischen zwei Runden (Standard `00:15:00`, mindestens 1 Minute) |

### Hinweise auf neue Anmeldungen (optional)

| Einstellung | Umgebungsvariable | Bedeutung |
|---|---|---|
| `Notifications:Email` | `Notifications__Email` | Bekommt bei jeder neu bestätigten Anmeldung eine kurze Mail (ohne Name und Adresse). Leer = keine Mail. |
| `Notifications:DiscordWebhookUrl` | `Notifications__DiscordWebhookUrl` | Discord-Webhook (`https://discord.com/api/webhooks/…`). **Geheim**, nur in `.env` oder User Secrets. Leer = Discord aus. |

> Ohne Startprofil muss die Umgebung über die Variable gesetzt werden: `ASPNETCORE_ENVIRONMENT=Development`.
> Nicht `dotnet run --environment Development` verwenden. Das setzt in .NET 10 eine Umgebungsvariable namens „Development“
> und startet die App im Production-Modus, ohne CSS (siehe `docs/ENTSCHEIDUNGEN.md`, E-016).
