# Entscheidungen

Kurzes Entscheidungslog (ADR-light). Jeder Eintrag beantwortet: **Was** wurde entschieden, **warum**, und **welche Alternative** gab es?
Das ist auch dein Lernmaterial: Hier steht, warum etwas so gebaut ist.

---

## E-001 · Fortschritt in Markdown-Dateien im Repo
**Entscheidung:** Status in `ROADMAP.md`, Verlauf in `JOURNAL.md`, Fragen in `RUECKFRAGEN.md`, Begründungen hier.
**Warum:** Alles liegt versioniert neben dem Code, jede Änderung ist in der Git-Historie sichtbar, und es braucht kein extra Werkzeug.
**Alternative:** GitHub Issues/Projects. Das ist sinnvoll, sobald das Repo auf GitHub liegt und mehrere Leute mitarbeiten.

## E-002 · Ein Commit pro Roadmap-Schritt, Nachricht beginnt mit der Schrittnummer
**Warum:** Kleine, lauffähige Commits lassen sich einzeln prüfen und zurückdrehen (`git revert`), und `git log` passt direkt zur Roadmap.

## E-003 · Repo getrennt vom laufenden Worker
**Entscheidung:** Neues Repo unter `C:\Timo\Docker\pubpot`, der Worker-Code wird hineinkopiert, nicht verschoben.
**Warum:** Docker Compose leitet den Projektnamen und damit den Volume-Namen (`twitch-worker_pgdata`) aus dem Ordnernamen ab. Ein Verschieben könnte die laufende Studie stören. Bestätigt durch F-001: Der Worker wird eigenes Projekt `src/TwitchWorker`.

## E-004 · Öffentliches GitHub-Repo
**Entscheidung (F-003):** Das Repo ist öffentlich, auch als Showcase.
**Folgen:** GitHub Actions ohne Minutenlimit, Environment-Freigaben (Required reviewers) und Secret Scanning sind kostenlos. Dafür gilt: Was gepusht ist, ist öffentlich und bleibt in der Historie. Secrets liegen nur in `.env` (per `.gitignore` ausgeschlossen) und in den GitHub-Secrets.

## E-005 · Production-Freigabe über GitHub Environment
**Entscheidung (F-005):** Production-Deploy bei Tag `v*`, mit manueller Freigabe im Environment `production`, wie im Auftrag. Möglich, weil das Repo öffentlich ist (E-004).
**Alternative (verworfen):** Nur ein per Hand gestarteter Workflow (`workflow_dispatch`). Er wäre bei einem privaten Repo ohne kostenpflichtigen GitHub-Plan nötig gewesen.

## E-006 · Keine Zugangsschlüssel im Chat
**Entscheidung:** Der Zugang zu GitHub läuft über `gh auth login`, das du selbst ausführst. Tokens werden nie in den Chat kopiert.
**Warum:** Was im Chat steht, landet im Verlauf. Ein Token, das dort liegt, gilt als kompromittiert.

## E-007 · Ziel `net10.0`, gebaut mit SDK 11
**Entscheidung (F-004, Variante A):** Alle Projekte zielen auf `net10.0` (LTS). Gebaut wird lokal, in der CI und im Docker-Build-Image mit SDK 11. Die Version legt `global.json` fest. Die Laufzeit-Images sind `aspnet:10.0` und `runtime:10.0`.
**Warum:** Das **SDK** ist das Werkzeug zum Bauen, die **Laufzeit** führt das Programm aus. Ein neueres SDK baut problemlos für eine ältere Zielversion. Wichtig ist nur, dass überall dasselbe SDK verwendet wird, sonst verhalten sich `dotnet format` und die Analyzer lokal anders als in der CI.
**Folge:** Dependabot darf Microsoft-, EF-Core- und Npgsql-Pakete nicht auf 11.x heben. Dafür kommt in Phase 6 eine Ignore-Regel.

## E-009 · Gemeinsame Build-Einstellungen im Repo-Wurzelordner
**Entscheidung:** `Directory.Build.props` (Einstellungen für alle Projekte), `Directory.Packages.props` (alle Paketversionen an einer Stelle), `.editorconfig` (Code-Stil), `.gitattributes` (Zeilenenden LF), `global.json` (SDK-Version).
**Warum:** Jedes neue Projekt (Web, Tests) übernimmt die Regeln automatisch. In der CI sind Warnungen Fehler (`CI=true`), lokal nicht. Mit LF-Zeilenenden laufen Shell-Skripte im Linux-Container, mit CRLF aus Windows brechen sie ab (`/bin/sh^M: not found`).
**Alternative:** Einstellungen pro `.csproj`. Das wird schnell uneinheitlich.

## E-010 · xUnit v3 auf der Microsoft Testing Platform
**Entscheidung:** Für Tests nutzen wir `xunit.v3`, ausgeführt über die Microsoft Testing Platform (MTP). Eingeschaltet wird sie in `global.json` unter `"test": { "runner": "Microsoft.Testing.Platform" }`.
**Warum:** xUnit v2 (das noch in der `dotnet new`-Vorlage steckt) wird nur noch gewartet. xUnit v3 setzt auf MTP, und ab SDK 10 lehnt `dotnet test` den alten VSTest-Weg für solche Projekte ab. Mit MTP braucht es nur noch ein einziges Paket.
**Achtung:** Mit MTP lautet der Aufruf `dotnet test --solution PubPot.slnx` statt `dotnet test PubPot.slnx`. Testabdeckung kommt bei Bedarf in Phase 6 über `Microsoft.Testing.Extensions.CodeCoverage`.

## E-011 · Getrennte Datenbanken für Web und Worker
**Entscheidung (F-006):** Eine Postgres-Instanz mit zwei Datenbanken, `pubpot` (Web) und `twitch` (Worker). Jede hat einen eigenen DB-Benutzer, der nur auf seine Datenbank zugreifen darf. Die Web-App migriert per EF-Bundle. Der Worker bekommt ein versioniertes SQL-Skript statt `CREATE TABLE` im Code.
**Warum:** Prinzip der geringsten Rechte. Eine Sicherheitslücke in der Web-App kommt nicht an die Worker-Daten heran und umgekehrt. Getrennte Datenbanken lassen sich außerdem einzeln sichern und wiederherstellen. EF lohnt sich im Worker nicht, weil er nur zwei Tabellen hat und per `COPY` schreibt.

## E-012 · Kein externer Erreichbarkeits-Check
**Entscheidung (F-007):** Nur Uptime Kuma, kein Drittanbieter.
**Bewusst in Kauf genommen:** Fällt der ganze VPS aus (Hardware, Netz, Kernel-Panik), kommt kein Alarm, weil Uptime Kuma selbst mit ausfällt. Das lässt sich später mit einem externen Check nachrüsten.
**Abgelöst (27.11.) durch E-060:** Ein kostenloser Totmannschalter bei healthchecks.io kommt mit der VPS-Phase (Phase 9) dazu.

## E-013 · Erst alles lokal, dann der VPS
**Entscheidung (F-008, F-009):** Monitoring, Alarme und Backups werden zuerst lokal auf dem PC gebaut und getestet, **vor** dem Deploy auf den VPS. In der Roadmap sind die Phasen 7 und 8 deshalb gegenüber dem Auftrag getauscht. Lokal gehen Alarm-Mails an Mailpit und Backups in einen lokalen Ordner. Auf dem VPS sind die Monitoring-Oberflächen später nur per SSH-Tunnel erreichbar.
**Warum das funktioniert:** Genau dafür gibt es Docker. Dieselben Compose-Dateien laufen lokal und auf dem Server, nur die Umgebungsvariablen unterscheiden sich. Die CI auf GitHub braucht keinen VPS.
**Einschränkung lokal:** Unter Docker Desktop misst node-exporter die Linux-VM von Docker, nicht Windows selbst. Für die Festplatten-Warnung ist das zum Üben in Ordnung, echte Werte gibt es erst auf dem VPS.

## E-014 · Alarme und Benachrichtigungen nur per E-Mail
**Entscheidung (F-010):** Alarme und Hinweise auf neue Anmeldungen kommen per E-Mail. Den Discord-Webhook aus dem Auftrag („optional“) baue ich trotzdem ein. Er bleibt aber aus, bis eine Umgebungsvariable gesetzt ist.

## E-015 · Eigenes CSS statt Bootstrap, Schriften im Repo
**Entscheidung:** Kein CSS-Framework, sondern ein eigenes Stylesheet mit Design-Tokens (CSS-Variablen). Inter (Fließtext) und Space Grotesk (Überschriften) als variable WOFF2-Dateien unter `wwwroot/fonts`, Lizenz (SIL OFL) liegt daneben.
**Warum:** Die Webapp-Vorlage bringt Bootstrap und jQuery mit, zusammen gut 300 KB, von denen wir kaum etwas brauchen. Der Auftrag will wenig JavaScript und Lighthouse über 90. Selbst gehostete Schriften bedeuten: Der Browser fragt keinen fremden Server an, es wird keine IP-Adresse an Google übertragen, und es ist kein Cookie-Banner nötig.
**Hell/Dunkel:** Standard ist die Systemeinstellung (`prefers-color-scheme`). Der Schalter speichert die Wahl nur im Browser (`localStorage`). Ohne JavaScript bleibt er versteckt.

## E-016 · Statische Dateien über `MapStaticAssets`
**Entscheidung:** `app.MapStaticAssets()` statt `UseStaticFiles()`.
**Warum:** Ab .NET 9 werden CSS, JS und Schriften beim Build komprimiert (gzip/Brotli) und bekommen einen Fingerprint im Namen (`site.1mu24v7f3n.css`). Dadurch dürfen Browser sie dauerhaft cachen, und nach einer Änderung lädt trotzdem jeder die neue Version. Das zahlt direkt auf die Lighthouse-Performance ein.
**Stolperstein:** Die Fingerprint-URLs funktionieren nur im Modus `Development` oder in einem veröffentlichten Build (`dotnet publish`). Zum Starten deshalb `ASPNETCORE_ENVIRONMENT=Development` setzen. Achtung: `dotnet run --environment X` setzt in .NET 10 eine **Umgebungsvariable** mit dem Namen X, nicht die ASP.NET-Umgebung.

## E-017 · Sprachen über das URL-Präfix, Cookie nur nach Klick
**Entscheidung:**
- Jede Seite hat ein Sprachpräfix (`/de/...`, `/en/...`). Gesetzt wird es zentral über eine Razor-Pages-Konvention (`CultureRouteConvention`). Erlaubt sind nur `de` und `en` in Kleinbuchstaben.
- `/` leitet weiter: gewählte Sprache (Cookie) → Browsersprache (`Accept-Language`) → Deutsch.
- Der Umschalter (`/lang/{de|en}?returnPath=…`) setzt das Cookie `pubpot_lang` **nur beim Klick**.
- Sprachvorschlag: Ohne Cookie und bei abweichender Browsersprache erscheint eine Leiste in der vorgeschlagenen Sprache.
- Texte liegen in `Resources/SharedResource(.en).resx` (Layout) und `Resources/Pages/<Seite>(.en).resx`. Deutsch ist die neutrale Grundsprache.
- `hreflang` für de, en und `x-default` (= `/`), dazu `canonical`. Fehlerseiten bekommen `noindex`.

**Warum:** Eigene URLs pro Sprache sind für Suchmaschinen eindeutig, und Links lassen sich in einer festen Sprache teilen. Ein Cookie, das erst nach einem Klick gesetzt wird, dient einer ausdrücklich gewünschten Funktion. Ein Banner ist dafür nicht nötig (für die Datenschutzerklärung notiert, anwaltlich prüfen lassen).
**Sicherheit:** `returnPath` akzeptiert nur lokale Pfade mit Sprachpräfix, alles andere führt zur Startseite. Das verhindert Open Redirects wie `?returnPath=//evil.com`.
**Alternative:** Sprache nur per Cookie oder Header, ohne eigene URL. Das ist schlechter für SEO, und Links lassen sich nicht sprachgenau teilen.

## E-018 · Strikte CSP und Security-Header von Anfang an
**Entscheidung:** Eine Middleware (`Security/SecurityHeaders.cs`) setzt auf jede Antwort: CSP nur mit `'self'` (kein `unsafe-inline`, kein `unsafe-eval`, keine Inline-Styles), `X-Content-Type-Options`, `X-Frame-Options: DENY`, `Referrer-Policy: same-origin`, `Permissions-Policy` und `Cross-Origin-Opener/Resource-Policy`. Dazu kommt HSTS für ein Jahr inklusive Subdomains, aber ohne `preload`. Der `Server`-Header ist abgeschaltet. Die Cookie-Policy gilt für alle Cookies: HttpOnly, SameSite=Lax, Secure bei HTTPS.
**Warum jetzt:** Eine CSP nachträglich einzuführen ist mühsam, weil dann überall Inline-Skripte und -Styles auffallen. Von Anfang an strikt heißt: Jede Verletzung zeigt sich sofort im Browser.
**Folge für die Entwicklung:** Kein `style="…"` und kein `<script>…</script>` im Markup. Styles gehören nach `site.css`, Skripte als Datei nach `wwwroot/js`.
**Noch offen (Phase 5):** HSTS und `upgrade-insecure-requests` greifen nur, wenn die App HTTPS erkennt. Hinter Caddy kommt das über `X-Forwarded-Proto`, dafür braucht es die Forwarded-Headers-Middleware. → Erledigt in 5.1 (E-033).
**Warum kein `preload`:** Ein Eintrag in die HSTS-Preload-Liste der Browser lässt sich kaum rückgängig machen. Das entscheiden wir, wenn die Domain sicher feststeht.

## E-019 · Was die Tests absichern (und warum so)
**Entscheidung:** Integrationstests mit `WebApplicationFactory`: Die echte App läuft im Speicher, ohne Port und ohne Browser. Dazu kommen Tests, die Quelldateien direkt prüfen (`.resx`, `site.css`).
**Die Leitidee:** Was ich einmal von Hand geprüft habe (curl, Screenshots, Kontrast-Rechnung), wird ein Test. Dann prüft die CI es bei jedem Pull Request erneut.
**Gegenprobe:** Zwei Fehler absichtlich eingebaut (Kontrast zu niedrig, englischer Text fehlt). Beide Tests wurden rot.
**Lernpunkt:** Fehlt ein englischer Text, zeigt .NET still den deutschen an, ohne Fehler und ohne sichtbaren Schlüssel. Nur der Paritätstest (`ResourceTests`) findet das.
**Nicht automatisiert:** Lighthouse. Dafür braucht es Chrome in der CI, das kommt in Phase 6 als eigener, optionaler Schritt dazu.

## E-020 · Datenmodell und Ablauf der Anmeldung (Phase 3)
**Entscheidungen:**
1. **Eine Anmeldung pro E-Mail und Rolle.** Meldet sich dieselbe Adresse noch einmal als Entwickler an, wird der bestehende Eintrag aktualisiert und kein zweiter angelegt (Zusammenführen, wie im Auftrag). Meldet sich jemand als Entwickler **und** als Creator an, gibt es zwei Einträge, weil das zwei verschiedene Akquise-Vorgänge sind. Die E-Mail wird für den Vergleich normalisiert (Leerzeichen weg, Kleinschreibung).
2. **Änderungen an bestätigten Einträgen erst nach erneuter Bestätigung.** Sonst könnte jeder, der eine fremde E-Mail-Adresse kennt, deren Daten überschreiben. Die neuen Angaben warten deshalb, bis der Link in der neuen Mail angeklickt wurde.
3. **Bestätigungs-Token:** 32 Zufallsbytes im Link, in der Datenbank steht nur der SHA-256-Hash. Wer die Datenbank liest, kann damit keine Anmeldung bestätigen. Gültigkeit: 30 Tage, passend zur automatischen Löschung.
4. **Bestätigen per Button (POST), nicht schon beim Öffnen des Links (GET).** Viele Mail-Programme und Virenscanner öffnen Links in Mails automatisch vorab. Ein reiner GET würde Anmeldungen bestätigen, ohne dass ein Mensch geklickt hat.
5. **Mail-Ausgang (Outbox) in der Datenbank.** Das Formular speichert die Mail in einer Tabelle, ein Hintergrunddienst verschickt sie mit Wiederholungen. Ist der SMTP-Server kurz weg, geht die Anmeldung trotzdem nicht verloren, und das Formular wartet nicht auf den Mailserver.
6. **Keine IP-Adressen in der Datenbank.** Das Rate-Limiting arbeitet nur im Arbeitsspeicher (Datensparsamkeit).
7. **Spam wird still verworfen.** Füllt ein Bot den Honeypot aus oder ist er zu schnell, sieht er trotzdem die Danke-Seite. So lernt er nicht, was ihn verraten hat.

## E-021 · Mails: nur Text, Links nur aus `Site:BaseUrl`, Versand über Outbox
**Entscheidungen:**
- **Nur Text-Mails** (kein HTML). Weniger Angriffsfläche: Ein Name mit HTML darin kann nichts anrichten. Zustellbarkeit und Barrierefreiheit sind gut, und es gibt kein Template, das gepflegt werden muss.
- **Absolute Links nur aus `Site:BaseUrl`.** Außerhalb von Development bricht die App ohne diese Einstellung beim Start ab. Grund ist die sogenannte Host-Header-Injection: Wer das Formular mit `Host: boese.example` abschickt, würde sonst echte PubPot-Mails mit fremden Links an beliebige Adressen auslösen.
- **SMTP über MailKit 4.18** (die bewährte 4er-Reihe, 5.0 ist ganz neu). `Smtp:Security` steht standardmäßig auf `StartTls` und verlangt damit Verschlüsselung. `None` gibt es nur lokal für Mailpit.
- **Outbox mit Wiederholungen:** 1, 2, 4, 8 … Minuten, höchstens 1 Stunde, maximal 10 Versuche. Ins Log kommt nur die Mail-ID, nie der Empfänger.
- **Nur eine Instanz verschickt.** Liefen mehrere App-Instanzen gleichzeitig, könnte eine Mail doppelt rausgehen. Dafür bräuchte es dann `SELECT … FOR UPDATE SKIP LOCKED`. Für V1 mit einem Container reicht das so.

## E-022 · Spam-Schutz in Schichten, Data-Protection-Schlüssel in der Datenbank
**Entscheidungen:**
- **Honeypot** (Feld „Website“, außerhalb des sichtbaren Bereichs, `aria-hidden`, `tabindex=-1`) und **Mindestausfüllzeit** (3 s, Zeitstempel per Data Protection signiert und verschlüsselt). Ein Treffer wird **still verworfen**: Der Bot sieht die Danke-Seite, gespeichert wird nichts.
- **Fehlender oder ungültiger Zeitstempel** wird nicht still verworfen. Dann erscheint ein Hinweis „bitte erneut absenden“, und die Eingaben bleiben erhalten. Grund: Das kann auch einen Menschen treffen, etwa wenn das Formular sehr lange offen war.
- **Rate-Limiting** nur für POST: 5 pro IP und 10 Minuten. Bei Überschreitung kommt 429 mit eigener Seite. Die IP ist nur Schlüssel im Arbeitsspeicher, sie wird nie gespeichert oder geloggt.
- **Sperrfrist für Mails:** höchstens eine Bestätigungsmail pro Anmeldung alle 5 Minuten. Das schützt Dritte davor, mit Mails geflutet zu werden.
- **Data-Protection-Schlüssel in der Datenbank** (`data_protection_keys`, eigene Migration). Im Container würden sie bei jedem Neustart verloren gehen. Dann wären offene Formulare ungültig, und später würden alle Admins abgemeldet.
- **Statusseite `/status/{code}`** statt einer reinen 404-Seite: Sie zeigt passende Texte für 404, 429 und alles andere.

**Offen für Phase 5:** Hinter Caddy sieht die App ohne Forwarded Headers nur die IP von Caddy. Alle Besucher würden sich dann ein Rate-Limit teilen. → Erledigt in 5.1 (E-033).

## E-023 · Aufbewahrung bestätigter Anmeldungen (F-013)
**Entscheidung:**
1. Eine bestätigte Anmeldung gilt als **inaktiv**, wenn 12 Monate lang nichts passiert ist. Aktivität ist entweder ein Klick auf „Ich möchte dabei bleiben“ oder ein aktiver Admin-Status („kontaktiert“, „Gespräch“, „Pilot“) bzw. eine Änderung im Admin-Bereich.
2. Dann geht eine **Warnmail** raus: „Deine Daten werden in 30 Tagen gelöscht“, mit dem Link „Ich möchte dabei bleiben“. Den bestätigt man wie beim Double-Opt-in per Button, damit Mail-Scanner ihn nicht auslösen.
3. Ein Klick löst eine **Bestätigungsmail** aus („Löschung verhindert“), und die 12 Monate beginnen neu.
4. Ohne Klick wird die Anmeldung **30 Tage nach der Warnmail gelöscht**.
5. Ein erneut abgeschicktes Formular zählt **nicht** als Aktivität (Wunsch aus F-013).

**Umsetzung:** nach Phase 4 (eigener Schritt), mit einer neuen Spalte für die letzte Aktivität und dem Zeitpunkt der Warnmail. Die Datenschutzerklärung beschreibt die Frist erst, wenn sie gebaut ist. Anwaltlich prüfen lassen.

**Ergänzung (F-015):** Als Aktivität zählt nur eine **Änderung** im Admin-Bereich (Status, Notiz, Datum), nicht der Status an sich. Auch ein Eintrag, der 12 Monate unverändert auf „Pilot“ steht, bekommt also die Warnmail. **Warum:** Die Frist ist so eindeutig und hängt nicht davon ab, ob ein Status vergessen wurde. Eine kurze Notiz reicht, um die 12 Monate neu zu starten.

## E-024 · Admin-Bereich nur auf Deutsch (F-014)
**Entscheidung:** Der Admin-Bereich unter `/admin` ist nur auf Deutsch. Die Texte stehen direkt in den Razor-Seiten, nicht in `.resx`, und es gibt keine `/de`- oder `/en`-Route.
**Warum:** Ihn nutzt nur eine Person. Eine zweite Sprache würde die Arbeit in Phase 4 um etwa ein Drittel erhöhen, ohne dass jemand davon etwas hat. Der Paritätstest gilt weiter für alle öffentlichen Seiten.
**Alternative:** Wie die öffentlichen Seiten über `.resx` in DE/EN. Das lohnt sich erst, wenn weitere Admins dazukommen, die kein Deutsch sprechen.

## E-025 · Admin-Passwort als PBKDF2-Hash, Hilfsbefehl in der Web-App
**Entscheidungen:**
- **Nur der Hash steht in der Konfiguration** (`Admin__PasswordHash`), nie das Passwort. Wer die Umgebungsvariablen oder ein Backup der `.env` sieht, kennt das Passwort damit noch nicht.
- **Verfahren:** `PasswordHasher` aus ASP.NET Core Identity (PBKDF2 mit HMAC-SHA512, 100 000 Runden, zufälliges Salt). Er ist schon in ASP.NET Core enthalten, also kommt kein neues Paket dazu. Das Verfahren ist absichtlich langsam, damit ein gestohlener Hash nicht schnell durchprobiert werden kann. Das Salt sorgt dafür, dass dasselbe Passwort jedes Mal einen anderen Hash ergibt.
- **Der Hash ist Base64**, also ohne `$`. Andere Formate (bcrypt, Argon2) beginnen mit `$2b$…` bzw. `$argon2id$…`. Docker Compose würde das `$` in einer `.env` als Variable lesen und den Wert still verstümmeln.
- **Hilfsbefehl in der Web-App** (`dotnet run --project src/PubPot.Web -- hash-password`) statt eines eigenen Tools. So funktioniert er später auch im Container (`docker compose run --rm web hash-password`). Das Passwort wird verdeckt abgefragt und landet nicht in der Shell-Historie.
- **Kein Hash, kein Admin:** Fehlt `Admin__PasswordHash`, ist der Bereich aus (404). Ein **kaputter** Hash (etwa beim Kopieren abgeschnitten) verhindert dagegen den Start (fail fast), sonst würde jeder Login scheitern, ohne dass man den Grund sieht.
**Alternative:** ASP.NET Core Identity komplett mit Benutzertabelle. Das ist für ein einziges Konto zu groß: Es bräuchte Migrationen, Registrierung und Passwort-Reset, die wir nicht wollen.

## E-026 · Admin-Login: Cookie, Sperre und Sitzungen
**Entscheidungen:**
- **Cookie-Login** mit dem eingebauten Cookie-Schema von ASP.NET Core. Das Cookie ist mit Data Protection verschlüsselt und signiert. Weil die Schlüssel in der Datenbank liegen, überlebt ein Login einen Neustart (E-022).
- **Cookie `__Host-pubpot-admin`** mit `Secure`, `HttpOnly` und `SameSite=Strict`. Es ist ein Sitzungscookie und endet also, wenn der Browser geschlossen wird. Das Präfix `__Host-` zwingt den Browser, das Cookie nur mit Secure, ohne Domain und mit `Path=/` anzunehmen, sodass keine Subdomain es setzen kann. `Strict` heißt: Bei Anfragen von fremden Seiten fehlt das Cookie, auch beim Klick auf einen Link in einer Mail. Dann kommt zuerst der Login und danach direkt die gewünschte Seite.
- **Sitzungsdauer:** 8 Stunden ohne Aktivität (jede Anfrage verlängert), höchstens 24 Stunden insgesamt.
- **Sperre für das Konto:** Nach 5 Fehlversuchen in Folge ist der Login für 15 Minuten gesperrt, auch für das richtige Passwort. Dazu kommt ein **Rate-Limit pro IP** (10 Login-Versuche in 10 Minuten). Die Kontosperre hilft auch gegen Angreifer mit vielen IP-Adressen. Der Preis: Ein Angreifer kann den Login zeitweise blockieren. Für ein einziges Admin-Konto ist das vertretbar. Die IP-Erkennung hinter Caddy kommt in Phase 5.
- **Gleich lange Prüfung:** Benutzername und Passwort werden immer beide geprüft, und der Name wird in fester Zeit verglichen. So verrät die Antwortzeit nicht, welcher Teil falsch war.
- **Abmelden sperrt die Sitzung:** Ein Cookie trägt alles selbst und wäre sonst nach dem Abmelden weiter gültig, falls jemand es kopiert hat. Die abgemeldeten Sitzungen stehen in einer Liste im Arbeitsspeicher. **Grenze:** Nach einem Neustart ist die Liste leer, und ein vorher kopiertes Cookie gilt wieder bis zu seinem Ablauf (höchstens 24 Stunden). Für V1 reicht das. Sonst bräuchte es eine Tabelle.
- **Passwortwechsel beendet alle Sitzungen:** Das Cookie enthält einen Fingerabdruck von Benutzername und Passwort-Hash. Passt er nicht mehr, wird man abgemeldet.
- **Schutz aller Seiten über eine Konvention** (`AuthorizeFolder("/Admin")`) statt einzeln per Attribut. Ein Test findet alle Admin-Seiten selbst und prüft, dass jede außer dem Login geschützt ist.
- **Nichts zwischenspeichern:** Admin-Seiten senden `Cache-Control: no-store` und `X-Robots-Tag: noindex`. Der Pfad `/admin` steht bewusst nicht in `robots.txt`, weil die Datei öffentlich ist und den Pfad nur bekannter machen würde.
- **Ins Log** kommen Fehlversuche und Sperren, aber nie der eingegebene Benutzername. Dort steht oft versehentlich das Passwort.
**Alternative:** ASP.NET Core Identity mit Benutzertabelle, Lockout und Sicherheitsstempel in der Datenbank. Das ist für ein Konto zu groß (siehe E-025). Für mehrere Admins wäre es der richtige Weg.

## E-027 · Admin-Liste: Filter in der URL, Suchtext nur per POST
**Entscheidungen:**
- **Filter ohne Personenbezug** (Art, bestätigt, Status, Sprache, Seite) stehen in der URL, z. B. `/admin?kind=Developer&status=Contacted`. So funktionieren Neu laden, Zurück und Lesezeichen.
- **Der Suchtext geht nur per POST.** Er enthält oft eine E-Mail-Adresse oder einen Namen. In einer URL würde er in Server-Logs (später Caddy), im Browserverlauf und im Referrer landen. Der Auftrag sagt: „keine personenbezogenen Daten in URLs“. Ein Suchtext in der URL wird ignoriert.
- **Post/Redirect/Get:** Wird das Formular ohne Suchtext abgeschickt, leitet die Seite auf die passende GET-Adresse weiter. Mit Suchtext wird das Ergebnis direkt angezeigt. Neu laden fragt dann „Formular erneut senden?“, das ist der Preis.
- **Seitenwechsel über Buttons im selben Formular** (`name="p"`), damit Filter und Suchtext erhalten bleiben. `page` geht als Name nicht, weil Razor Pages diesen Routenwert selbst belegt (Seitenpfad).
- **Suche mit `ILIKE`** (Groß-/Kleinschreibung egal) in Name, E-Mail, Studio, Spiel und Kanal. `%` und `_` aus der Eingabe werden maskiert und gelten als normale Zeichen. Ohne Volltextindex: Bei ein paar hundert Zeilen reicht ein Durchsuchen der Tabelle.
- **50 pro Seite**, neueste zuerst. Eine zu große Seitenzahl springt auf die letzte Seite.
**Alternative:** Alles per GET (einfacher, aber E-Mail-Adressen in Logs) oder alles per POST (keine Lesezeichen, kein Zurück).

## E-028 · Löschen für DSGVO-Löschanfragen
**Entscheidungen:**
- **Endgültig löschen statt nur verstecken.** Wer eine Löschung verlangt, hat Anspruch darauf, dass die Daten wirklich weg sind. Ein „gelöscht“-Kennzeichen würde die Daten weiter speichern.
- **Was gelöscht wird:** die Anmeldung, ihre Bestätigungslinks (per `ON DELETE CASCADE`) und **alle** Mails an diese Adresse im Mail-Ausgang, auch schon versendete. Die enthalten die Adresse und würden sonst noch bis zu 7 Tage gespeichert. Die Adresse wird ohne Rücksicht auf Groß-/Kleinschreibung verglichen. Alles läuft in einer Transaktion.
- **Ausnahme:** Gibt es unter derselben Adresse noch eine Anmeldung in der anderen Rolle, bleiben die Mails erhalten, weil sie zu dieser gehören könnten. Die Rückfrage-Seite weist darauf hin und verlinkt die andere Anmeldung. Bei einer Löschanfrage löscht man dann beide.
- **Zwei Schritte:** Erst eine Seite „Wirklich löschen?“ (GET ändert nichts), dann der Button (POST mit Antiforgery-Token). Ein versehentlicher Klick oder ein vorab geladener Link löscht so nichts.
- **Ins Log kommt nur die ID** und die Zahl der entfernten Mails, nie Name oder Adresse. Sonst stünde die gelöschte Person weiter im Log.
- **Grenze:** In Backups (Phase 7) bleiben die Daten bis zur Rotation erhalten. Das muss in der Datenschutzerklärung stehen (anwaltlich prüfen lassen).
**Alternative:** Anonymisieren (Name und Adresse überschreiben, Rest behalten), z. B. für Statistiken. Für V1 gibt es keine Statistik, die das bräuchte.

## E-029 · CSV-Export für Excel, mit Schutz vor CSV-Injection
**Entscheidungen:**
- **Export der gefilterten Liste:** Der Button „CSV exportieren“ sitzt im Filterformular der Liste und schickt es per `formaction` an `/admin/export`. Filter und Suchtext kommen so mit, ohne dass der Suchtext in einer URL steht (E-027).
- **Format für deutsches Excel:** UTF-8 **mit BOM** (ohne BOM zeigt Excel Umlaute falsch an), **Semikolon** als Trenner (Excel mit deutscher Einstellung erwartet es so), Zeilenende CRLF, Felder mit `;`, `"` oder Zeilenumbruch in Anführungszeichen (RFC 4180). Datumsangaben deutsch und in der Zeitzone Europe/Berlin.
- **CSV-Injection:** Beginnt eine Zelle mit `=`, `+`, `-`, `@`, Tab oder CR, kommt ein `'` davor. Sonst würde Excel einen Namen wie `=HYPERLINK("https://boese.example")` als Formel ausführen. Die Daten stammen aus einem öffentlichen Formular, also von Fremden. Der Preis: Eine Telefonnummer wie `+49…` erscheint als `'+49…`.
- **Alle Spalten** inklusive Notiz und Einwilligung (Version und Zeitpunkt). Damit lässt sich auch eine DSGVO-Auskunft beantworten.
- **Dateiname ohne persönliche Daten:** `pubpot-anmeldungen-JJJJ-MM-TT.csv`. Ins Log kommt nur die Anzahl der Zeilen.
- **Ohne Bibliothek:** Ein Paket wie CsvHelper wäre für 27 Spalten zu viel. Das Maskieren ist in einer kleinen, getesteten Methode (`SignupCsv.Cell`).
**Alternative:** Excel-Datei (`.xlsx`). Das bräuchte eine Bibliothek, ist schwerer zu prüfen, und CSV öffnet jedes Programm.

## E-030 · Hinweise auf neue Anmeldungen: Mail über die Outbox, Discord optional
**Entscheidungen:**
- **Auslöser** ist nur die **erste** Bestätigung einer Anmeldung, nicht die Bestätigung einer Änderung.
- **Mail über die Outbox** an `Notifications__Email`, gespeichert im **selben** `SaveChanges` wie die Bestätigung. Entweder klappt beides oder nichts, und eine Bestätigung ohne Hinweis gibt es nicht. Der Versand hat dieselben Wiederholungen wie jede andere Mail (E-021).
- **Keine persönlichen Daten in den Hinweisen:** nur Art (Entwickler/Creator), Sprache und der Link zur Detailseite. Name und Adresse sieht man nach dem Login. So liegen sie nicht zusätzlich in einem Postfach oder bei Discord (US-Anbieter).
- **Discord nur mit `Notifications__DiscordWebhookUrl`.** Die URL ist ein Geheimnis, denn wer sie kennt, kann in den Kanal schreiben. Beim Start wird geprüft, dass es eine `https://discord.com/api/webhooks/…`-Adresse ist. `allowed_mentions` ist leer, damit nie jemand angepingt wird.
- **Die Webhook-URL steht nie im Log:** `IHttpClientFactory` loggt standardmäßig jede aufgerufene URL. Für den Discord-Client ist das mit `RemoveAllLoggers()` abgeschaltet. Ein Test prüft das, und ohne die Zeile stünde die URL viermal im Log.
- **Discord-Warteschlange im Arbeitsspeicher** (höchstens 100, 3 Versuche nach 2 und 4 Sekunden). Nach einem Neustart sind offene Discord-Hinweise verloren. Das ist vertretbar, weil die Mail der verlässliche Weg ist.
- **Ohne `Notifications__Email`** gibt es keine Hinweis-Mail, dafür eine Warnung beim Start. Die App startet trotzdem: Lokal braucht man keine Hinweise.
**Alternative:** Discord ebenfalls über eine Tabelle in der Datenbank (verlässlich auch über Neustarts). Das wäre eine weitere Migration für einen optionalen Kanal, der laut E-014 standardmäßig aus ist.

## E-031 · Aufbewahrungsfrist umgesetzt: Spalten, Job, Link „Ich möchte dabei bleiben“
Umsetzung von E-023 (F-013, F-015).
**Entscheidungen:**
- **Drei neue Spalten** (Migration `Retention`): `last_activity_at`, `retention_warning_sent_at` und `retention_token_hash`. Bestehende bestätigte Anmeldungen bekommen als letzte Aktivität den späteren Zeitpunkt von Bestätigung und Admin-Änderung (`GREATEST`, in der Migration von Hand ergänzt und getestet).
- **Was als Aktivität zählt** (`Signup.RecordActivity`): die **erste** Bestätigung, ein Klick auf „Ich möchte dabei bleiben“ und jede Änderung im Admin-Bereich (F-015). **Nicht** dazu gehören ein erneut abgeschicktes Formular und auch dessen bestätigte Änderung (F-013). Eine Aktivität setzt eine laufende Warnung zurück, dann wird auch nicht gelöscht.
- **Job im vorhandenen Aufräum-Dienst** (stündlich): zuerst löschen (Warnmail mindestens 30 Tage alt), dann warnen (12 Monate ohne Aktivität, die ältesten zuerst, höchstens 200 pro Durchlauf). Gelöscht wird über denselben Baustein wie im Admin-Bereich (`SignupDeletion`), also inklusive der Mails an die Adresse.
- **Link wie beim Double-Opt-in:** zufälliges Token, in der Datenbank nur der SHA-256-Hash, und die Seite `/{sprache}/signup/keep` bestätigt erst per Button (POST). Mail-Scanner öffnen Links vorab und würden sonst die Löschung verhindern, ohne dass die Person etwas getan hat. Der Link gilt nur einmal.
- **Mails in der Sprache der Anmeldung**, als Text wie alle Mails (E-021), mit dem Löschdatum in deutscher Zeit. Die Texte werden erst innerhalb von `InCulture` gelesen, sonst kämen sie im Hintergrund-Job in der Sprache des Servers.
- **`Site:BaseUrl` auch lokal gesetzt** (`appsettings.Development.json`, `http://localhost:5080`): Der Job läuft ohne Anfrage im Hintergrund und kann den Link sonst nicht bauen. In Tests steht `http://localhost`.
- **Datenschutzerklärung** beschreibt die Frist jetzt (DE/EN). Die Aufbewahrung in Backups ergänze ich in Phase 7 (TODO, anwaltlich prüfen lassen).
**Alternative:** Ein eigener Hintergrunddienst nur für die Frist. Der vorhandene Aufräum-Dienst läuft ohnehin stündlich, ein zweiter Timer bringt nichts.

## E-032 · Rahmen für Phase 5: Worker per Profil, lokal HTTPS mit Caddys eigenem Zertifikat
**Entscheidungen (F-016, F-017):**
- **Worker nur mit Compose-Profil `worker`.** `docker compose up` startet ihn nicht, `docker compose --profile worker up` schon. Auf dem VPS schaltet `COMPOSE_PROFILES=worker` in der `.env` ihn dauerhaft ein.
- **Lokal HTTPS unter `https://localhost`.** Caddy stellt das Zertifikat mit seiner eigenen Zertifizierungsstelle aus. Die Warnung im Browser wird vorerst weggeklickt, die Anleitung zum Vertrauen steht trotzdem in der README.
**Warum:** Die Studie (F-001) läuft noch mit denselben Twitch-Zugangsdaten. Zwei Worker teilen sich das Limit pro Client-ID und könnten die Studie stören. Mit HTTPS verhalten sich Secure-Cookies, das `__Host-`-Admin-Cookie und HSTS lokal genauso wie auf dem Server. Mit reinem HTTP ließe sich genau das nicht testen.
**Folge:** Die Abnahme in 5.8 prüft beim Worker Image, Schema-Skript und Healthcheck, aber keine echte Runde gegen Twitch.

## E-033 · Forwarded Headers nur vom vertrauten Proxy-Netz
**Entscheidung:** Die App übernimmt `X-Forwarded-For` und `X-Forwarded-Proto` nur von Absendern aus `Proxy__KnownNetworks` (CIDR, kommagetrennt). In Compose ist das das feste Netz von Caddy (Schritt 5.6). `X-Forwarded-Host` wird nicht übernommen. Es zählt nur ein Proxy (`ForwardLimit = 1`). Die Middleware läuft als Erstes, damit HSTS, Cookies und Rate-Limiting schon die echten Werte sehen.
**Warum:** Ohne diese Header sieht die App hinter Caddy nur Caddys IP, und alle Besucher teilen sich ein Rate-Limit. Außerdem hält sie jede Verbindung für HTTP, dann gibt es weder HSTS noch Secure-Cookies (E-018, E-022). Wer die Header aber von jedem annimmt, lässt Angreifer ihre IP frei wählen und das Rate-Limiting umgehen.
**Falle:** Sind in ASP.NET **keine** vertrauten Proxys eingetragen, übernimmt die Middleware die Header von **jedem** Absender. Ohne `Proxy__KnownNetworks` (etwa bei `dotnet run`) ist die Middleware deshalb gar nicht eingeschaltet. Ein Test prüft das. Ein ungültiger Eintrag bricht den Start ab.
**Docker-Detail:** Bei Dual-Stack meldet Kestrel IPv4-Absender oft als `::ffff:172.30.0.2`. Die Middleware erkennt solche Adressen, ein Test deckt es ab.
**Host-Header:** Links in Mails kommen aus `Site:BaseUrl` (E-021). Deshalb braucht die App den ursprünglichen Host nicht, und ein gefälschter Host kann nichts anrichten.

## E-034 · Web-Image „chiseled“ mit eingebautem Healthcheck
**Entscheidungen:**
- **Zwei Stufen:** Gebaut wird mit `sdk:11.0` (E-007), ins fertige Image kommt nur das Ergebnis von `dotnet publish`. Das SDK, der Quellcode und die NuGet-Pakete bleiben in der Build-Stufe.
- **Laufzeit `aspnet:10.0-noble-chiseled-extra`:** Ubuntu ohne Shell, ohne Paketmanager und ohne root-Benutzer (läuft als `app`, UID 1654). „extra“ enthält ICU und Zeitzonen-Daten, die wir für Deutsch/Englisch und `Europe/Berlin` brauchen. Ohne „extra“ liefe .NET im Invariant-Modus, dann wären Datumsformate und Sortierung falsch.
- **Healthcheck als eigener Befehl** `dotnet PubPot.Web.dll healthcheck`: fragt `/health` im Container ab, Exit-Code 0 oder 1. Im Image gibt es kein `curl`, und eins nachzuinstallieren hieße, die Schlankheit wieder aufzugeben.
- **Restore als eigene Schicht:** Erst die `.csproj` und die zentralen Props kopieren und `restore` ausführen, dann den Code. Ändert sich nur Code, kommt das Restore aus dem Docker-Cache.
- **`GssEncryptionMode=Disable`** im Connection-String (wie beim Worker). Sonst sucht Npgsql `libgssapi_krb5` und schreibt eine verwirrende Fehlermeldung ins Log.
**Warum chiseled:** Was nicht im Image ist, kann ein Angreifer nicht benutzen. Ohne Shell kann eine Lücke in der App nicht einfach `sh` starten. Außerdem meldet ein Image-Scanner weniger Pakete mit bekannten Lücken. Der Preis: `docker exec … sh` geht nicht. Zum Nachsehen nimmt man `docker logs` oder startet einen Debug-Container daneben.
**Größe:** 261 MB entpackt.

## E-035 · Migrations-Bundle als eigenes Image, nur mit Connection-String
**Entscheidungen:**
- **Stufe `migrate` im selben Dockerfile** wie die Web-App. Das Bundle (`efbundle`) ist eine einzelne Datei mit allen Migrationen. Das Image `pubpot-migrate` läuft als einmaliger Container vor der App und endet mit Exit-Code 0 oder 1. Die App migriert nie selbst.
- **`AppDbContextFactory`** (`IDesignTimeDbContextFactory`): `dotnet ef` und das Bundle erzeugen den DbContext darüber und brauchen nur `ConnectionStrings__Default` (lokal aus den User Secrets). Die Einstellungen (snake_case, ohne GSSAPI) stehen in `AppDbContext.Configure` und gelten für App und Werkzeuge gleich.
- **Connection-String als Umgebungsvariable**, nicht als `--connection`-Argument. Argumente stehen in `docker inspect` und in der Prozessliste.
- **.NET-10-Laufzeit in der Build-Stufe:** `dotnet ef` lädt beim Erzeugen die App, und die läuft auf .NET 10. Das SDK-11-Image bringt nur die Laufzeit 11 mit. Die 10er kommt per `COPY --from` aus dem offiziellen Laufzeit-Image, und zwar nur in die Stufe, die das Bundle baut.
**Warum nicht beim Start der App migrieren:** Bei mehreren Instanzen würden alle gleichzeitig migrieren, und eine fehlgeschlagene Migration ließe eine halb gestartete App zurück. Als eigener Schritt ist die Reihenfolge klar: Migration erfolgreich → App startet. Beim Deploy (Phase 8) kann das Skript außerdem abbrechen, bevor die alte Version gestoppt wird.
**Warum die Factory:** Ohne sie startet EF die ganze App bis kurz vor den Webserver. Dann bräuchte schon die Migration SMTP, `Site:BaseUrl` und den Admin-Hash.
**Getestet:** Gegen eine leere Datenbank (5 Migrationen, Exit 0), noch einmal (nichts zu tun, Exit 0), mit falschem Passwort (Exit 1, ohne das Passwort im Log), gegen die Entwicklungsdatenbank (nichts zu tun). Es läuft auch mit schreibgeschütztem Dateisystem.

## E-036 · Worker: Schema als SQL-Skripte, Image chiseled, eigene Tests
Umsetzung von E-011 für den Worker.
**Entscheidungen:**
- **Versionierte SQL-Skripte** in `deploy/db/twitch/` (`001_schema.sql`, später `002_…`). Der Runner `migrate.sh` läuft als einmaliger Container im Postgres-Image, das `psql` schon mitbringt. Jedes Skript läuft genau einmal und **zusammen mit seinem Eintrag in `schema_migrations` in einer Transaktion**. Ein Fehler rollt alles zurück und beendet den Runner mit Fehlercode, dann startet der Worker nicht.
- **`001_schema.sql` mit `IF NOT EXISTS`:** Datenbanken, in denen der alte Worker die Tabellen schon selbst angelegt hat (etwa die der Studie, falls wir sie später übernehmen), laufen ohne Fehler durch, die Daten bleiben.
- **Der Worker legt nichts mehr an.** Beim Start prüft er nur, ob `snapshots` und `stream_samples` da sind. Fehlen sie, versucht er es 30-mal im Abstand von 2 Sekunden und bricht dann mit klarer Meldung ab.
- **Image `runtime:10.0-noble-chiseled`** ohne „extra“: Der Worker braucht weder Übersetzungen noch Zeitzonen (alles UTC). 146 MB statt 261 MB.
- **Healthcheck als Befehl** `dotnet TwitchWorker.dll healthcheck`: gesund, solange die Heartbeat-Datei höchstens 15 Minuten alt ist. Vorher hat das `find` in der Shell geprüft, im neuen Image gibt es keine Shell.
- **Eigenes Testprojekt** `tests/TwitchWorker.Tests`: Healthcheck, und der Runner läuft in Testcontainers im echten Postgres-Image (zweimal hintereinander, auf alten Tabellen, mit kaputtem Skript).
**Warum kein Werkzeug wie Flyway oder DbUp:** Der Worker hat zwei Tabellen. Ein eigenes Werkzeug wäre ein weiteres Image oder Paket, das gepflegt werden muss. 30 Zeilen Shell mit Tests reichen hier.
**Vorgemerkt für Phase 7:** Auch eine unvollständige Runde (Twitch nicht erreichbar) schreibt den Heartbeat. Der Healthcheck meldet dann „gesund“, obwohl keine Daten kommen. Für die Alarme sollte zusätzlich zählen, wie viele Runden vollständig waren.

## E-037 · Compose für die Anwendung: Reihenfolge, wenige Variablen pro Container, Härtung
**Entscheidungen:**
- **Startreihenfolge über `depends_on` mit Bedingungen:** `db` gesund → `migrate` mit Exit-Code 0 beendet → `web`. Genauso `db` → `migrate-twitch` → `worker`. Schlägt eine Migration fehl, startet die Anwendung gar nicht erst.
- **Jeder Container bekommt nur seine Variablen** (`environment:` mit `${…}`, kein `env_file:`). Die `.env` dient Compose nur zum Einsetzen. Die Web-App sieht also nie das Twitch-Secret, der Worker nie das SMTP-Passwort.
- **Variablennamen wie in der App** (`Smtp__Host`, `Admin__PasswordHash`), nur Infrastruktur in Großbuchstaben (`POSTGRES_PASSWORD`, `IMAGE_TAG`). So gibt es für jede Einstellung genau einen Namen.
- **Pflicht nur für die DB-Passwörter** (`:?` in Compose). Für alles andere setzt Compose leere oder sinnvolle Standardwerte, und die App prüft beim Start selbst (fail fast, mit klarer Meldung). Sonst würde Compose schon `docker compose up -d db` verweigern, solange ein App-Wert fehlt.
- **Lokale Werte nur in `compose.override.yaml`:** Mailpit als SMTP, `team@localhost.test` für die Hinweise, `build:` statt Image aus der Registry. Auf dem Server gibt es diese Datei nicht.
- **Härtung** für `web`, `worker` und die Migrationen: `read_only`, `/tmp` als tmpfs, `no-new-privileges`, `cap_drop: ALL`. Die Datenbank bleibt ohne, weil das Postgres-Image beim Start Rechte wechselt und in sein Volume schreibt.
- **Images** heißen schon wie in der Registry (`ghcr.io/tidragounity/pubpot-web` usw.) mit `IMAGE_TAG` (lokal `local`).
**Grenze: eine Web-Instanz pro Datenbank.** Der Mail-Ausgang sperrt keine Zeilen, und die Login-Sperre zählt im Arbeitsspeicher (E-026). Zwei Instanzen würden Mails doppelt verschicken. Für diese Seite reicht eine Instanz. Lokal heißt das: entweder `dotnet run` oder der Web-Container, nicht beides. Für mehrere Instanzen bräuchte der Ausgang `FOR UPDATE SKIP LOCKED`.

## E-038 · Caddy als einziger Eingang, getrennte Netze
**Entscheidungen:**
- **Caddy 2.11.9** vor der App. Die Domain kommt aus `SITE_DOMAIN`. Lokal (`localhost`) stellt Caddy das Zertifikat mit seiner eigenen Zertifizierungsstelle aus (F-017), auf dem Server holt er es automatisch bei Let's Encrypt. HTTP leitet er mit 308 auf HTTPS um, HTTP/3 läuft über 443/udp.
- **Zwei Netze:** `edge` (Caddy und web, festes Subnetz `172.30.0.0/24`) und `default` (alle anderen). Caddy kommt nicht an die Datenbank. Nur Caddy hat Ports nach außen, die App selbst nicht mehr.
- **Vertrauen nur für `edge`:** `Proxy__KnownNetworks=172.30.0.0/24` bei web (E-033). Caddy überschreibt mitgeschickte `X-Forwarded-*`-Header, und die App nimmt nur den letzten Eintrag. Ein gefälschter Header kommt also nicht durch.
- **Ports über `BIND_ADDRESS`**, Standard `127.0.0.1`. Lokal ist die Seite nur auf deinem Rechner erreichbar, auf dem Server kommt `0.0.0.0` in die `.env`. Eine Variable reicht, weil Compose `ports:` aus mehreren Dateien zusammenfügt statt ersetzt.
- **Kein Access-Log** (IP-Adressen sind personenbezogen), **`Server` und `Via` entfernt**, **`admin off`** (keine Verwaltungs-API im Container).
- **Kein `encode`:** Die statischen Dateien sind schon komprimiert (`MapStaticAssets`). HTML mit Antiforgery-Token komprimieren wir über HTTPS bewusst nicht (BREACH-Angriff). Lighthouse hatte auch ohne Kompression 100.
- **Gehärtet wie die eigenen Container:** schreibgeschützt, `cap_drop: ALL`, `no-new-privileges`. Caddy läuft im offiziellen Image zwar als root, darf aber ohne Sonderrechte nichts außer seinen eigenen Dateien schreiben. Die Ports 80 und 443 gehen trotzdem, weil Docker in Containern das Binden niedriger Ports erlaubt.
- **Healthcheck** über einen internen Port 2020 (`/health`), nicht veröffentlicht.
**Gut zu wissen:** Für `localhost` setzt ASP.NET absichtlich **kein HSTS**. Sonst würde der Browser `localhost` ein Jahr lang nur noch per HTTPS aufrufen, und `dotnet run` unter `http://localhost:5080` ginge nicht mehr. Dass HSTS hinter Caddy mit echter Domain kommt, prüfen die Tests aus 5.1.

## E-039 · Statusseiten ohne Antiforgery-Prüfung, Subnetz von „edge“ einstellbar
Zwei Funde aus der Abnahme 5.8.
- **Statusseiten (`/status/{code}`, `/error`) ignorieren das Antiforgery-Token.** Bei einem POST ruft ASP.NET die Statusseite ebenfalls per POST auf (Re-Execute). Ohne gültiges Token wurde daraus ein leeres 400: Aus „429 Bitte warte einen Moment“ oder „500“ wurde für Bots ohne Token und für Menschen mit abgelaufenem Formular eine leere Seite mit falschem Code. Die Statusseiten ändern nichts, also braucht es dort keine Prüfung. Ein Test deckt es ab.
- **`EDGE_SUBNET`** (Standard `172.30.0.0/24`) legt das Subnetz von „edge“ fest, und `Proxy__KnownNetworks` folgt automatisch. Docker vergibt jedes Subnetz pro Rechner nur einmal. Ein zweites Compose-Projekt (die Abnahme, später Staging neben Production) bräuchte sonst ein anderes.

## E-040 · Rahmen für Phase 6: öffentliche Images, ein PR pro Schritt
**Entscheidungen (F-018, F-019):**
- **Images in GHCR öffentlich.** Der Server zieht sie ohne Token. In den Images steckt nur, was ohnehin im öffentlichen Repo liegt. Angelegt von der CI des öffentlichen Repos, sind sie automatisch öffentlich (siehe E-043).
- **Ein Branch und ein Pull Request pro Roadmap-Schritt**, ab 6.1. Branch-Name `x.y-kurzname`, z. B. `6.1-ci`. Ist die CI grün, merge ich per „Squash and merge“ mit dem Titel `x.y: …`. Auf `main` bleibt so ein Commit pro Schritt wie bisher. ROADMAP, JOURNAL und START-SESSION ändern sich im selben PR.
- **6.1 gleich als PR:** Die neue CI prüft damit schon ihren eigenen Pull Request. Ab 6.7 erzwingen Regeln diesen Ablauf.
**Warum:** Erst durch Pull Requests hat die CI das letzte Wort. Ungeprüfter Code kommt nicht auf `main`, und jeder Schritt lässt sich auf GitHub mit Diff und CI-Ergebnis nachvollziehen.

## E-041 · CI-Workflow: dieselben Prüfungen wie lokal, festgenagelte Actions
**Entscheidungen:**
- **Die CI ruft `./scripts/check.sh` auf**, statt die Schritte im Workflow zu wiederholen. Damit gibt es nur eine Stelle, an der steht, was „grün“ heißt. In GitHub Actions gliedert das Skript seine Abschnitte als einklappbare Gruppen (`::group::`).
- **Fremde Actions auf Commit-SHA** (`actions/checkout@3d3c42e…  # v7.0.1`). Ein Tag wie `v7` kann der Autor oder ein Angreifer mit Zugriff jederzeit auf anderen Code umbiegen, ein SHA nicht. Der Kommentar zeigt die Version, und Dependabot (6.5) aktualisiert beides.
- **Minimale Rechte:** `permissions: contents: read` für den ganzen Workflow. `persist-credentials: false` beim Checkout, damit das Token nicht in `.git/config` liegen bleibt.
- **.NET:** SDK 11 aus `global.json` und zusätzlich `10.0.x`, weil die Tests auf der .NET-10-Laufzeit laufen (E-007).
- **NuGet-Cache** über `actions/cache` mit einem Schlüssel aus `Directory.Packages.props` und den `.csproj`-Dateien. Den eingebauten Cache von `setup-dotnet` nutzen wir nicht, weil er Lock-Dateien verlangt.
- **Abbruch alter Läufe** nur bei Pull Requests. Auf `main` läuft jeder Lauf zu Ende, weil er später Images baut (6.3).
- **Runner `ubuntu-24.04`** statt `ubuntu-latest`: Ein Wechsel der Ubuntu-Version kommt dann bewusst per Änderung, nicht unbemerkt.
**Abweichung vom Plan:** Keine Testergebnisse als Artefakt. Der Test-Runner (Microsoft Testing Platform mit xUnit v3) schreibt TRX nur mit einem Zusatzpaket, und das Log des Laufs zeigt fehlgeschlagene Tests mit Meldung und Stacktrace ohnehin.

## E-042 · Smoke-Test des Docker-Stacks als Skript, in der CI und lokal
**Entscheidungen:**
- **`scripts/smoke-test.sh`** startet den Stack nur aus `deploy/compose.yaml`, also ohne `compose.override.yaml`, ohne Build und mit fertigen Images (`IMAGE_TAG`), so wie auf dem Server. Dann prüft er: migrate endet mit 0, `migrate-twitch` läuft durch, `/health/ready` und `/de` über Caddy, HTTP → 308, kein `Server`-Header. Bei einem Fehler gibt er die Logs aller Container aus. Am Ende räumt er immer auf (`down -v`).
- **Eigenes Compose-Projekt** (`pubpot-smoke`), Wegwerf-Passwörter aus `/dev/urandom`, eigenes Subnetz (`EDGE_SUBNET=172.31.250.0/24`). Lokal stört er deine Daten nicht. Er braucht nur kurz die Ports 80 und 443.
- **In der CI:** Job „Images und Smoke-Test“ parallel zu „Build und Tests“. Buildx baut die drei Images mit dem Commit-SHA als Tag und lädt sie in das Docker des Runners. Der Build-Cache liegt im Cache von GitHub Actions (`type=gha`, je Image ein eigener Bereich). Die Image-Größen stehen in der Zusammenfassung des Laufs.
- **SMTP im Smoke-Test** zeigt auf `smtp.invalid`. Die App braucht einen Wert, um zu starten, verschickt im Test aber keine Mail.
**Warum:** Die Tests aus 6.1 prüfen den Code, aber nicht die Dockerfiles, die Compose-Datei, das Caddyfile und das Zusammenspiel. Genau dort sind in Phase 5 die meisten Fehler aufgetreten (Laufzeit im SDK-Image, `Via`-Header, Subnetz).

## E-043 · Images nach GHCR: nur von `main`, nur nach grüner CI, mit SHA-Tag
**Entscheidungen:**
- **Job `publish`** läuft nur bei einem Push auf `main` (also nach einem Merge) und nur, wenn „Build und Tests“ und „Images und Smoke-Test“ grün sind (`needs`). In Pull Requests wird er übersprungen. Ein PR kann also nie ein Image veröffentlichen.
- **Tags:** der volle Commit-SHA (unveränderlich, damit deployt Phase 8 genau den geprüften Stand) und `main` (zeigt immer auf den neuesten Stand, praktisch zum Ausprobieren, nie für den Deploy).
- **Anmeldung mit dem automatischen `GITHUB_TOKEN`**, kein eigenes Secret. `packages: write` gibt es nur in diesem einen Job.
- **Gleicher Build wie im Smoke-Test:** Der Job baut aus demselben Cache. Alle Schichten sind dort schon vorhanden, es entsteht also derselbe Inhalt, ohne die Images zwischen Jobs als Datei herumzureichen.
- **SBOM und Provenance** hängen als Attestierungen am Image. Die SBOM listet alle enthaltenen Pakete. Die Provenance sagt, aus welchem Commit und mit welchem Workflow das Image gebaut wurde. Beides wertet später auch Trivy aus.
- **OCI-Labels** über `docker/metadata-action`. `org.opencontainers.image.source` verknüpft das Package mit dem Repo.
- **Werte aus `${{ }}` nur über `env:` in Skripte** (Schutz vor Script Injection), auch wenn sie hier harmlos sind. So bleibt es eine feste Regel.
**Nach dem ersten Push:** Entgegen der Erwartung waren die Packages sofort öffentlich. GitHub übernimmt die Sichtbarkeit des öffentlichen Repos, wenn die CI des Repos das Package anlegt. Anonym geprüft: alle drei per `docker pull` ohne Anmeldung abrufbar. Ein Klick ist also nicht nötig (F-018 erledigt).

## E-044 · Image-Scan mit Trivy, wöchentlicher Lauf
**Entscheidungen:**
- **Trivy im Job „Images und Smoke-Test“**, nach dem Smoke-Test, für alle drei Images. Der Bericht (hohe und kritische Lücken, für die es ein Update gibt) steht in der Zusammenfassung des Laufs. **Rot nur bei kritischen Lücken mit verfügbarem Update.** Lücken ohne Update kann niemand beheben. Ein Alarm dafür würde nur dazu erziehen, rote Läufe zu ignorieren.
- **Installation über `aquasecurity/setup-trivy` v0.3.1 und Trivy v0.76.2**, beides unveränderliche Releases, auf SHA bzw. Version festgenagelt. Hintergrund: Im März 2026 wurden 76 von 77 Tags der `trivy-action` auf Schadcode umgebogen, der Secrets aus CI-Läufen stahl (CVE-2026-33634). Genau dagegen helfen festgenagelte SHAs. Ein Tag wie `@v0.35` hätte damals den Schadcode geladen.
- **Wöchentlicher Lauf** (montags, `schedule`) und Start von Hand (`workflow_dispatch`): Neue Lücken werden bekannt, auch wenn sich am Code nichts ändert. Ein geplanter Lauf veröffentlicht keine Images, `publish` reagiert nur auf Pushes.
**Ergebnis beim Einführen:** alle drei Images 0 hohe und kritische Lücken. Trivy erkennt Ubuntu 24.04 auch in den chiseled-Images und prüft die .NET-Pakete über die `deps.json`.
**Grenze:** Das `efbundle` im Migrations-Image ist eine Single-File-Anwendung. Deren eingebettete Pakete sieht Trivy nicht. Sie sind dieselben wie in der Web-App, und die wird gescannt.

## E-045 · Dependabot: wöchentlich, gebündelt, ohne neue Hauptversionen von .NET und Postgres
**Entscheidungen:**
- **Fünf Bereiche:** NuGet, `global.json` (`dotnet-sdk`), die Dockerfiles, die Compose-Dateien und GitHub Actions. Wöchentlich montags um 06:00 (Berlin), Commit-Präfix `deps`.
- **Gebündelt:** .NET-, EF-Core- und Npgsql-Pakete in einem PR, Testpakete in einem, die .NET-Images in einem, alle Actions in einem. Sie hängen zusammen und sollen zusammen getestet werden. Außerdem bleibt die Zahl der PRs überschaubar.
- **Keine neuen Hauptversionen** für .NET-Pakete, `dotnet-ef`, das SDK und die .NET-Images (E-007) sowie für Postgres. Ein Sprung von Postgres 16 auf 17 braucht eine Daten-Migration (`pg_upgrade` oder Dump und Restore) und passiert deshalb nur bewusst.
- **Actions:** Dependabot aktualisiert die festgenagelten Commit-SHAs mitsamt Versions-Kommentar (E-041).
- **Dependabot-Warnungen und Sicherheitsupdates eingeschaltet** (per API). Bei einer bekannten Lücke in einem verwendeten Paket öffnet Dependabot sofort einen PR, nicht erst am Montag.
**Ablauf:** Dependabot-PRs laufen durch dieselbe CI. Gemergt wird nur, wenn sie grün ist. Bis die Regeln aus 6.7 aktiv sind, entscheide ich das von Fall zu Fall.

## E-046 · CodeQL für C#, Workflows und JavaScript
**Entscheidungen:**
- **Eigener Workflow `codeql.yml`** („Advanced setup“) statt GitHubs „Default setup“: Er steht versioniert im Repo, nutzt dieselben festgenagelten Actions und dieselbe .NET-Einrichtung wie die CI.
- **Drei Sprachen:** C# mit echtem Build (`build-mode: manual`, genauer als die Analyse ohne Build), GitHub Actions (findet z. B. Script Injection über `${{ }}` oder zu weite Rechte in den Workflows) und JavaScript (die Skripte in `wwwroot/js`).
- **Regelsatz `security-extended`:** mehr Sicherheitsregeln als der Standard, dafür gelegentlich ein Fehlalarm. Einen solchen schließt man in GitHub mit Begründung („won't fix“ oder „false positive“), dann bleibt er dokumentiert.
- **Läufe:** bei Pull Requests, auf `main` und mittwochs (neue Regeln von GitHub).
- **Rechte:** `security-events: write` nur im Analyse-Job.
**Warum zusätzlich zu den Tests:** Tests prüfen, ob das gewünschte Verhalten da ist. CodeQL sucht nach Mustern, die zu Lücken führen (SQL-Injection, offene Weiterleitungen, unsichere Deserialisierung, Log-Injection), auch an Stellen, an die beim Testen niemand gedacht hat.

## E-047 · Regeln für `main`: nur per Pull Request, nur mit grüner CI
**Entscheidungen (Ruleset „main schützen“, Quelle `.github/rulesets/main.json`):**
- **Nur per Pull Request**, nur „Squash and merge“, lineare Historie. Kein Force-Push, kein Löschen von `main`.
- **Pflicht-Prüfungen:** „Build und Tests“, „Images und Smoke-Test“ und CodeQL für C#, Actions und JavaScript. Sie müssen von GitHub Actions kommen (`integration_id` 15368), damit niemand sie über die Status-API fälschen kann. Der Branch muss auf dem neuesten Stand von `main` sein (`strict`): Geprüft wird also genau das, was nach dem Merge auf `main` liegt.
- **Code Scanning als Sperre:** Neue CodeQL-Funde mit Schweregrad „hoch“ oder „kritisch“ (bzw. Fehler) verhindern den Merge.
- **Keine Freigabe durch eine zweite Person** (`required_approving_review_count: 0`). Du arbeitest allein und kannst deine eigenen PRs nicht freigeben. Die CI übernimmt diese Rolle.
- **Keine Ausnahmen** (`bypass_actors` leer), auch nicht für Admins. Wer die Regeln umgehen will, muss sie sichtbar abschalten.
- **Repo-Einstellungen:** nur Squash-Merge (Titel = PR-Titel), Branches nach dem Merge automatisch löschen.
- **Die Regeln liegen als JSON im Repo** und werden per `gh api -X POST repos/TidragoUnity/pubpot/rulesets --input .github/rulesets/main.json` angelegt (bzw. per `PUT …/rulesets/<id>` geändert). So ist nachvollziehbar, was gilt und seit wann.
**Folge:** Auch Doku-Änderungen und Dependabot-Updates gehen über PRs. Für Updates von Dependabot muss der Branch oft erst auf den neuesten Stand gebracht werden. Dependabot macht das selbst (Rebase), sobald `main` sich ändert.

## E-048 · Abnahme Phase 6
- **Direkter Push auf `main`:** abgelehnt („push declined due to repository rule violations“).
- **PR mit absichtlichem Formatfehler** (PR #9): „Build und Tests“ rot (`dotnet format` meldet WHITESPACE), Merge-Status `BLOCKED`, `gh pr merge` abgewiesen. Ausnahmen gibt es keine (`bypass_actors` leer).
- **Erster Dependabot-PR** (#7, MailKit 4.18.2 → 5.0.0): Die CI hat ihn gestoppt. MailKit 5 hat die `Send`-Methoden in Erweiterungsmethoden verschoben, der Build schlug fehl. Genau dafür ist die CI da: Ohne sie wäre das erst beim nächsten lokalen Build aufgefallen oder, schlimmer, mit einem ungetesteten Versand. Folge-PR: Anpassung plus ein neuer Test, der echt über SMTP an Mailpit schickt. Bisher prüfte kein Test den echten Versand.

## E-049 · Rahmen für Phase 7: Prometheus-Endpunkt per Vorschau-Paket, Blackbox-Exporter statt Uptime Kuma
**Entscheidungen (F-020, F-021):**
- **Metriken über `OpenTelemetry.Exporter.Prometheus.AspNetCore`** (Vorschau `1.21.0-beta.1`, übrige OpenTelemetry-Pakete stabil). Prometheus holt die Werte ab („Pull“) und erkennt einen Ausfall sofort (`up = 0`). Bricht ein Update die Schnittstelle, fällt es in der CI auf.
- **Blackbox-Exporter statt Uptime Kuma** („oder vergleichbar“ laut Auftrag): Erreichbarkeit der Website über Caddy, Worker über seine Metriken. Alles als Datei im Repo, getestet, ein Alarmweg über Alertmanager. Die Push-URL des Workers kommt trotzdem, für einen externen Dienst in Phase 8.
**Warum:** Konfiguration als Code lässt sich prüfen, versionieren und auf dem VPS identisch wiederherstellen. Klick-Konfiguration geht mit einem Volume verloren.

## E-089 · Spiel nachweisen von Hand und Verwaltung (13.4)
**Entscheidungen:**
- **Antrag auf derselben Seite wie Weg A** („Meine Spiele“), mit App-ID oder Link und einer Begründung (höchstens 1.000 Zeichen). Der Hinweis bei fehlender Support-Adresse und beim Tageslimit verweist darauf.
- **Nur mit bestätigter E-Mail-Adresse:** Sonst erreicht die Entscheidung niemanden.
- **Höchstens 5 offene Anträge pro Konto**, pro Spiel nur einer. Mehr braucht niemand, der ehrlich ist, und der Admin wird nicht überflutet.
- **Nur echte Spiele:** Steam wird beim Antrag gefragt (Name, Typ). Wie bei Weg A kommt das Spiel erst mit der Freigabe in den Katalog.
- **Hinweis an das Team wie bei Anmeldungen (E-030):** Mail und optional Discord, mit Spiel und App-ID (öffentlich), aber ohne Name, Adresse und Begründung. Die stehen nur im Admin-Bereich. Die Mail wird im selben `SaveChanges` wie der Antrag gespeichert.
- **Admin-Seite `/admin/developers`:** offene Anträge mit Begründung und Link zum Steam-Profil, alle Zuordnungen mit „Entziehen“, darunter die Konten. Ist Steam beim Annehmen nicht erreichbar, bleibt der Antrag offen.
- **Mail an den Entwickler bei jeder Entscheidung** (angenommen, abgelehnt, entzogen), in seiner Sprache, an die bestätigte Adresse. Bei „abgelehnt“ steht der Hinweis auf Weg A und einen neuen Antrag darin. Eine Begründung der Ablehnung schreibt der Admin bewusst nicht: Das spart Zeit, und Rückfragen gehen per Mail.
- **Begründungen sind personenbezogen:** 30 Tage nach der Entscheidung wird der Antrag gelöscht, offene bleiben. Sie stehen im Datei-Export des Entwicklers.
- **Der Zähler `pubpot.developer.game_claims`** bekommt `requested`, `approved`, `rejected` und `revoked`.

## E-088 · Spiel nachweisen über die Support-Adresse (13.3)
**Entscheidungen:**
- **Eine Abfrage bei Steam:** `appdetails?filters=basic,support_info` liefert Typ, Name und Support-Adresse (geprüft am 02.12. mit Stardew Valley). Nur eine gültige Adresse zählt, sonst heißt es „keine Support-Adresse“.
- **Das Spiel kommt erst mit dem richtigen Code in den Katalog:** Bis dahin speichert PubPot nur die Anfrage. So kann niemand mit einem Steam-Login beliebige Spiele in den Katalog laden.
- **Code mit 8 Ziffern**, 30 Minuten gültig, 5 Eingaben (die richtige mitgezählt). Gespeichert ist nur SHA-256 aus ID und Code. Verglichen wird in konstanter Zeit.
- **Erst einen Versuch verbrauchen, dann vergleichen:** Der Zähler steigt in der Datenbank nur, solange er unter dem Höchstwert liegt (eine Anweisung). Viele gleichzeitige Anfragen bringen deshalb nicht mehr als 5 Versuche. Ist der Code richtig, aber Steam beim Laden des Spiels nicht erreichbar, gibt es den Versuch zurück.
- **Limits gegen Mail-Fluten an fremde Postfächer:** höchstens 3 Codes pro Spiel in 24 Stunden über alle Konten und 10 pro Konto. Ein neuer Code ersetzt den offenen für dasselbe Spiel. Nachteil: Jemand könnte die 3 Codes eines Spiels für einen Tag aufbrauchen. Dann hilft Weg C (13.4).
- **Die Mail ist zweisprachig und nennt nur Spiel, App-ID und Code,** keinen Namen und kein Steam-Konto der anfragenden Person. Wer das Postfach liest, muss sie nicht kennen, um zu entscheiden, ob er den Code weitergibt.
- **Die Support-Adresse speichern wir nur gekürzt** (`s•••@stardewvalley.net`) für die Anzeige. Die volle Adresse steht nur in der Mail im Mail-Ausgang, die nach 7 Tagen gelöscht wird.
- **Codes werden nach 2 Tagen gelöscht** (im Aufräum-Dienst). Einen Tag lang zählen sie für die Limits.
- **Löscht der Admin ein Spiel aus dem Katalog, verschwindet auch die Zuordnung** (ON DELETE CASCADE). Der Entwickler weist es dann neu nach.
- **Eigener Zähler `pubpot.developer.game_claims`** nach Ergebnis (`sent`, `verified`, `wrong_code`, `locked`, `expired`, `no_support_email`, `not_found`, `limited`, `already_yours`, `steam_failed`).

## E-087 · Entwickler-Konto und Entwickler-Bereich (13.2)
**Entscheidungen:**
- **Eigene Tabelle `developer_accounts`, nicht die Anmeldungen (`signups`):** Anmeldungen sind Akquise-Kontakte mit Einwilligungstext und Status im Admin-Bereich. Ein Konto gehört zu einem Steam-Login und wird nur über die Steam-ID gefunden. Ein Steam-Konto hat höchstens ein Entwickler-Konto (eindeutiger Index).
- **Name sofort, E-Mail-Adresse erst nach Bestätigung:** Der Entwickler ist über Steam angemeldet, den Namen darf er also direkt ändern. Eine Adresse steht aber erst nach dem Klick auf den Link im Konto. Bis dahin wartet sie in `developer_email_confirmations`, und eine bisher bestätigte Adresse bleibt gültig. So landet nie eine fremde, unbestätigte Adresse als Ziel für Nachrichten im Konto.
- **Bestätigen ohne Login:** Der Link beweist, dass die Person das Postfach liest, und gehört zu genau einem Konto. Wie bei Anmeldungen bestätigt erst der Klick auf den Button (POST), nicht schon das Öffnen des Links.
- **Gleiche Schutzregeln wie bei Anmeldungen:** Token nur als SHA-256-Hash, 30 Tage gültig, nur der neueste Link gilt, Sperrfrist gegen Mail-Fluten, Mails nur als Text.
- **Aufbewahrung mit denselben Fristen wie E-023, aber ohne eigenen Link:**
  - Ohne bestätigte Adresse: gelöscht 30 Tage nach dem letzten Besuch.
  - 12 Monate ohne Besuch: Warnmail mit dem Link zum Entwickler-Bereich. Einmal mit Steam anmelden reicht, ein Token wie bei „Ich möchte dabei bleiben“ braucht es nicht.
  - 30 Tage nach der Warnmail ohne Besuch: gelöscht.
  - Ein Besuch wird höchstens einmal pro Stunde gespeichert, damit nicht jeder Seitenaufruf in die Datenbank schreibt.
- **Löschen nimmt die Mails mit:** Mails im Mail-Ausgang an die Adressen des Kontos werden mit gelöscht, außer eine Anmeldung oder ein anderes Konto nutzt dieselbe Adresse.
- **Keine Einwilligungs-Checkbox:** Das Konto ist eine Funktion, die der Entwickler selbst nutzt, keine Werbe-Einwilligung. Die Datenschutzerklärung beschreibt es (Platzhalter). TODO: Rechtsgrundlage anwaltlich prüfen lassen.
- **Admin-Liste nur zum Ansehen:** Ändern und Löschen macht der Entwickler selbst. Spiele zuordnen und entziehen kommt in 13.4.
- **Zwei neue Werte für `pubpot.cleanup.deleted`:** `unconfirmed_developers` und `inactive_developers`.

## E-086 · Steam-Login für Entwickler, die Technik (13.1)
**Entscheidungen:**
- **`AspNet.Security.OpenId.Steam` 10.0.0** (aspnet-contrib, Apache-2.0). Die Bibliothek prüft State und Korrelations-Cookie, fragt bei Steam nach, ob die Bestätigung echt ist (`check_authentication`), und vergleicht die Rücksprungadresse.
- **Fester Endpunkt statt Discovery:** `https://steamcommunity.com/openid/login` steht in der Konfiguration. So gibt es keine zusätzliche Abfrage bei Steam, und das Feld `op_endpoint` lässt sich genau vergleichen.
- **Eigene Prüfungen zusätzlich zur Bibliothek** (`DeveloperAuth.VerifiedSteamId`):
  - Die ID hat genau die Form `https://steamcommunity.com/openid/id/<17 Ziffern>`. Eine ID von einem anderen Server zählt nicht.
  - `identity` und `claimed_id` sind gleich, `op_endpoint` ist Steam.
  - Steam hat `op_endpoint`, `claimed_id`, `identity`, `return_to` und `response_nonce` signiert. Nur signierte Felder deckt die Nachfrage bei Steam ab.
  - Der Zeitstempel in `response_nonce` ist höchstens 5 Minuten alt. Eine mitgeschnittene Antwort lässt sich so nicht später einlösen. Die Bibliothek prüft das nicht.
- **Kein Steam-Web-API-Schlüssel, keine weiteren Angaben:** Ohne Schlüssel fragt die Bibliothek kein Profil ab. Nach E-Mail oder Namen fragen wir Steam gar nicht erst (Steam liefert sie ohnehin nicht).
- **Ins Cookie kommen nur Steam-ID und Login-Zeit.** Eigenes Cookie `__Host-pubpot-dev` mit denselben Regeln wie beim Creator-Login: SameSite=Lax (Rücksprung von Steam), 8 Stunden ohne Aktivität, höchstens 24 Stunden.
- **Schalter `SteamLogin:Enabled`, Standard aus:** Steam braucht kein Secret, also gibt es nur den Schalter. Ohne ihn gibt es weder Seite noch Rücksprung (404).
- **AngleSharp auf 1.11.0 gehoben:** Das Steam-Paket bringt 1.3.0 mit, darin steckt eine Sicherheitslücke (GHSA-pgww-w46g-26qg, behoben ab 1.5.0). Wir nutzen den HTML-Parser zwar nicht (keine Discovery), heben die Version aber trotzdem.
- **Eigener Zähler `pubpot.developer.logins`** nach Ergebnis, getrennt vom Twitch-Zähler. So ändert sich an bestehenden Reihen und Dashboards nichts.

**Geprüft am 02.12.:** Das echte Steam antwortet auf `check_authentication` im erwarteten Format (`is_valid:false` bei einer ausgedachten Signatur). Den echten Login mit einem Steam-Konto macht der Nutzer in der Abnahme (13.5).

## E-085 · Phasen 13 bis 15: Entwickler-Konto, Teilnahme, Key-Vault
**Wunsch des Nutzers (02.12.):** Entwickler sollen Steam-Keys hochladen, die PubPot an Creator vergibt (I-03). Dafür braucht es zuerst ein Entwickler-Konto und den echten Ablauf „Creator machen mit“. Alle drei Phasen kommen vor dem VPS (Phase 9).

**Entscheidungen des Nutzers:**
- Login für Entwickler mit Steam (F-042).
- Nachweis des Spiels über einen Code an die Support-Adresse aus dem Steam-Shop, sonst Freigabe von Hand (F-043).
- Der Vault verfolgt nur „vergeben“, nicht „eingelöst“ (F-044).
- Löscht ein Creator sein Konto, bleibt der Key als vergeben stehen, ohne Verbindung zum Creator, und der Entwickler bekommt eine Mail (F-045).
- Die Teilnahme der Creator ist eine eigene Phase (14).

**Technische Entscheidungen:**
- **OpenID 2.0 mit `AspNet.Security.OpenId.Steam`:** Steam bietet nur dieses Verfahren für „Mit Steam anmelden“. Das Paket prüft jede Bestätigung direkt bei Steam (`check_authentication`), eine gefälschte Rücksprung-URL reicht also nicht.
- **Kein Steam-Web-API-Schlüssel:** Für die Anmeldung braucht man keinen, nur für Profilnamen und -bilder. Den Namen trägt der Entwickler selbst ein. So gibt es kein weiteres Secret.
- **Der Steam-Login beweist nur, wer jemand ist, nicht welche Spiele er verwaltet.** Steam bietet dafür keine öffentliche Abfrage. Deshalb der eigene Nachweis pro Spiel.
- **Weg A nutzt `support_info.email` aus `appdetails`:** öffentlich, ohne Schlüssel, vom Entwickler selbst in Steamworks gepflegt. Nicht jedes Spiel hat eine Adresse, dafür gibt es Weg C.
- **Codes nur als Hash, mit Limits:** Weg A schickt Mails an fremde Postfächer. Ohne Limits könnte jemand PubPot benutzen, um Support-Adressen mit Mails zu überschwemmen.
- **Getrennte Cookies für Admin, Creator und Entwickler:** Ein Fehler in einem Bereich öffnet keinen anderen.

**Gelernt zu Steam-Keys (02.12., Steamworks-Dokumentation):** Keys sind kostenlos, bis 5.000 pro Spiel ohne Einzelprüfung, Keys vor dem Release (Presse, Influencer) bis etwa 2.500. Steam-Kunden dürfen kein schlechteres Angebot bekommen als Käufer von Keys. Bewertungen aus Key-Aktivierungen zählen seit 2016 nicht in die Wertung.

## E-084 · Abnahme Phase 12: Lasttest (12.4)
**Ergebnis mit Grenzen wie auf dem VPS** (Website 0,85, Datenbank 0,3, Caddy 0,35 CPU, E-082):

| Szenario | Last | 95 % unter | Fehler |
|---|---|---|---|
| `spitze --nutzer 250` (öffentlich) | bis 1.000 gleichzeitige Nutzer, rund 230 Anfragen/s | 118 ms | 0 |
| `admin` (5 Nutzer, 2 Minuten) | rund 1 Anfrage/s | 120 ms | 0 von 167 |

**Admin-Bereich im Einzelnen:**

| Seite | Median | 95 % unter |
|---|---|---|
| Anmeldungen | 3 ms | 7 ms |
| Katalog | 3 ms | 6 ms |
| Spieleseite mit Kurve, 30 Tagen und Rechner | 74 ms | 154 ms |
| Spieleseite in der Grundeinstellung | 73 ms | 122 ms |

**Gelesen:**
- Die Spieleseite kostet schon ohne Last rund 75 ms, die Grundeinstellung kaum weniger als die teuerste Variante. Die Zeit steckt also in dem, was beide laden (am ehesten die Twitch-Zuschauer pro Stunde), nicht in Kurve, Zeitraum oder Rechner.
- Der Höchstwert von 662 ms war die Anmeldung in `setup()`: Das Prüfen des Passworts ist absichtlich teuer. Keine Admin-Seite brauchte mehr als 223 ms.
- Der erste Engpass bei vielen öffentlichen Nutzern war Caddy (TLS), behoben durch die Aufteilung in E-082.

**Entscheidung: nichts optimieren.** Die App bleibt mit VPS-Grenzen überall unter 300 ms. Im Admin-Bereich arbeiten nur wenige Personen gleichzeitig. Wo genau die Grenze des Admin-Bereichs liegt, ist bewusst nicht ausgemessen. Wird die Spieleseite später zu langsam, wäre der erste Ansatz, die Twitch-Stundenwerte vorzuberechnen statt bei jedem Aufruf zu summieren.

**Später:** Auf dem VPS (Phase 9) läuft dasselbe Skript gegen Staging. Dann zeigt sich, ob die festen Anteile pro Container hier strenger waren als die geteilte CPU dort.

## E-083 · Szenario `admin` im Lasttest (12.3)
**Entscheidungen:**
- **Ein Login für alle virtuellen Nutzer:** `setup()` meldet sich einmal an, alle teilen sich danach das Sitzungs-Cookie. So bleibt es bei einem einzigen Login. Die Sperre nach Fehlversuchen und das Limit pro IP (E-026) werden nicht berührt.
- **Passwort nur aus der Umgebung oder verdeckt abgefragt:**
  - `LOADTEST_ADMIN_PASSWORD` geht über die Umgebung an den k6-Container, nie als Argument (sonst stünde es in der Prozessliste).
  - Fehlt es, fragt das Skript im Terminal verdeckt danach (`stty -echo`), damit es nicht in der Shell-Historie landet.
  - Es steht in keiner Datei, keinem Log und keinem Ergebnis (`--summary-export` enthält nur Messwerte).
- **Ohne Weiterleitungen:** Landet eine Anfrage auf der Login-Seite, ist die Sitzung weg. Das zählt als Fehler statt als „200 OK“.
- **Vorab-Prüfung in `setup()`:** Login-Seite erreichbar, Anmeldung erfolgreich (302 mit Cookie), Spiel im Katalog. Sonst bricht der Test mit einer klaren Meldung ab, ohne Last zu erzeugen.
- **Seiten pro Durchlauf:** Anmeldungen, Katalog, Spieleseite mit Kurve, 30 Tagen und Rechner (die teuerste Variante), Spieleseite in der Grundeinstellung. Dazwischen 2 bis 8 Sekunden Lesezeit.
- **Vorgabe 5 Nutzer, 2 Minuten halten:** Im Admin-Bereich arbeiten nur wenige Personen, aber jede Seite ist teuer. Spiel 730 als Vorgabe (`LOADTEST_GAME`), weil es lokal Test-Creator und eine Twitch-Kategorie hat.

**Geprüft ohne Passwort:** Syntax (`k6 inspect`), Abbruch ohne Passwort vor jedem Login, Token und Cookie der Login-Seite werden gefunden. Den ersten echten Lauf startet der Nutzer (12.4). Einen Fehlversuch mit falschem Passwort habe ich bewusst nicht ausprobiert: Er zählte bei der Sperre mit.

## E-082 · Lasttest mit Grenzen wie auf dem VPS (12.2)
**Entscheidungen:**
- **Eigene Compose-Datei `deploy/compose.loadtest.yaml`**, das Skript startet Website, Datenbank und Caddy damit neu (`up --no-deps --wait`). Danach startet es sie mit den normalen Dateien wieder ohne Grenzen, auch bei Fehlern und Strg+C (`trap … EXIT`).
- **Verworfen: `docker update`.** Damit lassen sich Grenzen im laufenden Betrieb setzen, ohne Neustart. Lösen lassen sie sich so aber nicht: `0` heißt dort „unverändert“, `-1` lehnt Docker ab (ausprobiert an Caddy, danach Caddy über Compose neu aufgesetzt).
- **Kein Auslagern** (`memswap_limit` = `mem_limit`): Wird der Speicher knapp, sieht man einen Neustart (OOM) statt schleichend langsamer Antworten.
- **Aufteilung nach Messung:** zusammen 1,5 CPU und gut 2 GB, der Rest der 2 vCPU und 4 GB des CX23 bleibt Puffer für Monitoring, Backups und System.

| Container | CPU | RAM | Spitze gemessen (1.000 Nutzer) |
|---|---|---|---|
| Website | 0,85 | 1 GB | 60 bis 89 % eines Kerns |
| Datenbank | 0,3 | 1 GB | 4 % (öffentliche Seiten lesen nichts aus der Datenbank) |
| Caddy | 0,35 | 256 MB | bis 34 % (TLS-Verbindungen der neuen Nutzer) |

**Gefunden:** Mit dem ersten Entwurf (Caddy 0,15 CPU) riss die Spitze den Grenzwert deutlich: 95 % der Antworten erst nach 2,8 s, CSS und Schriften sogar 3,4 s. Caddy lag genau an seiner Grenze. Mit 0,5 CPU für Caddy waren es 142 ms, mit der neuen Aufteilung 118 ms.

**Wichtig beim Lesen der Ergebnisse:** Auf dem VPS teilen sich alle Container die CPU. Feste Anteile pro Container sind strenger, weil ein Container nicht ungenutzte CPU eines anderen nehmen kann. Die Werte mit Grenzen sind also eher vorsichtig.

**Vergleich `spitze --nutzer 250`** (bis 1.000 gleichzeitige Nutzer, rund 230 Anfragen/s, 0 Fehler):

| | 95 % unter | 99 % unter |
|---|---|---|
| ohne Grenzen | 62 ms | 236 ms |
| mit Grenzen (neue Aufteilung) | 118 ms | 229 ms |
| mit Caddy 0,15 CPU (erster Entwurf) | 2,8 s | 3,4 s |

## E-081 · Lasttest-Skript und öffentliche Szenarien (12.1)
**Entscheidungen:**
- **k6 2.4.0** (vom 12.11.2026) als feste Version `grafana/k6:2.4.0`.
- **k6 im Netzwerk des Caddy-Containers** (`--network container:<caddy>`). Dort ist `https://localhost` Caddy selbst, mit dem richtigen Namen für das Zertifikat. Es gibt also kein Ziel als Parameter, das man falsch eintippen könnte.
  - Vor dem Start prüft das Skript `/health/ready` über Caddy. Ohne Antwort bricht es mit einem Hinweis ab.
  - k6 läuft trotzdem in einem eigenen Container mit eigenen Grenzen (1 CPU, 512 MB).
- **Wie ein Browser:** Startseite (80 % Deutsch), oft eine Anmeldeseite, manchmal ein Rechtstext, dazwischen 1 bis 5 Sekunden Lesezeit. CSS, Schriften, Skript und Favicon lädt jeder virtuelle Nutzer nur beim ersten Besuch, wie aus dem Browser-Cache. Die Adressen liest er aus dem HTML, weil die Dateinamen einen Fingerabdruck haben (`site.w9slzhh38z.css`).
- **Grenzwerte:** 95 % unter 300 ms, unter 1 % Fehler, über 99 % bestandene Prüfungen. Seiten und Dateien werden zusätzlich einzeln ausgewiesen. Reißt ein Grenzwert, endet das Skript mit Code 99, das Ergebnis ist trotzdem gespeichert.
- **Eingaben streng geprüft:** 1 bis 1000 Nutzer, Dauer wie `90s` oder `10m`, höchstens 60 Minuten. `check.sh` prüft das ohne Docker. Der Lasttest selbst läuft nicht in der CI (F-041).

**Erste Messung (lokal, ohne Begrenzung, 30.11.):**

| Szenario | Nutzer | Anfragen/s | 95 % unter | Fehler |
|---|---|---|---|---|
| smoke | 1 | 0,5 | 24 ms | 0 |
| last | 50 | 18 | 2,9 ms | 0 von 4.801 |
| spitze | 100, dann 400 | 93 | 2,9 ms | 0 von 10.171 |

Die öffentlichen Seiten sind für die App sehr leicht: Sie lesen nichts aus der Datenbank. Aussagekräftig wird es mit der Begrenzung (12.2) und den Admin-Seiten (12.3).

## E-080 · Phase 12: Lasttest zum Auslösen
**Wunsch des Nutzers (30.11.):** ein Lasttest, den er selbst startet, „um zu testen, wie sich was verhält“. Er kommt vor Phase 9.

**Entscheidungen des Nutzers:**
- Admin-Seiten als eigenes Szenario, mit Passwort nur aus der Umgebung (F-039).
- CPU und RAM standardmäßig begrenzt wie auf dem VPS (F-040).
- Nur von Hand, nicht in der CI (F-041).

**Technische Entscheidungen:**
- **k6** (Grafana Labs, Open Source) in Docker mit fester Version. Szenarien als JavaScript, gut lesbar, Grenzwerte (`thresholds`) eingebaut. Nichts zu installieren.
- **Über Caddy mit HTTPS** statt direkt an die App. So zählen TLS und Proxy mit, wie bei echten Besuchern.
- **Nur GET.** Formulare abzuschicken legte echte Anmeldungen an, und das Limit pro IP (E-022) würde nach wenigen Anfragen greifen. Dann misst man das Limit, nicht die App.
- **Begrenzung pro Container in einer eigenen Compose-Datei**, nicht über WSL: Das würde alle Container auf dem PC drosseln, auch die Studie, und WSL müsste neu starten (F-001).
- **Nur das lokale Ziel erlaubt.** Phase 9 erlaubt später zusätzlich Staging. Production nie ohne ausdrückliche Bestätigung.

## E-079 · Abnahme Phase 11 ohne weitere Daten (11.4)
**Entscheidung des Nutzers (30.11.):** Keine weiteren und keine aktuelleren Daten. Es gibt also keine mehrtägige Sammlung und keine frische Kopie der Studie, das Vorhandene reicht ihm.

**Stattdessen geprüft:**
- Jeder Schritt mit Tests (643 insgesamt), grüner CI und Screenshots auf Desktop und Handy.
- **Sammeln gegen das echte Steam:** Seit dem Neubau des lokalen Web-Containers am 30.11. laufen die Runden. In der ersten Stunde kamen 5 Runden für 7 Spiele zusammen, dazu die Reviews aller 7 Spiele.
- **Abfrage der Zuschauer** mit 2,5 Mio. Proben der Studie: rund 150 ms (11.2).
- **Wirkung der Kurve über eine ganze Kampagne** mit den Daten der Studie ausgewertet (Tabelle in E-078): Die Stufe muss mit der Dauer wachsen.

**Was ohne mehrtägige Daten offen bleibt:** ob sich ein Zusammenhang zwischen Streams und Spielern auf Steam zeigt (I-08). Dafür müssen sich Steam- und Twitch-Daten über Tage überschneiden. Das geht später mit einem Worker, der durchgehend läuft (Production, Phase 9).

## E-078 · Reichweiten-Rechner (11.3)
**Entscheidungen:**
- **Hochrechnung pro gemessener Stunde, nicht pro Kalendertag.**
  - Der Worker der Studie misst alle 5 Minuten, hat aber lange Pausen, meist nachts (z. B. 0 bis 14 Uhr). Von 3,3 Tagen sind nur 452 Runden, also 37,7 Stunden, gemessen.
  - Pro Kalendertag gerechnet zählten die Pausen als „0 Zuschauer“, die Schätzung wäre viel zu niedrig.
  - Gemessene Zeit = vollständige Runden × 5 Minuten. Hochrechnung: Zuschauerstunden ÷ gemessene Stunden × 24 × Kampagnendauer.
  - Fehlen vor allem Nächte, ist die Schätzung eher zu hoch. Das steht auf der Seite. Mit einem Worker, der durchgehend läuft (Production), stimmen beide Rechnungen überein.
- **Kampagnendauer 1 bis 365 Tage, Vorgabe 30** (`?days=`). Ungültige Eingaben zeigen einen Hinweis, gerechnet wird mit 30. Die Dauer bleibt wie Pot, Kurve und Zeitraum bei allen Aktionen erhalten.
- **Kosten pro 100 Zuschauerstunden** = Pot ÷ erwartete Zuschauerstunden × 100. Die Kurve ändert nur die Verteilung unter den Creatorn, nicht die Reichweite für den Entwickler. Deshalb gibt es diese Zahl nur einmal.
- **Die Kurve gilt für die Summe der ganzen Kampagne.** Die Tabelle aus 10.2/10.3 bleibt bei den gemessenen Zahlen, die Hochrechnung steht als eigene Tabelle darunter. So vermischen sich die beiden nicht.

**Erkenntnis (Daten der Studie, Counter-Strike, 20 Kanäle, Kurve A):** Die Stufengröße muss zur Länge der Kampagne passen.

| Kampagne | Stufe 100 | Stufe 1.000 | Stufe 5.000 |
|---|---|---|---|
| 3,3 Tage | Top 3: 69 → 44 % | 69 → 68 % | 69 → 69 % |
| 30 Tage | 69 → 65 % | 69 → 48 % | 69 → 48 % |
| 90 Tage | 69 → 68 % | 69 → 59 % | 69 → 45 % |

Mit Stufe 100 liegen in einer langen Kampagne fast alle Kanäle auf der Untergrenze, und die Kurve verteilt kaum noch um. Für Counter-Strike passen grob 30 bis 50 Zuschauerstunden pro Tag der Kampagne. Offen in I-06: Stufe pro Kampagne festlegen (z. B. aus Dauer und erwarteter Reichweite) oder die Zählung jede Woche neu beginnen.

## E-077 · Erfolgsmessung auf der Spieleseite (11.2)
**Entscheidungen:**
- **Zuschauer pro Runde des Workers:** Summe aller Streams in der Kategorie pro Runde, davon Mittel und höchster Wert pro Stunde.
  - Nur vollständige Runden. In einer unvollständigen fehlen Streams, die Summe wäre zu klein.
  - Runden ohne Stream in der Kategorie zählen mit 0 (über die Tabelle `snapshots`), sonst wäre das Mittel zu hoch.
- **Der Filter des Workers steht dabei** (z. B. `language=de`): Der Worker der Studie erfasst nur deutschsprachige Streams. Die echte Zahl der Zuschauer ist also höher.
- **Spieler auf Steam:** Mittel und höchster Wert der Abfragen pro Stunde (UTC). Angezeigt wird deutsche Zeit.
- **Zwei Diagramme mit derselben Zeitachse** (E-075), Linie mit Lücken: Liegt zwischen zwei Stunden mit Daten mehr als eine Stunde, beginnt ein neues Linienstück. Eine einzelne Stunde wird als kurzer Strich mit runden Enden ein Punkt.
- **Feste Breite (720 px), auf dem Handy scrollt das Diagramm.** Verkleinert wäre die Schrift auf dem Handy etwa halb so groß und unlesbar.
- **y-Achse von 0 bis zu einer runden Zahl** (1, 2, 2,5 oder 5 mal eine Zehnerpotenz). Bei 0 anzufangen verhindert, dass kleine Schwankungen riesig aussehen.
- **Tabelle pro Tag statt pro Stunde**, aufklappbar: 7 bzw. 30 Zeilen statt 168 bzw. 720.
- **Zeitraum 7 oder 30 Tage** (`?range=30`). Alles andere heißt 7. Pot, Kurve und Zeitraum bleiben bei allen Links und Aktionen erhalten.
- **Hinweis auf der Seite:** Ein Zusammenhang ist noch kein Beweis, auch Sales, Updates oder Festivals bringen Spieler (I-08).

## E-076 · Steam-Zahlen sammeln (11.1)
**Entscheidungen:**
- **Zwei Tabellen:** `steam_player_samples` (Spiel, Zeitpunkt, Spieler) und `steam_review_counts` (Spiel, Tag, Anzahl). Der Schlüssel aus Spiel und Zeitpunkt ist zugleich der Index für den Verlauf eines Spiels. Löschen eines Spiels löscht seine Werte mit (Fremdschlüssel mit `CASCADE`).
- **Eine Runde, ein Zeitpunkt:** Alle Spiele einer Runde bekommen den Beginn der Runde. So lassen sich die Werte später leicht pro Stunde zusammenfassen.
- **Reviews einmal pro Tag (UTC)**, nur wenn für heute noch kein Wert da ist. Dabei wird auch die Zahl im Katalog (`steam_games.recommendations`) aktualisiert, ohne das Spiel neu zu importieren.
- **Fehler pro Spiel:** Fällt eine Anfrage aus (Fehlerstatus, Netzwerk, Zeitüberschreitung, kaputtes JSON), geht es mit dem nächsten Spiel weiter. Eine halbe Sekunde Pause zwischen zwei Anfragen.
- **Metriken:**
  - `pubpot_steam_polls_total` nach Art (`players`, `reviews`) und Ergebnis (`ok`, `no_data`, `failed`), alle Reihen starten mit 0 (E-059).
  - `pubpot_steam_last_success_time_seconds` ist der Zeitpunkt der letzten Runde mit mindestens einer erfolgreichen Abfrage. Ein leerer Katalog zählt auch als Erfolg.
- **Alarm `SteamAbfragenFehlgeschlagen`**, wenn eine Stunde lang keine Runde erfolgreich war. Wie beim Worker (E-052) startet der Zeitpunkt mit der Startzeit.
  - Die Reihe gibt es erst, wenn der Dienst läuft. Mit `SteamStats__Enabled=false` meldet der Alarm also keinen Ausfall, der keiner ist.
  - Bewusst kein Alarm bei einzelnen Fehlern: Steam hat gelegentlich kurze Aussetzer.
- **In Tests aus** (`SteamStats:Enabled=false`). Die Tests rufen eine Runde von Hand mit einer Test-Uhr auf, gegen das nachgebaute Steam.

## E-075 · Phase 11: Erfolgsmessung mit Steam und Reichweiten-Rechner, Lasttest als Phase 12
**Entscheidung des Nutzers (30.11.):** Aus dem Brainstorming kommen der Reichweiten-Rechner (I-07) und die Erfolgsmessung über Steam (I-08) als Nächstes. Wie Phase 10 vor Phase 9 (VPS).
- **Nur im Admin-Bereich** (F-036).
- **Teilnehmer sind die zugeschalteten Test-Creator** (F-037). Eine Annahme wie „5 % der Kanäle“ wäre geraten. Mit echten Kanälen siehst du, was genau diese Gruppe bringen würde.
- **Lasttest als eigene Phase 12** (F-038), lokal mit Begrenzung pro Container. Das k6-Skript läuft später auf dem VPS noch einmal, doppelte Arbeit ist es also nicht.

**Technische Entscheidungen:**
- **Steam-Abfragen in der Website, nicht im Worker.** Die Spiele stehen in der Datenbank der Website, und es gibt dort schon einen Steam-Client und Hintergrunddienste (Outbox). Der Worker bleibt bei Twitch.
- **Alle 15 Minuten.** Bei einigen Dutzend Spielen sind das wenige Anfragen pro Stunde, weit unter den Grenzen von Steam. Für einen Verlauf pro Stunde ist das genau genug.
- **Reviews aus `appdetails` (`recommendations.total`)**, einmal am Tag. Der eigentliche Reviews-Endpunkt (`appreviews`) leitet ohne Browser-Cookies auf die Startseite um (getestet am 30.11.).
- **Zwei Diagramme statt zwei y-Achsen:** Spieler (z. B. 69.000) und Zuschauer (z. B. 3.000) haben andere Größenordnungen. Mit zwei Achsen sieht ein Zusammenhang je nach Skalierung beliebig stark aus.
- **Neue Alarmregel**, damit ein stiller Ausfall der Steam-Abfragen auffällt, wie beim Worker.

## E-074 · Abnahmekurve nach Zuschauerstunden statt nach Stunden (10.5)
**Problem (Hinweis des Nutzers, 30.11.):** Die Kurve aus 10.3 stuft nach gestreamten Stunden ab. Zwei Kanäle mit gleich vielen Stunden bekommen dieselben Prozente, egal ob 10 oder 1.000 Zuschauer zusehen. Ihr Verhältnis bleibt gleich, der große Kanal behält seinen Vorsprung.

**Entscheidungen des Nutzers:**
- **Stufen in Zuschauerstunden, wie Steuerstufen.** Die ersten 100 Zuschauerstunden eines Creators zählen mit dem ersten Wert der Kurve, die nächsten 100 mit dem zweiten usw. Nach dem letzten Wert gilt dieser weiter. Große Kanäle erreichen die unteren Stufen schnell, kleine bleiben lange bei 100 %.
- **100 Zuschauerstunden pro Stufe**, pro Kurve einstellbar (`PayoutCurves:Curves:A:Step`). Die Stufe muss zur Größe des Spiels passen: 100 passt zu Counter-Strike, für kleine Spiele eher weniger. Später pro Kampagne.
- **Die Kurve nach Stunden fällt weg**, eine klare Regel statt zwei.

**Probe mit den Daten der Studie** (Counter-Strike, 20 Kanäle, Kurve A): Die drei größten Kanäle haben ohne Kurve 69 % des Pots, mit Kurve 44 %. Der kleinste steigt von 0,7 % auf 1,4 %. Mit Stufe 500 wären es noch 57 %, darum die kleinere Stufe.

**Umsetzung:**
- Nur die Summe der Zuschauerstunden eines Creators zählt, nicht, wann er sie hatte. Darum rechnet `PayoutCurve.Apply` in C# aus der Summe, die Abfrage pro Probe aus 10.3 (`WeightedViewerHoursAsync`) ist weg.
- Ein Nebeneffekt, der gut ist: Durch geschicktes Timing lässt sich nichts herausholen.
- Kaputte Stufen verhindern den Start (über 0 bis 1.000.000).

**Beobachtung:** Der Einstieg mit 75 % trifft jetzt die kleinsten Kanäle, weil sie ganz im Einstieg bleiben. Sie gewinnen trotzdem, weil die großen viel tiefer fallen. Ob der Einstieg bleibt, ist offen (I-06).

## E-073 · Abnahme Phase 10 ohne eigenen Live-Test (10.4)
**Entscheidung des Nutzers (29.11.):** Kein eigener Live-Test. Er hat das Zuschalten schon während 10.1 bis 10.3 ausprobiert („die Liste mit Zuschalten scheint zu gehen“), und die vorhandenen Daten reichen ihm.

**Stattdessen geprüft:**
- Jeder Schritt mit Tests (600 insgesamt), grüner CI und Screenshots.
- Die Wirkung der Kurven ist mit der lokalen Kopie der Studie ausgewertet: „Counter-Strike“, die 20 Kanäle mit den meisten Zuschauerstunden, 26. bis 29.11.
- Das Ergebnis steht in `IDEEN.md` (I-06). Die Abfrage lief schreibgeschützt, an der Studie selbst nichts.

## E-072 · Abnahmekurve als Vergleich: Kurven in der Konfiguration, Rechnung pro Probe (10.3)
**Entscheidungen:**
- **Kurven in `appsettings.json`** (Abschnitt `PayoutCurves`): pro Kurve ein Name und eine Liste mit dem Wert jeder Stunde (1 = 100 %). Nach dem letzten Eintrag gilt dieser weiter, er ist also die Untergrenze.
  - Kurve A (streng): 5 × 75 %, 5 × 100 %, dann 80 %, 70 % … bis 20 %.
  - Kurve B (sanft): 5 × 75 %, 5 × 100 %, dann 95 %, 90 % … bis 50 %.
  - Ändern geht ohne neuen Code, auch per Umgebungsvariable (z. B. `PayoutCurves__Curves__A__Weights__10=0.9`).
  - **Kaputte Kurven verhindern den Start:** Das Kürzel besteht aus 1 bis 10 Buchstaben oder Ziffern, dazu ein Name und 1 bis 200 Werte zwischen 0 und 2. Ein Tippfehler fällt so sofort auf und nicht erst in einer Abrechnung.
- **Rechnung pro 5-Minuten-Probe in der Datenbank:**
  - `row_number()` nummeriert die Proben eines Kanals im Spiel nach Zeit, über alle Streams hinweg. Die Probe Nr. n liegt in Stunde ⌊n × 5 / 60⌋ + 1.
  - Ihr Wert kommt aus der Liste, die als Parameter mitgeht (`float8[]`).
  - So zählt die bisherige Zeit eines Creators mit dem Spiel mit, egal auf wie viele Streams sie verteilt ist (offene Frage aus I-06: Zählung über die ganze Zeit, nicht pro Woche).
  - Mit 50 Kanälen aus „Counter-Strike“ dauert das rund 25 ms.
- **Vergleich statt Ersatz:** Ohne Kurve bleibt die Tabelle wie in 10.2. Mit Kurve stehen Zuschauerstunden, Anteil und Einnahmen jeweils ohne und mit Kurve nebeneinander, dazu die Veränderung der Einnahmen in Prozent. Die Verteilung läuft wie in 10.2 über `PotSplit`, nur mit den gewichteten Stunden.
- **Kurve als Stufendiagramm** (SVG, nur Attribute, CSP):
  - Eine Linie, keine Legende: Der Name steht darunter.
  - Daneben steht die Kurve als Text, z. B. „Stunde 1–5: 75 %, 6–10: 100 % …“. Den Text lesen auch Screenreader (`<desc>`).
  - Jede Stunde hat eine unsichtbare Fläche mit `<title>`. Beim Darüberfahren zeigt der Browser „Stunde 12: 70 %“, ganz ohne Skript.
- **Auswahl in der Adresse** (`?curve=A`), Groß- und Kleinschreibung egal. Unbekannte Kürzel heißen „ohne Kurve“. In Weiterleitungen kommen nur Kürzel aus der Konfiguration, nie die Eingabe.

## E-071 · Beitrag pro Test-Creator, Pot auf den Cent genau verteilt (10.2)
**Entscheidungen:**
- **Anteil = eigene Zuschauerstunden ÷ Zuschauerstunden aller Test-Creator des Spiels** (F-032). Kanäle ohne Daten in der Kategorie bekommen 0 %. Sortiert wird nach Beitrag, der größte zuerst.
- **Auf den Cent genau verteilen** (`PotSplit`, Verfahren nach Hare-Niemeyer):
  - Jeder bekommt seinen Anteil zuerst abgerundet auf ganze Cent. Die übrigen Cent gehen an die größten Reste, bei Gleichstand an den früheren in der Liste.
  - Einfach runden ginge nicht auf: Drei gleiche Teile von 100 € ergäben 3 × 33,33 € = 99,99 €. Bei einer echten Auszahlung muss die Summe genau dem Pot entsprechen.
  - Gerechnet wird mit `decimal` statt `double`, damit die Reste exakt vergleichbar sind.
  - Ein Test prüft das mit 200 zufälligen Verteilungen.
- **Welcher Pot verteilt wird:**
  - Wer will, gibt auf der Seite einen Betrag ein, deutsch („1.234,50“) oder mit Punkt, höchstens 10 Mio. €.
  - Ohne Eingabe gilt die Beispielrechnung aus dem Abschnitt „Pot“ (1.000 Exemplare). Bei Spielen ohne Preis (z. B. CS2, Dota 2) wird ein fester Pot von 1.000 € angenommen.
  - Der Betrag steht in der Adresse (`?pot=2500`) und bleibt beim Zuschalten und Entfernen erhalten. In die Weiterleitung kommt er nur als neu geschriebene Zahl, nie als Text aus dem Formular.
- **Ring „Creator dabei“:** zeigt jetzt die echte Zahl der Test-Creator von 50 Plätzen. Die 50 sind nur die Grenze für Tests. Ob es ein echtes Limit pro Spiel gibt, ist offen (I-04).
- **Zeitraum:** alle Daten, die der Worker hat. Einen Kampagnenzeitraum gibt es noch nicht. Das passt zur Abnahmekurve (10.3), die ohnehin über die ganze Zeit eines Creators zählt.

## E-070 · Test-Creator zuschalten, Worker-Daten lesend kopieren (10.1)
**Entscheidungen:**
- **Tabelle `catalog_test_creators`** (Migration 8): Schlüssel aus Spiel und Twitch-ID, damit ein Kanal höchstens einmal pro Spiel dabei ist. Wird ein Spiel gelöscht, verschwinden seine Test-Creator mit (Fremdschlüssel mit `ON DELETE CASCADE`).
- **Nur Kanäle aus den Daten:** Beim Zuschalten prüft die Seite, ob der Worker den Kanal in der Twitch-Kategorie des Spiels gesehen hat. Den Kanalnamen nimmt sie aus den Daten, nicht aus dem Formular. Ein manipuliertes Formular kann also keine erfundenen Namen speichern.
- **Höchstens 50 Test-Creator pro Spiel,** damit Seite und Abfragen klein bleiben.
- **Suche im Namen mit `LIKE`,** Platzhalter (`%`, `_`) werden maskiert. Gesucht wird mit `HAVING`, nicht mit `WHERE`: Hat ein Kanal seinen Namen geändert, zählen trotzdem alle seine Proben.
- **Nach jeder Aktion zurück zur Seite** (Post/Redirect/Get). Die Adresse besteht nur aus der App-ID und einem festen Code wie `added`. Ein Neuladen schickt das Formular nicht noch einmal, und es gibt keine Weiterleitung auf eine Adresse aus der Eingabe (vgl. CodeQL in 8.3).
- **Schnell genug:** Mit 2,5 Mio. Proben braucht die Abfrage für „Counter-Strike“ (636 Kanäle) rund 60 ms, über den Index auf `game_id` aus 8.6.

**`scripts/copy-worker-data.sh`** (Ablauf wie in F-035):
- Die Quelle wird nur gelesen (`default_transaction_read_only=on`), `psql` läuft in ihrem Container. Zugangsdaten braucht es keine.
- Kopiert werden nur vollständige Runden, und nur bis zur höchsten Nummer beim Start. So ist keine Runde dabei, die der Worker gerade schreibt.
- **Alles in einer Transaktion:** Ein einziger `psql` im Ziel liest nacheinander Befehle und Daten (`COPY … FROM STDIN`). Schlägt das Lesen in der Quelle fehl, schickt das Skript absichtlich einen Fehler hinterher (`SELECT 1/0`). `psql` bricht ab, die Transaktion wird verworfen, und das Ziel bleibt wie vorher. Getestet: Eine Tabelle aus einer so abgebrochenen Transaktion gibt es danach nicht.
- Die lokalen Daten werden **ersetzt**, nicht ergänzt: Runden aus demselben Zeitraum zählten sonst doppelt.
- Läuft der lokale Worker, bricht das Skript ab: Er würde gleichzeitig schreiben.

**Datenschutz:** Kanalnamen echter Streamer stehen jetzt auch in der Hauptdatenbank und damit im Backup. Das ist öffentliche Information von Twitch, nur im Admin-Bereich und nur lokal. **Für Phase 9:** Test-Creator gehören nicht auf Production. Vor dem ersten Deploy klären, ob die Tabelle dort leer bleibt oder die Funktion ganz aus ist.

## E-069 · Phase 10 geplant: Test-Creator im Katalog, Abnahmekurve, Daten aus der Studie (F-032 bis F-035)
**Entschieden:**
- **Phase 10 vor Phase 9:** Der VPS wartet weiter auf den Start durch den Nutzer (E-060). Die Nummer 10 bleibt, damit „Phase 9 = VPS“ überall stimmt.
- **Test-Creator werden gespeichert** (Tabelle in der Hauptdatenbank, Migration 8), nicht nur in der Adresse der Seite. So bleibt eine Auswahl zum Vergleichen stehen. Gespeichert werden nur Twitch-ID und Kanalname, keine Zahlen. Die kommen immer frisch aus der Worker-Datenbank.
- **Anteil unter den Zugeschalteten** (F-032): wie der echte Pot später, der nur unter Teilnehmern verteilt wird.
- **Zwei Kurven als Tabelle in der Konfiguration** (F-033, F-034): Ändern und Vergleichen ohne neuen Code. Gerechnet wird pro 5-Minuten-Probe, damit die Grenze „ab Stunde 11“ genau stimmt.
- **Daten aus der Studie, nur lesend kopiert** (F-035):
  - Die Sitzung in der Studien-Datenbank ist schreibgeschützt (`default_transaction_read_only=on`). Kopiert werden nur vollständige Runden, damit keine halbe Runde dabei ist, die der Worker gerade schreibt.
  - Ziel ist nur die lokale Worker-Datenbank von PubPot. Die 6 Runden aus 8.6 sind dafür gelöscht worden, sie lagen im selben Zeitraum und hätten Zuschauer doppelt gezählt.
  - Gleicher Aufbau der Tabellen, gleicher Abstand (5 Minuten), gleiche Sprache (Deutsch). Die Zahlen passen also direkt.
  - Die Zugangsdaten der Studie werden dafür nicht gebraucht und nicht benutzt.

**Alternative (verworfen):** Den Worker von PubPot einige Stunden laufen lassen. Das hätte nur Daten ab jetzt gebracht, die Studie hat schon 3,5 Tage.

## E-068 · Abnahme Phase 8 (8.7)
**Geprüft vom Nutzer (29.11., lokal über `https://localhost`):**
- Echter Twitch-Login mit der Login-App, Creator-Anmeldung mit nachgewiesenem Kanal, Bestätigung über Mailpit.
- „Mein Bereich“: Status, „Deine Spiele“, Daten herunterladen, Angaben ändern, alles löschen.
- Admin-Bereich: Kennzeichen „Twitch verifiziert“, Katalog mit 5 Spielen von Steam, Twitch-Kategorie korrigieren, Creator-Vorschau mit echten Worker-Daten.
- Ergebnis: „Sieht so aus als passt alles.“ Keine Fehler.

**Dazu im Smoke-Test:** Der Stack der CI hat keine Twitch-Zugangsdaten. Die Prüfung „Ohne Zugangsdaten aus“ stellt sicher, dass dann alle neuen Seiten 404 liefern: Login, Rücksprung, „Mein Bereich“, Spiele, Katalog, Creator-Vorschau und Bilder. Eine Fehlkonfiguration öffnet so nichts halb.

**Warum keine Twitch- und Steam-Aufrufe in der CI:** Die Tests laufen mit nachgebautem Twitch und Steam (8.1, 8.4). Echte Aufrufe bräuchten Secrets in der CI und wären von fremden Diensten abhängig. Den echten Weg prüft die Abnahme von Hand.

**Neue Ideen aus der Abnahme:** I-05 (Entwickler finden Mitstreiter) und I-06 (Abnahmekurve für viel Werbung von einer Person) in `IDEEN.md`. Der Wunsch, Test-Creator aus den Worker-Daten einem Spiel zuzuordnen, wird als eigene Phase geplant.

## E-067 · „Deine Spiele“: echte Zuschauerzahlen aus der Worker-Datenbank, nur lesend (8.6)
**Entscheidungen:**
- **Die Web-App liest die Worker-Datenbank** mit ihrem eigenen Benutzer `pubpot`, ohne neues Passwort. Rechte (Migration `002_web_read.sql` des Workers):
  - `CONNECT` auf die Datenbank
  - `SELECT` auf `snapshots` und `stream_samples`, sonst nichts: kein Schreiben, kein `schema_migrations`, keine neuen Tabellen
  - Getestet in den Web-Tests (Rechte des Benutzers) und in den Worker-Tests (Migration mit und ohne Benutzer `pubpot`).
  - Der Smoke-Test prüft es im echten Stack.
  - Die Trennung aus E-011 bleibt: Der Worker sieht nichts von der Web-App, die Web-App kann am Worker nichts ändern.
- **`migrate-twitch` läuft jetzt immer,** nicht nur mit dem Profil `worker`. Die Tabellen existieren also auch ohne Worker, und „Deine Spiele“ zeigt dann „noch nicht live gesehen“ statt eines Fehlers.
  - `web` wartet darauf wie auf `migrate` (`service_completed_successfully`).
  - Gefunden durch den Smoke-Test in der CI: `docker compose up --wait` wertet einen beendeten Container nur dann als Erfolg, wenn ein anderer Dienst auf ihn wartet. Sonst bricht es mit „exited (0)“ ab. Das Deploy-Skript in Phase 9 nutzt `--wait` genauso.
- **Die Migration ist robust:** Sie gilt für die aktuelle Datenbank (nicht fest „twitch“) und vergibt Rechte nur, wenn es den Benutzer `pubpot` gibt. Sonst bräche sie beim Worker allein oder in den Worker-Tests ab, und der Worker startete nicht. Die Tests des Workers haben genau das gezeigt.
- **Zwei neue Indizes** (Kanalname, Spiel) für die Admin-Vorschau und die Beispielrechnung. Der Index auf `user_id` für „Mein Bereich“ war schon da.
- **Definitionen wie in der Studie** (`analysis.sql`):
  - Stunden live = Proben × Abstand (5 Minuten).
  - Ø-Zuschauer = Mittel der Proben, Spitze = höchste Probe.
  - Zuschauerstunden = Summe der Zuschauer je Probe × Abstand.
  - Der Abstand kommt aus `Worker__IntervalMinutes`.
- **Fehler machen die Seite nicht kaputt:** Ist die Worker-Datenbank nicht erreichbar oder fehlen Rechte, steht „gerade nicht verfügbar“ da. Ins Log kommen nur Art und Code des Fehlers.
- **„Mein Bereich“ zeigt nur echte Zahlen,** bei Einnahmen „noch keine“. Gefunden wird der Kanal nur über die eigene Twitch-ID aus dem Login.
- **Admin-Vorschau `/admin/creators`** für jeden Kanal aus den Daten, dazu die Kanäle mit den meisten Zuschauerstunden zum Anklicken. Beispiel-Einnahmen pro Spiel:
  - Pot aus der Beispielrechnung (E-066) × Anteil des Kanals an den Zuschauerstunden aller Kanäle bei diesem Spiel.
  - Nur für Spiele im Katalog mit Preis (verbunden über die Twitch-Kategorie aus 8.4).
  - Der Hinweis „Beispiel“ steht dabei.
- **Kaufmännisch gerundet** (`StatsFormat`): .NET rundet exakte Hälften beim Formatieren zur geraden Ziffer (1,25 → 1,2). Das fiel im Test auf.
- **Datenschutzerklärung:** Platzhalter-Absatz „Twitch-Statistik“. Die Rechtsgrundlage für die Worker-Daten steht als TODO in der Checkliste.

## E-066 · Katalog-Vorschau: Kacheln, Spieleseite, Beispielzahlen deutlich markiert (8.5)
**Entscheidungen:**
- **Zwei Seiten im Admin-Bereich** (F-030):
  - `/admin/catalog`: Kacheln wie im Steam-Shop mit Bild, Name, Release, Preis, Genres und Kurztext.
  - `/admin/catalog/<App-ID>`: Spieleseite mit großem Titelbild, Screenshots, Fakten, englischem Text und den Entwickler-Anmeldungen zu diesem Spiel.
  - Ein Link „Katalog“ in der Admin-Navigation.
- **Beispielzahlen sind immer als solche erkennbar:** Abzeichen „Entwurf“ bzw. „Beispiel“ und gestrichelter Rahmen. So hält niemand ausgedachte Zahlen für echte, auch nicht auf einem Screenshot.
- **Pot als Beispielrechnung** nach dem Modell aus dem Auftrag:
  - 1.000 verkaufte Exemplare zum echten Preis.
  - Netto vereinfacht: ohne 19 % Umsatzsteuer, abzüglich 30 % für Steam.
  - Davon 25 % für 3 Monate, beim Beispiel Stardew Valley 2.057,35 €.
  - Kostenlose Spiele bekommen den Hinweis, dass aus Verkäufen kein Pot entsteht.
- **„Creator dabei“ als Ring:** 12 von 30 Plätzen, ein Beispiel.
  - Gezeichnet als SVG über das Attribut `stroke-dasharray`: Ein Kreis mit Umfang 100, die Prozentzahl ist direkt die Strichlänge.
  - Kein Inline-Style, die CSP bleibt streng. Ein Test prüft, dass die Seite kein `style=` enthält.
- **Entwickler-Anmeldung ↔ Spiel über die Steam-App-ID:**
  - Die Detailseite einer Entwickler-Anmeldung zeigt das Spiel mit Bild und Link in den Katalog.
  - Ist es noch nicht geladen, gibt es den Knopf „Von Steam laden“.
  - Kacheln zeigen „Entwickler angemeldet“, wenn es eine passende Anmeldung gibt.
- **Bilddaten nur dort laden, wo sie gebraucht werden:** Die Seiten fragen nur Bild-IDs ab, die Bilder holt der Browser einzeln über `/admin/games/images/<id>`.

**Geprüft:**
- 16 neue Tests: Anmeldung nötig, Kacheln, Spieleseite, Rechnung auf den Cent, Ring, keine Inline-Styles, Verbindung zur Entwickler-Anmeldung, unbekanntes Spiel.
- Screenshots mit echten Steam-Bildern (Desktop und Handy). Dabei aufgefallen: Der Ring begann bei 9 Uhr statt bei 12 Uhr (doppelt gedreht), behoben.

## E-065 · Spiele von Steam: öffentliche Store-Schnittstelle, Bilder auf dem eigenen Server, Twitch-Kategorie (8.4)
**Entscheidungen:**
- **Quelle `store.steampowered.com/api/appdetails`:**
  - Ohne API-Schlüssel, Texte auf Deutsch (`l=german`) und Englisch, Preis aus dem deutschen Shop (`cc=de`).
  - Die Schnittstelle ist nicht offiziell dokumentiert, aber seit Jahren stabil und weit verbreitet. Für einen Entwurf reicht das.
  - Steam begrenzt auf etwa 200 Abfragen in 5 Minuten. Deshalb 1,5 Sekunden Pause zwischen Spielen und höchstens 10 Spiele pro Import.
- **Nur Spiele** (`type = game`): keine DLCs, Soundtracks oder Demos. Unbekannte IDs liefern `success: false` und werden nicht gespeichert.
- **Bilder liegen bei uns in der Datenbank** (Titelbild und bis zu 4 Vorschaubilder der Screenshots, etwa 300 bis 550 KB pro Spiel).
  - So lädt kein Besucher Bilder direkt bei Valve und gibt dabei seine IP-Adresse weiter, und die CSP bleibt bei `img-src 'self'`.
  - In der Datenbank sind sie automatisch im Backup.
  - Ausgeliefert unter `/admin/games/images/<id>`, nur für den Admin (F-030).
- **Schutz vor SSRF:** Die Bild-Adressen stehen in der Antwort von Steam. Geladen wird nur, was alle Bedingungen erfüllt:
  - `https` auf Port 443 von einem Host, der auf `.steamstatic.com` endet,
  - ohne Weiterleitungen,
  - mit Inhaltstyp jpeg, png oder webp,
  - höchstens 2 MB, auch wenn Steam keine Größe angibt.
- **Texte bereinigt:** HTML-Entities aufgelöst und Tags entfernt. Razor kodiert bei der Ausgabe ohnehin alles.
- **Preis aus den Cent-Werten:** Den fertig formatierten Preis liefert Steam teils mit kaputter Kodierung.
- **Twitch-Kategorie automatisch über den englischen Namen,** mit einem App-Token der Login-App (client credentials, nur im Arbeitsspeicher, gehört zu keiner Person). Eine von Hand gesetzte Kategorie bleibt bei jedem erneuten Import erhalten.
  - Gefunden beim echten Import: CS2 heißt bei Twitch nur „Counter-Strike“, deshalb gibt es die Korrektur im Admin-Bereich.
  - Gespeichert wird nur eine ID, die Twitch kennt.
- **Erneuter Import ersetzt die Bilder nur, wenn neue geladen wurden.** Ein kurzer Ausfall der Bild-Server löscht nichts.
- **Befehl `import-steam 730 570 …`** für Testdaten, lokal per `dotnet run` oder im Container per `docker compose exec`.
- **Zähler `pubpot.steam.imports`** nach Ergebnis, ab dem Start mit 0 (E-059).

**Getestet** gegen einen nachgebauten Steam-Shop mit ausgedachten Texten, damit keine Texte von Valve im öffentlichen Repo landen:
- beide Sprachen, Preis, Bilder, Kategorie
- erneuter Import mit Bildern, ohne Bilder und mit Kategorie von Hand
- unbekannte ID, DLC, Steam nicht erreichbar
- 6 Arten fremder Bild-Adressen, zu große Bilder und Nicht-Bilder
- Admin-Seite: Anmeldung nötig, Import, Fehleingaben, Bilder nur für Admins, Kategorie setzen und löschen, keine Texte aus der Adresse
- der Befehl `import-steam`

**Echt geprüft:** CS2, Dota 2, Stardew Valley, Hollow Knight und Balatro im lokalen Stack importiert.

## E-064 · „Mein Bereich“: eigene Anmeldung ansehen, ändern, herunterladen, löschen (8.3)
**Entscheidungen:**
- **Gefunden wird nur die Anmeldung zum eigenen Twitch-Konto** (Twitch-ID aus dem Login-Cookie). Es gibt keine ID in der Adresse, die man austauschen könnte. Ein anderes Konto sieht nie fremde Daten (Test).
- **Ändern läuft über das normale Formular,** vorausgefüllt mit den gespeicherten Angaben:
  - Es gibt keine zweite Logik, die vom Formular abweicht: Spam-Schutz, Prüfungen und Double-Opt-in gelten wie immer.
  - Bei bestätigten Anmeldungen wartet die Änderung auf den Klick in der Mail, „Mein Bereich“ zeigt das an.
  - Die Einwilligung muss bei jeder Änderung neu angehakt werden.
- **Neue E-Mail-Adresse:**
  - Mit Twitch-Login gilt die Anmeldung mit diesem Twitch-Konto als „meine“, auch unter neuer Adresse. Es entsteht keine zweite Anmeldung, und die neue Adresse wird erst nach dem Klick in der Mail an sie wirksam.
  - Gehört die neue Adresse schon einer anderen Creator-Anmeldung, gewinnt diese, und der Nachweis wandert dorthin (wie E-063).
  - Die E-Mail-Adresse bleibt für alle ohne Login der Schlüssel (E-020).
- **Herunterladen als JSON-Datei** (Auskunft, Art. 15 DSGVO, und Mitnahme, Art. 20): alle gespeicherten Angaben der Anmeldung und die Angaben aus dem Login-Cookie.
  - **Nicht enthalten:** Akquise-Status, interne Notiz und Termin aus dem Admin-Bereich. Die Notiz ist als intern gedacht („wird nie an die angemeldete Person geschickt“, `Signup.AdminNote`).
  - Eine vollständige Auskunft mit diesen Angaben kann der Admin über den CSV-Export geben (E-029).
  - Ob schon der Download sie enthalten muss, steht als TODO in der Checkliste („anwaltlich prüfen lassen“).
- **Löschen mit Häkchen „Ja, endgültig“:**
  - Nutzt dieselbe Löschung wie der Admin-Bereich, Mails im Mail-Ausgang werden also mit entfernt.
  - Danach ist die Person abgemeldet, damit Twitch-ID und E-Mail-Adresse auch nicht mehr im Cookie stehen.
  - Der Hinweis auf Backups (höchstens 4 Wochen) steht direkt dabei.
- **Ein Besuch in „Mein Bereich“ zählt nicht als Aktivität** für die Aufbewahrungsfrist. Das bleibt wie in F-013 entschieden. Dafür gibt es den Link „Ich möchte dabei bleiben“.
- **Kurze Bezeichnungen** in der Übersicht statt der langen Fragen aus dem Formular. Mit den Fragen war die Spalte für die Werte auf dem Desktop zu schmal (Screenshot).

## E-063 · Creator-Anmeldung mit Twitch: Kanal aus dem Login, ein Konto pro Anmeldung (8.2)
**Entscheidungen:**
- **Der Nachweis kommt nur aus dem Login-Cookie, nie aus dem Formular.**
  - Ist die Person mit Twitch angemeldet, setzt der Server den Kanal selbst (`https://www.twitch.tv/<login>`) und hakt Twitch als Plattform an.
  - Ein mitgeschicktes Feld `Input.Channel` zählt dann nicht, Felder wie `TwitchUserId` bindet das Formular gar nicht erst.
- **Gespeichert werden** Twitch-ID (feste Zahl, ändert sich nie), Login-Name und Zeitpunkt des Nachweises. Migration Nr. 6 fügt nur leere Spalten hinzu, ist also abwärtskompatibel.
- **Ein Twitch-Konto gehört zu höchstens einer Creator-Anmeldung** (eindeutiger Index).
  - Meldet sich jemand mit demselben Konto unter einer anderen E-Mail-Adresse an, wandert der Nachweis zur neuen Anmeldung: Wer sich bei Twitch anmelden kann, dem gehört der Kanal.
  - Die alte Anmeldung bleibt, ihr Kanal gilt aber nicht mehr als nachgewiesen.
  - Die E-Mail-Adresse bleibt der Schlüssel der Anmeldung (E-020). So verrät das Formular weiterhin nicht, ob eine Adresse schon angemeldet ist.
- **Double-Opt-in bleibt.** Bei bestätigten Anmeldungen gilt auch der Nachweis erst nach dem Klick in der Mail, wie jede andere Änderung.
- **Neu abgeschickt ohne Login:** Der Kanal ist wieder nur eine Angabe, und der Nachweis fällt weg, denn der Kanal kann jetzt ein anderer sein.
- **Admin-Bereich:**
  - Kennzeichen „Twitch verifiziert“ in Liste und Detail.
  - Nur nachgewiesene Kanäle sind als Link anklickbar, weil wir den Link selbst bauen. Freier Text bleibt ohne Link.
  - Drei neue Spalten im CSV-Export.
- **Datenschutzerklärung:** Ein Platzhalter-Absatz zum Login mit Twitch (TODO, anwaltlich prüfen lassen).

## E-062 · Twitch-Login über OpenID Connect, eigenes Cookie, nichts gespeichert (8.1)
**Entscheidungen:**
- **OpenID Connect mit dem offiziellen Paket von Microsoft** (`Microsoft.AspNetCore.Authentication.OpenIdConnect`) statt eines Twitch-Pakets von Dritten. OpenID Connect ist der Standard hinter „Anmelden mit …“ (Google, Microsoft, Apple). Was du hier lernst, gilt überall.
- **Was geprüft wird:**
  - Das ID-Token: Signatur über die Schlüssel von Twitch, Aussteller, Empfänger (unsere Client-ID), Ablauf und Nonce.
  - Dazu `state` gegen untergeschobene Rücksprünge und PKCE: Der Code ist ohne den geheimen Verifier wertlos.
  - Danach einmal `/helix/users` mit dem Token. Die ID muss mit der aus dem signierten Token übereinstimmen.
- **Login-Name über die Schnittstelle:** Das ID-Token enthält nur den Anzeigenamen. Der Login-Name (Teil von `twitch.tv/…`) kann davon abweichen, etwa bei Namen in anderen Schriften.
- **Eigenes Cookie `__Host-pubpot-creator`, getrennt vom Admin:**
  - `SameSite=Lax` statt `Strict`, weil das Cookie beim Rücksprung von twitch.tv entsteht. Ändernde Aktionen sind POST mit Antiforgery-Token.
  - Sitzung 8 Stunden ohne Aktivität, höchstens 24 Stunden, endet mit dem Browser.
- **Nichts gespeichert:** Im Cookie stehen Twitch-ID, Login-Name, Anzeigename und E-Mail-Adresse. Zugangs-Tokens werden verworfen (`SaveTokens = false`). In die Datenbank kommt erst etwas mit der Anmeldung als Creator (8.2).
- **Rücksprungadresse aus `Site:BaseUrl`**, wie bei Links in Mails, nie aus dem Host-Header. Twitch akzeptiert nur `https`. Für `dotnet run` gibt es deshalb zusätzlich `https://localhost:5081`.
- **Aus ohne Zugangsdaten:** Ohne `TwitchLogin__ClientId` und `TwitchLogin__ClientSecret` gibt es den Handler gar nicht, `/de/me` und `/de/login/twitch` antworten mit 404. Nur einer von beiden gesetzt verhindert den Start (Kopierfehler).
- **Fehler:**
  - Abbrechen bei Twitch zeigt einen Hinweis.
  - Jeder andere Fehler zeigt „hat nicht geklappt“. Ins Log kommt nur die Art des Fehlers, nie Code, Token oder Kontodaten.
  - Zähler `pubpot.logins` nach Ergebnis, ab dem Start mit 0 (E-059).
- **Rate-Limit** für den Start des Logins: 20 pro IP in 10 Minuten. Jeder Start erzeugt Cookies und einen Aufruf bei Twitch.

**Gefunden von CodeQL (#4):** Das Ziel einer Weiterleitung enthielt die Sprache aus der Anfrage. Sie war zwar geprüft, aber die Eingabe selbst landete in der Adresse. Jetzt kommt nur ein fester Wert aus `SupportedCultures.All` hinein (`Canonical`). Lieber so beheben als die Meldung wegklicken: Dann bleibt es auch bei späteren Änderungen sicher.

**Gefunden beim Bauen:** Der OpenID-Connect-Handler löscht nach der Prüfung Claims mit bestimmten Namen, darunter `iat`. Die eigene Login-Zeit heißt deshalb `signed_in_at`. Ein Test hätte die Sitzung sonst nie als gültig erkannt.

**Getestet:**
- Gegen ein nachgebautes Twitch: normaler Ablauf und 8 Arten manipulierter oder kaputter Antworten.
- Gefälschter Rücksprung, Abbrechen, Abmelden, offene Weiterleitung, Trennung vom Admin-Login, Log ohne persönliche Daten, Rate-Limit, Zähler.
- Gegen das echte Twitch: Login des Nutzers im Docker-Stack erfolgreich, inklusive PKCE, Tausch des Codes und bestätigter E-Mail-Adresse.

## E-061 · Erst Twitch-Login und Spiele von Steam, der VPS kommt danach als Phase 9
**Entscheidung (27.11.):** Bevor wir auf den VPS gehen, kommen Features und Feinschliff: ein echter Twitch-Login für Creator und Spiele von Steam als erster Katalog-Entwurf. Die neue Phase heißt **Phase 8**. Die bisher geplante Phase „VPS und CD“ heißt jetzt **Phase 9**, ihre Schritte heißen 9.1 bis 9.10, und sie wartet auf deinen Start.
- **Warum:** Ohne Server lässt sich Phase 9 nicht durchgängig testen, ihre Teile lägen bis zum Umzug ungenutzt herum. Login und Katalog zeigen dagegen sofort, wohin die Seite sich entwickeln soll.
- **Abweichung vom Auftrag:** V1 ist dort nur die Landingpage. Login und Katalog gehen darüber hinaus, auf deinen ausdrücklichen Wunsch. Die Abnahmekriterien des Auftrags bleiben das Ziel von Phase 9.
- **Zeitplan:** Phase 9 spätestens Anfang Januar 2027 beginnen. Unabhängig davon sollte die anwaltliche Prüfung der Rechtstexte bald starten, sie dauert meist mehrere Wochen.
- Ältere Einträge (Journal, E-052 bis E-060) schreiben „Phase 8“ und meinen damit den VPS.

**Ausgestaltung (F-029 bis F-031):**
- **Twitch-Login nur für Creator.** Sie verwalten ihre Daten selbst und sehen pro Spiel, wie viele Zuschauer sie gebracht haben. Die Zahlen kommen aus den Worker-Daten.
- **Lesender Zugriff der Web-App auf die Worker-Datenbank** über einen eigenen Datenbank-Benutzer mit `SELECT` nur auf `stream_samples` und `snapshots`. Sonst bleibt die Trennung aus E-011 bestehen.
- **Verkäufe und Einnahmen nur als Beispielrechnung** in einer Vorschau im Admin-Bereich. Echte Creator sehen nie ausgedachte Zahlen.
- **Der Katalog ist nur im Admin-Bereich sichtbar** (F-030). Spiele wie CS2 machen bei PubPot nicht mit, öffentlich sähe es nach einer Partnerschaft mit Valve aus.
- **Kein eigener Schritt „Feinschliff“** (F-031).

## E-060 · Phase 8 geplant, Server-Fragen zurückgestellt, Vorschau-Modus und Totmannschalter (F-022 bis F-028)
**Entschieden:**
- **Externer Totmannschalter bei healthchecks.io (F-026, ersetzt E-012):** Ein immer feuernder Alarm „Watchdog“ meldet sich über Alertmanager regelmäßig dort. Bleibt die Meldung aus, weil Server, Prometheus oder Alertmanager weg sind, kommt eine Mail von healthchecks.io. Ein zweiter Check empfängt `Worker__PushUrl`. Übertragen wird nur ein Ping, keine Daten. Kommt mit Schritt 9.7 (VPS-Phase, seit E-061 Phase 9).
- **Vorschau-Modus für Production (F-028):** Bis die Rechtstexte geprüft sind, steht Production hinter einem Passwort (Caddy, Basic Auth). Abschalten geht mit einer Zeile in der `.env`. Deploy, Monitoring und Backups laufen damit schon unter echten Bedingungen.

**Zurückgestellt, bis der Umzug in die Cloud ansteht:** VPS (wahrscheinlich Hetzner, F-022), Domain (F-023), SMTP (für den Anfang kostenlos, F-024), Backup-Ziel (F-025) und eine eigene Twitch-App für den Server (F-027). Bis dahin gilt E-013: Alles läuft lokal, Backups gehen in einen lokalen Ordner.

## E-059 · Zähler ab dem Start mit 0, Anmeldungen als Tagesbalken (7.10)
**Fehler (vom Nutzer im Dashboard gefunden):** Die erste Anmeldung jeder Art fehlte im Panel „Anmeldungen pro Tag“. Eine erste Creator-Anmeldung zeigte eine Linie bei 0.
- Ein OpenTelemetry-Zähler mit Label (`kind="creator"`) erscheint in `/metrics` erst beim ersten Ereignis, gleich mit dem Wert 1.
- `increase()` in Prometheus zählt nur Differenzen zwischen gespeicherten Werten. Den Schritt von „gab es nicht“ auf 1 sieht es nicht.
- Betroffen waren alle eigenen Zähler: Anmeldungen, Bestätigungen, Spam, Mails, Aufräumen und Worker-Runden. Nach jedem Neustart der App wiederholte sich das.
- Mit der IP oder mit localhost hatte es nichts zu tun: IPs stehen bewusst nicht in den Metriken.

**Lösung, der übliche Rat von Prometheus („initialize your metrics“):**
- Beim Start meldet die App jede Zeitreihe einmal mit 0. Dafür sind alle Label-Werte fest bekannt: `kind`, `reason`, `type` (jetzt als Konstanten in `CleanupType`) und `result`.
- Das geschieht erst bei `ApplicationStarted`. Vorher hört OpenTelemetry noch nicht zu, und die Nullen gingen verloren.
- Ein Neustart setzt die Zähler auf 0 zurück. Prometheus erkennt das als Reset und rechnet richtig weiter.
- Die eingebauten Zähler von ASP.NET Core (Anfragen nach Route und Statuscode) lassen sich so nicht vorbelegen. Dort geht höchstens der allererste 500er pro Route verloren. Der Alarm „Fehlerquote“ reagiert auf anhaltende Fehler und bleibt deshalb zuverlässig.

**Dashboard:**
- „Anmeldungen pro Tag“ zeigt jetzt echte Tagesbalken der letzten 7 Tage (eigener Zeitraum im Panel). Bestätigte Anmeldungen sind gestapelt nach Art, alle gespeicherten stehen als Punkt daneben.
- Vorher war es eine gleitende 24-Stunden-Summe als Linie.
- `increase(…[$__interval] offset -$__interval)` mit `interval: 1d`: Jeder Punkt zählt ab seinem Zeitpunkt einen Tag nach vorn. So hat auch der laufende Tag schon einen Balken. Ohne den negativen Offset erschiene er erst am nächsten Tag.
- Prometheus teilt die Tage nach UTC. Ein Balken beginnt um 01:00 deutscher Zeit, im Sommer um 02:00. Das steht im Info-Text des Panels.
- `round()` um alle Zählungen: `increase()` rechnet bis an den Rand des Zeitfensters hoch, daher Werte wie 1,04.
- `check-dashboard-queries.py` ersetzt `$__interval` für die Prüfung durch `1d` und lässt den negativen Offset weg. Die Prüfung fragt nur „jetzt“ ab, und nach vorn gibt es noch keine Daten.

**Geprüft:**
- Tests: Nach dem Start eines Hosts sind alle Reihen mit 0 da. Die drei neuen Prüfungen schlagen ohne den Fix fehl.
- Smoke-Test: Die eigenen Zähler stehen ab dem Start in `/metrics`, ebenso die Worker-Runden mit 0. Die Panels „Anmeldungen pro Tag“ und „Mails und Spam“ liefern Daten.
- Im lokalen Stack: Eine Developer-Anmeldung über Caddy erschien in Prometheus als Schritt von 0 auf 1. Der Neustart (2 auf 0) wurde als Reset erkannt.
- Werte, die vor dem Fix verloren gingen, lassen sich nachträglich nicht herstellen.

## E-058 · Abnahme Phase 7: jeden Alarm auslösen, ohne Twitch und ohne die `.env` zu ändern (7.9)
**Vorgehen:**
- Der lokale Stack lief mit den Profilen `worker` und `monitoring`, dazu eine Abnahme-Datei aus dem Scratchpad mit Grafana-Passwort und Dummy-Zugangsdaten für Twitch.
- Für den Worker zeigten `id.twitch.tv` und `api.twitch.tv` auf 127.0.0.1. So ging keine Anfrage an Twitch, und die Zugangsdaten der Studie blieben außen vor (F-001).
- Die `deploy/.env` des Nutzers blieb unverändert. Gelesen wurden nur die Namen der Schlüssel.

**Ergebnis, alle Mails in Mailpit:**

| Auslöser | Mail | Zeit danach |
|---|---|---|
| `stop web` | Alarm: AppNichtErreichbar (WebsiteNichtErreichbar unterdrückt, wie geplant) | 2:47 min |
| `start web` | Behoben: AppNichtErreichbar | 4:47 min |
| `stop db` + `backup.sh now` | Alarm: BackupFehlgeschlagen (2) | 0:51 min |
| `stop db` | Alarm: FehlerquoteHoch (35,7 %) | 7:00 min |
| `stop db` | Alarm: WebsiteNichtErreichbar (2) | 7:30 min (Gruppe vom ersten Test, Intervall 5 min) |
| Twitch gesperrt | Alarm: WorkerOhneVollstaendigeRunde | 16:41 min nach Start |
| `start db` + `backup.sh now` | Behoben: BackupFehlgeschlagen, WebsiteNichtErreichbar, FehlerquoteHoch | 3 bis 9 min |

- Festplatte, Zertifikat, Backup zu alt und Backup fehlt lassen sich lokal nicht sinnvoll auslösen. Sie sind über die Unit-Tests der Regeln abgedeckt.
- Restore von Hand nach README: ein Backup in `pubpot_restore_test` eingespielt, Anmeldungen, Mails und Migrationen gleich, danach gelöscht.
- Dashboard im Browser angesehen (Screenshot, headless). Ausfall der Datenbank, 503-Spitze, 10 s Antwortzeit, fehlgeschlagene Worker-Runden und RAM pro Container sind gut zu sehen.

**Gefunden und behoben:**
- Die Titel der Kacheln waren abgeschnitten. Sie sind jetzt kurz, Details stehen im Info-Text.
- Die Kachel „Zertifikat“ war lokal rot (Caddys lokale Zertifikate laufen nach Stunden ab). Jetzt zeigt sie lokal ein blaues „lokal“, gezählt werden nur echte Zertifikate.
- Statt „No data“ steht „Noch keine Daten“ (Zähler entstehen erst beim ersten Ereignis).
- Grafana bemerkt geänderte Dashboard-Dateien unter Docker Desktop nicht, `docker compose restart grafana` hilft. Steht in der README.
- Grafana übernimmt das Admin-Passwort nur beim ersten Start. Deshalb wurde das Volume nach der Abnahme gelöscht. Steht in der README.

**Bekannte Grenze:** Wird der Worker-Container ganz entfernt, meldet kein Alarm etwas, weil Prometheus ihn per DNS nicht mehr findet. Das ist eine bewusste Entscheidung (E-053). In Phase 8 übernimmt das ein externer Dienst über `Worker__PushUrl`, der auch einen Ausfall des ganzen Servers bemerkt.

## E-057 · Restore-Test im Smoke-Test mit echten Daten und Vergleich Tabelle für Tabelle (7.8)
**Entscheidungen:**
- **Echte Daten statt leerer Tabellen:**
  - Der Smoke-Test meldet sich über die Website an, wie ein Browser über Caddy mit HTTPS, Formular-Token, Cookie und Mindestausfüllzeit.
  - Dazu kommt eine Zeile im Worker-Schema.
  - Nebenbei ist damit die Anmeldung im produktionsnahen Stack geprüft, das fehlte bisher.
- **Vergleich:**
  - Das neueste Backup wird mit `scripts/restore.sh` in neue Datenbanken eingespielt (`<db>_restore_check`).
  - Danach wird jede Tabelle mit Original verglichen: Anzahl Zeilen und eine Prüfsumme über den ganzen Inhalt (`md5` über alle Zeilen, sortiert).
  - Während Backup und Vergleich ist web gestoppt, sonst ändert der Mail-Ausgang laufend Zeilen.
- **Echte Wiederherstellung:** `restore.sh` spielt `pubpot` an Ort und Stelle zurück, stoppt und startet web dabei. Danach muss die Website über Caddy bereit sein und die Anmeldung noch da.
- **Anleitung für den Test von Hand** in der README: Restore in `pubpot_restore_test`, vergleichen, aufräumen.
- **Datenschutzerklärung:**
  - Aufbewahrung in Backups ergänzt: 7 Tage täglich, 4 Wochen wöchentlich, also spätestens nach 4 Wochen auch dort gelöscht.
  - Protokolle: kein Zugriffsprotokoll, 50 MB pro Dienst.
  - Offen und als TODO markiert (anwaltlich prüfen, steht in der Checkliste): Wie werden Löschanfragen seit dem Backup nach einer Wiederherstellung erneut umgesetzt?

**Gefunden:** Unter Git Bash schreibt Windows `/scripts/backup.sh` in `C:/Program Files/Git/scripts/…` um, wenn es als Argument an `docker compose exec` geht. Der Backup-Container hat jetzt `working_dir: /scripts`, alle Aufrufe lauten `sh backup.sh …` und funktionieren so in jeder Shell.

## E-056 · Backups mit pg_dump im eigenen Dienst, geprüft vor dem Zählen, Löschen nur nach Erfolg (7.7)
**Entscheidungen:**
- **Dienst `backup`** im Postgres-Image (`pg_dump` und `psql` sind dabei, kein eigenes Image). Er läuft immer mit, nicht nur mit einem Profil.
  - Beim Start sichert er sofort, falls kein Backup der letzten 24 h existiert. Danach jede Nacht um `BACKUP_TIME` (03:00, Europe/Berlin).
  - Ein einfaches Shell-Skript mit `sleep` bis zur nächsten Uhrzeit ersetzt cron. Das ist eine Abhängigkeit weniger und läuft auch schreibgeschützt.
- **Format:**
  - Pro Datenbank ein `pg_dump` im Custom-Format: komprimiert, mit `pg_restore` auch teilweise einspielbar.
  - Dazu `pg_dumpall --roles-only` (Benutzer und Passwort-Hashes). Das darf nur der Superuser.
- **Gültig ist ein Backup erst nach Prüfung:** Es wird in eine `.tmp`-Datei geschrieben, `pg_restore --list` muss das Archiv lesen können, dann wird es umbenannt. Eine halbe Datei zählt nie.
- **Aufbewahrung:** `daily/` 7 Tage, `weekly/` (Kopie am Sonntag) 4 Wochen. Gelöscht wird **nur nach einem erfolgreichen Lauf**. Fallen Backups eine Woche lang aus, sind die alten also noch da, und der Alarm meldet es.
- **Rechte:** Dateien nur für den Eigentümer lesbar (`umask 077`), denn Backups enthalten personenbezogene Daten. `BACKUP_DIR` steht in `.gitignore`.
- **Messwerte** für die Alarme aus 7.6 schreibt das Skript als Textdatei, der node-exporter liest sie (Textfile-Collector, gemeinsames Volume):
  - `pubpot_backup_last_run_success`
  - `pubpot_backup_last_success_timestamp_seconds`
  - `pubpot_backup_last_size_bytes`

  Sie werden aus dem Zustand auf der Platte berechnet und stimmen deshalb auch nach einem Neustart.
- **Wiederherstellen:** `scripts/restore.sh <Datei> [Datenbank]`.
  - Es fragt nach und stoppt nur die Dienste, die die Datenbank benutzen (web bzw. worker).
  - Die Datenbank wird gelöscht und mit dem richtigen Eigentümer neu angelegt, `REVOKE … FROM PUBLIC` wie beim ersten Start.
  - Danach `pg_restore`, dann laufen die Dienste wieder.
  - Mit anderem Zielnamen (z. B. `pubpot_restore_test`) lässt sich ein Backup prüfen, ohne die echte Datenbank anzufassen.
- **Smoke-Test:** Beide Datenbanken und die Rollen sind gesichert, die Messwerte kommen in Prometheus an. Der Test-Ordner wird danach über den Container gelöscht, weil die Dateien dort root gehören.

**Noch nicht hier:** Die Kopie auf einen anderen Rechner kommt in Phase 8. Ein Backup auf derselben Platte schützt vor Bedienfehlern und kaputten Updates, nicht vor dem Verlust des Servers.

## E-055 · Alarme: Regeln mit Unit-Tests, Alertmanager über die SMTP-Werte der Website (7.6)
**Entscheidungen:**
- **Elf Regeln** in `deploy/monitoring/prometheus/rules/alerts.yml`, jede mit deutscher Zusammenfassung und dem ersten Befehl zur Fehlersuche:
  - Website von außen nicht erreichbar (2 min)
  - App intern nicht erreichbar (2 min)
  - Fehlerquote über 5 % (5 min, erst ab 10 Anfragen in 5 min, sonst wäre 1 Fehler bei 2 Anfragen schon „50 %“)
  - Zertifikat unter 14 Tagen (nur `tls="public"`)
  - Worker 15 min ohne vollständige Runde (nicht nach geplantem Ende)
  - Worker nicht erreichbar
  - Festplatte über 80 % (10 min)
  - Monitoring-Dienst aus
  - Backup fehlgeschlagen, älter als 26 h oder ohne Messwerte
- **Unit-Tests** (`tests/alerts_test.yml`, `promtool test rules`, 15 Fälle) in `check.sh`, also auch in der CI. Jede Regel wird geprüft, ob sie nach der richtigen Zeit feuert und ob sie in den Fällen stumm bleibt, in denen sie es soll: wenig Verkehr, 1 % Fehler, lokales Zertifikat, geplantes Worker-Ende, tmpfs, 70 % Belegung.
- **Alertmanager** nutzt die SMTP-Werte der Website (`Smtp__*`). Empfänger ist `ALERT_EMAIL`, sonst `Notifications__Email`. Ohne Empfänger sind die Alarme nur in den Oberflächen sichtbar (Hinweis im Log).
- **`start.sh`** setzt die Werte ein, weil auch Alertmanager keine Umgebungsvariablen liest. Die Werte werden auf erlaubte Zeichen geprüft. Das Passwort landet in einer eigenen Datei (`umask 077`), nie in der Konfiguration. Sonderzeichen müssen deshalb nicht maskiert werden.
- **Mails:**
  - Betreff `[PubPot] Alarm: …` bzw. `Behoben: …`, Text mit Zusammenfassung, Hinweis und Startzeit.
  - Gleiche Alarme werden gebündelt, eine Wiederholung kommt alle 4 h.
  - Ist die App aus, unterdrückt das die zusätzliche Mail „Website von außen nicht erreichbar“.
- **Prüfungen:**
  - `amtool check-config` in `check.sh`, ohne Empfänger und mit SMTP-Anmeldung.
  - Smoke-Test: Regeln geladen, Alertmanager verbunden, im gesunden Stack feuert kein Alarm.
  - Von Hand: Test-Alarm über Alertmanager kam in Mailpit an, korrekt als UTF-8.

## E-054 · Blackbox-Exporter prüft über Caddy mit der echten Domain, eigenes Netz `probe`, Domain per Startskript (7.5)
**Entscheidungen:**
- **Drei Prüfungen alle 30 s:** `/health/ready` (App und Datenbank), `/de` (Startseite) und `http://` → 308 auf `https://`. Die Antwort muss von der App kommen (Text „Healthy“ bzw. „PubPot“). Eine leere Antwort von Caddy reicht nicht.
- **Ziel ist der Container `caddy`,** mit der Domain als Host-Header und TLS-Name (SNI, Parameter `hostname`). Geprüft wird damit, was Besucher bekommen: Caddy-Konfiguration, Zertifikat, Weiterleitung und App. Nicht geprüft werden DNS und Firewall. Das übernimmt in Phase 8 ein externer Dienst, der auch einen Ausfall des ganzen Servers bemerkt.
- **Zertifikat:**
  - Mit echter Domain prüft der Exporter vollständig, samt Ablaufdatum (`probe_ssl_earliest_cert_expiry`).
  - Lokal (`localhost`) stammt das Zertifikat von Caddys eigener Zertifizierungsstelle. HTTPS muss funktionieren, die Kette wird nicht geprüft.
  - Die Ziele tragen das Label `tls="local|public"`. Der Ablauf-Alarm (7.6) gilt nur für `public`, weil Caddy lokal Zertifikate mit wenigen Stunden Laufzeit ausstellt.
- **Eigenes Netz `probe`** nur für Blackbox und Caddy. `edge` bleibt Caddy und web vorbehalten (E-038). Über `probe` erreicht Caddy nichts anderes.
- **Domain per `start.sh`:** Prometheus liest keine Umgebungsvariablen in seiner Konfiguration. Das Skript setzt `SITE_DOMAIN` ein, prüft die Domain auf erlaubte Zeichen und schreibt nach `/tmp`. `check.sh` prüft die Konfiguration über dasselbe Skript, einmal mit `localhost` und einmal mit einer echten Domain.
- **Dashboard:** neue Kacheln „Website von außen“ (alle drei Prüfungen), „App (intern)“ und „Zertifikat gültig noch“.

## E-053 · Monitoring-Stack im Profil `monitoring`: Konfiguration als Dateien, Oberflächen nur lokal (7.4)
**Entscheidungen:**
- **Vier Dienste im Profil `monitoring`:**
  - Prometheus v3 mit 30 Tagen und höchstens 2 GB Speicher
  - Grafana 13
  - node-exporter für Server-Werte
  - cAdvisor für CPU und RAM pro Container

  Alle Images haben eine feste Version, Dependabot hält sie aktuell.
- **Ports nur auf `127.0.0.1`** (9090, 3000), auch auf dem Server. Dort geht der Zugang per SSH-Tunnel (F-009).
- **Alles als Datei im Repo** (`deploy/monitoring/`):
  - Prometheus-Ziele
  - Grafana-Datenquelle
  - Start-Dashboard: 16 Panels für Website, Anmeldungen, Mails, Worker, Container und Server

  Änderungen in der Grafana-Oberfläche werden nicht gespeichert: Dashboard als JSON exportieren und die Datei ersetzen.
- **Worker per DNS-Erkennung:** Läuft er nicht (Profil `worker` aus), gibt es kein Ziel statt eines dauerhaft „roten“.
- **Grafana:**
  - Ohne `GRAFANA_ADMIN_PASSWORD` startet es nicht, statt still mit admin/admin zu laufen. `:?` in Compose geht hier nicht: Das prüft Compose auch für ausgeschaltete Profile.
  - Keine Verbindungen nach außen: keine Statistik, kein Update-Check, kein News-Feed, keine Plugin-Downloads.
- **Härtung:** Prometheus und Grafana schreibgeschützt (`x-hardening`) mit eigenem Volume. cAdvisor braucht `privileged` und Lesezugriff auf Docker. Er hat keinen Port nach außen und übernimmt nur das Label mit dem Dienstnamen.
- **Festplatte:** Gemessen wird `/` oder `/var/lib`, der kritischere Wert zählt. Auf dem Server liegen die Docker-Daten meist auf `/`, unter Docker Desktop auf `/var/lib`.
- **Prüfungen:**
  - `promtool check config` in `check.sh`.
  - Der Smoke-Test startet den Stack mit Monitoring und prüft dreierlei: Prometheus erreicht alle Ziele, Grafana hat Datenquelle und Dashboard, und jede Dashboard-Abfrage ist gültiges PromQL, die wichtigen liefern Daten (`scripts/check-dashboard-queries.py`).

**Gefunden beim Smoke-Test:**
- Der Healthcheck der Datenbank lief über den lokalen Socket. Beim allerersten Start meldete er „gesund“, während Postgres nur kurz für die Init-Skripte lief, und `migrate` bekam „connection refused“. Jetzt prüft er über TCP.
- Docker Desktop lehnt `rslave` beim Einhängen von `/` ab. Ohne die Option geht es überall.

## E-052 · Metriken des Workers per HttpListener, Startzeit als Ausgangswert, Push-URL nur nach vollständigen Runden (7.3)
**Entscheidungen:**
- **`/metrics` per `OpenTelemetry.Exporter.Prometheus.HttpListener`** (Vorschau wie in E-049) auf Port 9464. Der Worker bleibt ein schlanker Hintergrunddienst ohne Webserver und ohne ASP.NET im Image. Erreichbar ist der Port nur im internen Docker-Netz.
- **Messwerte:**
  - `pubpot_worker_rounds_total{result}` mit `complete`, `incomplete` oder `failed`
  - `pubpot_worker_last_round_streams`
  - `pubpot_worker_last_complete_round_time_seconds`
  - `pubpot_worker_finished`
  - dazu Laufzeit und HttpClient
- **Startzeit als Ausgangswert** für „letzte vollständige Runde“. Der Alarm in 7.6 kann dann einfach rechnen: `time() - … > 15 Minuten`. Er schlägt auch an, wenn seit dem Start keine einzige Runde vollständig war.
- **`pubpot_worker_finished = 1`**, wenn `Worker__StopAfterHours` erreicht ist. Der Worker fragt dann absichtlich nichts mehr ab, und der Alarm soll das nicht als Fehler melden.
- **Push-URL (`Worker__PushUrl`):**
  - Sie wird nur nach vollständigen Runden aufgerufen (E-036), mit eigenem HttpClient und 10 s Timeout.
  - Fehler werden geloggt, stoppen den Worker aber nicht.
  - Die URL ist ein Geheimnis und steht nie im Log (Test).

**Gefunden:** Der Exporter akzeptiert `*` nicht mehr als Hostnamen, weil er intern eine URI baut, und der Worker startete im Container nicht. Lösung: erst mit `localhost` anlegen, dann im `ConfigureHttpListener`-Haken auf `http://*:9464/` umstellen. Der Smoke-Test startet seitdem das echte Worker-Image ohne Netz (kein Twitch, keine Datenbank) und fragt `/metrics` ab.

## E-051 · Metriken der Website: eingebaute .NET-Messwerte, eigene Zähler, eigener Port mit Prüfung auf den echten Port (7.2)
**Entscheidungen:**
- **OpenTelemetry nur als Sammler und Exporter** (`OpenTelemetry.Extensions.Hosting`, `…Exporter.Prometheus.AspNetCore`). Die Messwerte selbst sind in .NET 10 eingebaut: Anfragen und Antwortzeiten, Kestrel, Rate-Limiting, Ausnahmen, Laufzeit (Speicher, GC, Threads, CPU) und ausgehende HTTP-Aufrufe. Dafür braucht es keine weiteren Instrumentierungs-Pakete.
- **Eigene Zähler** (`Monitoring/PubPotMetrics.cs`, Meter `PubPot.Web`):
  - `pubpot_signups_total{kind}` und `pubpot_signups_confirmed_total{kind}`
  - `pubpot_signups_spam_total{reason}`
  - `pubpot_mails_sent_total` und `pubpot_mails_failed_total`
  - `pubpot_cleanup_deleted_total{type}`

  Labels haben nur feste Werte, nie E-Mail, IP oder IDs.
- **`/metrics` nur auf Port 9464.** Kestrel lauscht im Container auf 8080 und 9464 (`ASPNETCORE_HTTP_PORTS`). Caddy leitet nur an 8080 weiter. Entscheidend ist der **Port der Verbindung** (`Connection.LocalPort`), **nicht der Host-Header**: Den kann jeder Besucher über Caddy frei setzen. Auf 9464 gibt es nur `/metrics`, alles andere ist 404. Die Abfragen zählen nicht als Anfragen der Website.
- **Tests:**
  - Port-Trennung, gefälschter Host-Header und Prometheus-Format.
  - Die Zähler werden direkt an den Instrumenten gemessen (`MetricCollector`).
  - Der Smoke-Test prüft den echten Weg im Container: von außen nicht erreichbar, im Docker-Netz schon.

**Warum:**
- Prometheus holt die Werte ab („Pull“, E-049) und merkt dadurch sofort, wenn die App nicht antwortet.
- Ein eigener Port ist einfacher und sicherer als ein Login für `/metrics`.

**Gefunden:** Im Testlauf laufen mehrere Test-Apps im selben Prozess. OpenTelemetry fasst gleichnamige Zähler zusammen, und endet eine Test-App, verschwindet die gemeinsame Reihe. Deshalb messen die Tests die Zähler direkt. In Produktion läuft nur eine App pro Prozess.

## E-050 · JSON-Logs mit dem eingebauten Formatter, Log-Rotation, Test gegen personenbezogene Daten (7.1)
**Entscheidungen:**
- **Eingebauter JSON-Formatter von .NET** (`Logging:Console:FormatterName = json` in `appsettings.json`) statt Serilog. Er schreibt eine Zeile pro Eintrag: Zeit in UTC (`…Z`), Level, Kategorie, fertige Nachricht und jedes Feld einzeln unter `State`, z. B. `SignupId`. Ein Stacktrace bleibt eine Zeile und zerfällt nicht in viele. Bei `dotnet run` (Development) bleibt die lesbare Ausgabe.
- **Keine Scopes im Log.** ASP.NET Core hängt sonst Anfragepfad und Verbindungs-ID an jeden Eintrag.
- **Log-Rotation in Compose** (`x-logging`): Docker schreibt Logs sonst ohne Grenze weiter, bis die Platte voll ist. Höchstens 5 × 10 MB pro Container.
- **Test `LogPrivacyTests`** spielt den ganzen Ablauf durch:
  - Anmeldungen, Zusammenführen, Bot und Mailausfall
  - Bestätigen
  - Admin: Fehlversuch, Login, Ändern, Export, Löschen, Logout
  - Aufräum-Jobs

  Danach prüft er, dass keine E-Mail-Adresse, kein Name, kein Kanal, keine IP, kein Token, kein Passwort, kein Cookie und keine Admin-Notiz im Log steht. Gegenprobe: Mit absichtlich eingebauter E-Mail-Adresse schlägt er fehl. Der Smoke-Test prüft zusätzlich, dass im Container jede Zeile JSON ist.

**Warum:**
- JSON lässt sich später ohne Umbau maschinell auswerten (Filtern, Zählen, z. B. mit `jq` oder einem Log-Dienst).
- Der eingebaute Formatter braucht kein zusätzliches Paket.
- Der Test schützt vor dem typischen Fehler, beim Debuggen „nur kurz“ die E-Mail mitzuloggen.

**Gut zu wissen:** Die Log-Stufe `Microsoft.AspNetCore` bleibt auf `Warning`. Auf `Information` würde ASP.NET Core jede URL samt Bestätigungs-Token schreiben.

## E-008 · Privatsphäre im öffentlichen Repo
**Entscheidung (F-011):** Die Commits laufen über die anonyme GitHub-Adresse, `docs/AUFTRAG.md` bleibt nur lokal (`.gitignore`).
**Lernpunkt:** Die Git-Historie umzuschreiben (`git filter-branch` bzw. `git filter-repo`) ist nur unbedenklich, **solange noch nichts gepusht ist**. Danach hätten andere Kopien die alte Historie, und Daten, die einmal veröffentlicht sind, muss man als öffentlich betrachten.
