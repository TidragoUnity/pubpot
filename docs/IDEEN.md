# Ideen für später (nach V1)

Hier sammle ich Ideen für die eigentliche Plattform. **Nichts davon ist geplant oder gebaut.** V1 ist nur die Landingpage mit Anmeldung (siehe [ROADMAP.md](ROADMAP.md)).

Wenn eine Idee dran ist, so vorgehen:
1. Den Abschnitt hier zu einem Entwurf ausarbeiten (Status 📝).
2. Offene Punkte als Rückfragen in [RUECKFRAGEN.md](RUECKFRAGEN.md) klären.
3. Die Idee als Phase in der Roadmap planen (Status 🗺️).

| Symbol | Bedeutung |
|---|---|
| 💡 | Idee, nur notiert |
| 📝 | Entwurf in Arbeit |
| 🗺️ | in der Roadmap geplant |
| ❌ | verworfen (mit Begründung) |

## Übersicht

| Nr | Idee | Status |
|---|---|---|
| I-01 | Creator sehen, wer ein Spiel noch bewirbt, und bilden Gruppen | 💡 (Daten dafür gibt es, siehe I-04) |
| I-02 | Entwickler legen ihre Pools zu einem Bündel zusammen | 💡 |
| I-03 | Steam-Keys direkt an Creator ausgeben | 🗺️ Phasen 13 bis 15 (E-085) |
| I-04 | Spielekatalog wie eine Steam-Seite, mit Teilnehmern und Pot-Größe | 📝 Entwurf im Admin-Bereich (Phase 8) |
| I-05 | Entwickler finden Mitstreiter: „Open to Contribute“ und Gesuche | 💡 |
| I-06 | Abnahmekurve: Viel Werbung von einer Person zählt weniger | 🗺️ Vergleich im Admin-Bereich (Phase 10) |
| I-07 | Reichweiten-Rechner: Was bringt ein Pot über eine ganze Kampagne? | 🗺️ im Admin-Bereich (Phase 11) |
| I-08 | Erfolgsmessung: Spieler auf Steam neben Zuschauern auf Twitch | 🗺️ im Admin-Bereich (Phase 11) |
| I-09 | Kennzeichnung „Werbung“ für Creator in Kampagnen | 💡 vor echten Kampagnen Pflicht |
| I-10 | „Dein Stand“: Creator sehen ihre Stufe und voraussichtlichen Einnahmen | 💡 vor echten Kampagnen |
| I-11 | Viewbot-Verdacht erkennen und im Admin-Bereich melden | 💡 vor echten Kampagnen |

**Mögliche Reihenfolge:** I-04 zuerst, denn ohne Spieleseiten gibt es nichts, worauf sich die anderen Ideen beziehen. Danach I-01 und I-03. I-02 ist rechtlich und beim Abrechnen am aufwendigsten, deshalb zuletzt.

---

## I-01 · Creator sehen, wer ein Spiel noch bewirbt 💡

**Idee:** Ein Streamer sieht, welche anderen Creator dasselbe Spiel bewerben. So können sich Gaming-Gruppen bilden, z. B. für gemeinsame Streams, Raids oder Turniere.

**Wozu:** Kleine Creator bekommen Kontakte und mehr Reichweite. Ein Spiel wirkt größer, wenn mehrere Creator gleichzeitig darüber sprechen.

**Erste Gedanken zur Umsetzung**
- Auf jeder Spieleseite (I-04) eine Liste „Diese Creator sind dabei“.
- Sichtbar ist nur, wer zugestimmt hat (Opt-in im Profil, jederzeit widerrufbar).
- Angezeigt werden nur Kanalname und Plattform, keine E-Mail-Adressen.
- Der Twitch-Worker sammelt schon Stream-Daten. Ob sich daraus ablesen lässt, wer ein Spiel gerade live spielt, ist zu prüfen.

**Offen / zu prüfen**
- Wie nehmen Creator Kontakt auf: über einen Link zum eigenen Kanal, ein eigenes Nachrichtensystem oder einen Discord-Server pro Spiel? Ein eigenes Nachrichtensystem bringt Pflichten mit, z. B. Moderation und Meldewege nach dem Digital Services Act (DSA).
- Datenschutz: Welche Profildaten dürfen öffentlich sein (DSGVO, Einwilligung)?

**Hängt ab von:** Creator-Konten, I-04.

---

## I-02 · Entwickler bündeln ihre Pools 💡

**Idee:** Mehrere Entwickler legen sich zusammen, damit der Pool größer wird. Wird eines der Spiele erfolgreich, bekommen alle etwas. Anders gesagt: Kauft jemand eines der Spiele, profitieren alle.

**Wozu:** Das Risiko verteilt sich, denn nicht jedes Spiel wird ein Erfolg. Für Creator ist ein Bündel attraktiver, weil der Pot größer und sicherer ist.

**Erste Gedanken zur Umsetzung**
- Ein „Bündel“ fasst mehrere Spiele mit einem gemeinsamen Pool zusammen.
- Jedes Spiel zahlt seinen Anteil wie bisher (z. B. 25 % für 3 Monate) in den gemeinsamen Topf.
- Creator, die ein Spiel des Bündels spielen, teilen sich den gemeinsamen Topf.

**Offen / zu prüfen**
- **Wer profitiert genau?** Zwei Lesarten:
  - (a) Nur die Creator profitieren vom gemeinsamen Topf.
  - (b) Auch die anderen Entwickler bekommen etwas vom erfolgreichen Spiel. Dann wäre es eine Art gegenseitige Absicherung.
  - Das ist zu entscheiden.
- Bei Lesart (b) zahlen Firmen untereinander Geld aus. Das braucht Verträge und eine steuerliche Prüfung. Zu klären ist auch, ob das als Versicherung oder als Glücksspiel gelten könnte. Vorher rechtlich beraten lassen.
- Wie wird fair aufgeteilt, wenn ein Spiel 90 % des Umsatzes bringt?
- Wer darf in ein Bündel (Genre, Größe, Launch-Zeitraum)?

**Hängt ab von:** Abrechnung des normalen Pools, I-04.

---

## I-03 · Steam-Keys direkt an Creator 🗺️

**Geplant als Phasen 13 bis 15** (E-085): Entwickler-Konto mit Steam-Login, Teilnahme der Creator, Key-Vault. Die Fragen unten sind dort beantwortet (Variante A, Key-Vorrat).

**Idee:** Ein Creator, der ein Spiel bewerben will, bekommt sofort einen Steam-Key, ohne beim Entwickler nachfragen zu müssen.

**Wozu:** Es gibt keine Wartezeit und keinen Mailverkehr. Entwickler müssen nicht jeden Creator einzeln prüfen.

**Erste Gedanken zur Umsetzung**
- Den Begriff „Generator“ nur mit Vorsicht verwenden: Soweit ich weiß, kann man Steam-Keys nicht über eine öffentliche API selbst erzeugen. Entwickler beantragen sie in Steamworks in Stapeln, für große Mengen mit Freigabe durch Valve. Das ist zu prüfen.
- **Variante A, Key-Vorrat:** Der Entwickler lädt eine Liste von Keys hoch. PubPot gibt jedem freigeschalteten Creator genau einen Key.
- **Variante B, Steam Curator Connect:** Darüber können Entwickler ein Spiel direkt an Kuratoren und Content Creator schicken, ganz ohne Keys. Ob und wie sich das anbinden lässt, ist zu prüfen.
- Keys sind wertvoll wie Passwörter:
  - Sie werden verschlüsselt gespeichert und erscheinen nie im Log.
  - Jede Ausgabe wird protokolliert.

**Offen / zu prüfen**
- **Missbrauch:** Key-Wiederverkäufer geben sich gern als Streamer aus. Ein Schutz wäre, Keys nur an verifizierte Kanäle auszugeben, z. B. mit Twitch-Login und einer Mindestzahl an Streams. Dazu ein Limit pro Zeitraum.
- Was passiert, wenn der Vorrat leer ist? Dann bekommt der Entwickler eine Benachrichtigung und der Creator eine Warteliste.
- Die Regeln von Steam zur Key-Weitergabe sind zu prüfen.

**Hängt ab von:** Creator-Konten mit Kanal-Verifizierung, I-04.

---

## I-04 · Spielekatalog mit Teilnehmern und Pot 📝

**Idee:** Eine Übersicht wie eine Steam-Seite zeigt alle aktuellen Spiele, für die man werben kann. Zu jedem Spiel gibt es ein kleines Kreisdiagramm, wie viele Creator schon dabei sind, und die Größe des Pots.

**Wozu:** Creator sehen auf einen Blick, wo sich Mitmachen lohnt. Entwickler sehen, wie viel Interesse ihr Spiel weckt.

**Erste Gedanken zur Umsetzung**
- **Katalog:** Kacheln mit Titelbild, Genre, Launch-Zeitraum und Anteil (z. B. 25 % für 3 Monate).
- **Spieleseite:** Beschreibung, Bilder vom Entwickler und ein Link zur Steam-Seite. Steam-Logos und das Steam-Design werden nicht nachgebaut (Markenrecht), nur das Prinzip.
- **Kreisdiagramm:**
  - Es zeigt belegte gegenüber freien Plätzen, falls es ein Limit gibt, oder die Anzahl der Teilnehmer.
  - Die Zahl steht immer auch als Text daneben (Barrierefreiheit).
  - Es wird mit eigenem SVG gezeichnet, ohne externe Bibliothek. So bleibt es mit der CSP verträglich.
- **Pot:**
  - Vor dem Launch wird eine Schätzung angezeigt, klar als Schätzung gekennzeichnet (wie das Rechenbeispiel auf der Landingpage).
  - Nach dem Launch werden echte Zahlen angezeigt.

**Offen / zu prüfen**
- Woher kommen die Umsatzzahlen? Entweder meldet der Entwickler sie selbst, oder sie kommen automatisch aus den Verkaufsdaten von Steamworks (Partner-API, zu prüfen).
- Wollen Entwickler ihren Umsatz öffentlich zeigen? Falls nicht, nur eine Spanne anzeigen, z. B. „Pot: 500 – 1.000 €“.
- Gibt es ein Limit an Creatorn pro Spiel? Je mehr Creator dabei sind, desto kleiner wird der Anteil für jeden.

**Hängt ab von:** Entwickler-Konten, Freigabe von Spielen durch den Admin.

**Gelernt aus dem Entwurf in Phase 8** (Katalog, Spieleseite und Creator-Vorschau im Admin-Bereich, E-065 bis E-067):
- **Steam liefert fast alles, was eine Spieleseite braucht:**
  - Name, Kurztext (Deutsch und Englisch), Genres, Release, Preis, Entwickler, Bewertungen, Titelbild und Screenshots.
  - Das alles kommt ohne Schlüssel und ohne Zutun des Entwicklers. Eine Entwickler-Anmeldung braucht also nur die Steam-App-ID.
  - Grenzen: Die Schnittstelle ist nicht offiziell dokumentiert und hat ein Limit. Steam liefert den formatierten Preis teils kaputt, deshalb rechnen wir aus den Cent-Werten.
- **Bilder gehören auf den eigenen Server.**
  - Das schützt die Besucher (keine IP-Adresse an Valve) und hält die CSP streng.
  - Pro Spiel sind das etwa 300 bis 550 KB (Titelbild und 4 Vorschaubilder).
  - Öffentlich nur mit Zustimmung des Entwicklers: Die Bilder sind sein Material.
- **Spiel und Twitch passen nicht immer über den Namen zusammen.** CS2 heißt bei Twitch „Counter-Strike“.
  - Für die echte Plattform braucht es eine bestätigte Zuordnung, durch den Admin oder den Entwickler.
  - Twitch kennt zu Kategorien auch eine IGDB-ID. Das wäre ein Weg ohne Namen, noch zu prüfen.
- **Zuschauerzahlen pro Spiel und Kanal sind echt verfügbar** (Worker). Damit lässt sich sagen:
  - wer ein Spiel wirklich streamt (Grundlage für I-01),
  - wie groß der Anteil eines Creators an einem Spiel ist (Grundlage für die Verteilung des Pots).
  - Offen: Der Worker sieht nur, was er abfragt (Sprachen, Abstand). Für eine Abrechnung müssten Streams lückenloser erfasst werden, oder die Abrechnung nimmt die Proben bewusst als Maß.
- **Verteilung nach Zuschauerstunden ist leicht zu erklären und zu rechnen.** Für den Entwurf: Pot × Anteil der Zuschauerstunden. Offen ist, ob kleine Kanäle damit fair wegkommen, etwa mit einem Mindestbetrag oder einer Deckelung großer Kanäle. Das ist eine Frage des Geschäftsmodells.
- **Beispielzahlen müssen auch auf Screenshots als Beispiel erkennbar sein:** Abzeichen „Beispiel“ und gestrichelter Rahmen haben sich bewährt.
- **Kreisdiagramm als SVG mit `stroke-dasharray`** funktioniert ohne Bibliothek und ohne Inline-Style (CSP). Die Zahl steht als Text daneben.
- **Nächste Fragen vor dem öffentlichen Katalog:**
  - Wer gibt ein Spiel frei?
  - Welche Zahlen will der Entwickler zeigen (Pot genau oder als Spanne)?
  - Gibt es ein Limit an Creatorn?
  - Rechtstexte, und ob Steam-Daten öffentlich gezeigt werden dürfen (Steam-Nutzungsbedingungen anwaltlich prüfen lassen).

---

## I-05 · Entwickler finden Mitstreiter 💡

**Idee:** Eine eigene Spalte „Freelance“. Entwickler melden sich als **„Open to Contribute“** an und geben an, was sie können. Teams sagen aktiv: **„Wir suchen XYZ.“**
- Profil: Fähigkeiten (Programmierung, Design, Grafik, Sound, Leveldesign …), bekannte Engines (Unity, Unreal, Godot …), Erfahrung.
- Gesuch eines Teams: welche Rolle, für welches Spiel, wie viel Zeit.
- Eventuell ein **eigener Pool** für Mitwirkende, ähnlich wie der Pot für Creator.

**Wozu:** Entwickler finden sich und bauen zusammen ein cooles Spiel. PubPot wird damit mehr als ein Werbekanal.

**Erste Gedanken zur Umsetzung**
- Entwickler brauchen dafür ein Konto. Bisher gibt es Login nur für Creator (Twitch). Möglich wären Login über GitHub, Steam oder Discord.
- Profile und Gesuche als Karten wie im Katalog, mit Filtern (Rolle, Engine, Sprache).
- Kontakt erst nach Zustimmung beider Seiten, ohne dass E-Mail-Adressen öffentlich sind.

**Offen / zu prüfen**
- Wie funktioniert ein Pool für Mitwirkende? Anteil am Umsatz braucht Verträge (Rechte am Code und an Grafiken, Steuern). Anwaltlich prüfen lassen.
- Wer prüft Profile und Gesuche (Spam, unseriöse Angebote)?
- Datenschutz: Profile sind personenbezogene Daten, öffentlich nur mit Zustimmung.

**Hängt ab von:** Entwickler-Konten.

---

## I-06 · Abnahmekurve: Viel Werbung von einer Person zählt weniger 🗺️

**Idee:** Gemessen wird wie bisher Stream-Stunden × Ø-Zuschauer (Zuschauerstunden). Aber nicht jede Stunde zählt gleich viel. Ein Creator, der ein Spiel sehr lange bewirbt, bekommt für die späten Stunden weniger. So lohnt es sich, dass **viele verschiedene** Creator ein Spiel zeigen, und das Spiel erreicht mehr Leute.

**Die Kurve (Vorschlag des Nutzers, 29.11.):**

| Stunde des Creators für dieses Spiel | Wert |
|---|---|
| 1 bis 5 (Einstieg) | 75 % |
| 6 bis 10 | 100 % |
| ab 11 | sinkt pro Stunde, z. B. 80 %, 70 %, 60 % … oder 5 % pro Stunde |

Beispiel, 20 Stunden mit gleich vielen Zuschauern:
- Ohne Kurve zählen 20 Stunden.
- Kurve A (ab Stunde 11: 80 %, 70 %, 60 % … mindestens 20 %): 3,75 + 5 + 3,3 (Stunden 11 bis 16) + 0,8 (Stunden 17 bis 20) = **12,85 Stunden** (64 %).
- Kurve B (ab Stunde 11: 95 %, 90 % … mindestens 50 %): 3,75 + 5 + 7,25 = **16 Stunden** (80 %).

**Erste Gedanken zur Umsetzung**
- Mit den Proben des Workers (alle 5 Minuten) lässt sich das genau rechnen: Jede Probe bekommt den Wert der Stunde, in der der Creator gerade ist (seine bisherige Zeit mit diesem Spiel zählt mit).
- Die Kurve als Tabelle in der Konfiguration, nicht im Code. So lässt sie sich ändern und vergleichen.
- Im Admin-Bereich beide Rechnungen nebeneinander zeigen (mit und ohne Kurve), um die Wirkung zu sehen. **Gebaut in 10.3** (E-072): Spieleseite im Admin-Katalog, Kurven A und B umschaltbar.

**Offen / zu prüfen**
- Wie tief fällt die Kurve? Ohne Untergrenze zählt ab einer Stelle nichts mehr.
- Läuft die Zählung über die ganze Kampagne, oder fängt sie jede Woche neu an?
- Bremst der Einstieg mit 75 % kleine Creator, die ein Spiel nur einmal kurz zeigen? Gewollt ist wohl eher, dass „einmal kurz reinschauen“ weniger zählt als ein richtiger Stream.
- Die Kurve muss für Creator vorher klar und einfach erklärt sein, sonst wirkt die Abrechnung willkürlich.

**Hängt ab von:** Kampagnen mit echtem Pot (I-04). Testen lässt es sich vorher mit den Worker-Daten im Admin-Bereich.

**Gelernt aus Phase 10** (Auswertung mit den Daten der Studie, „Counter-Strike“, die 20 Kanäle mit den meisten Zuschauerstunden, 3,5 Tage, E-073):

| Stunden des Kanals | Kurve A (streng) | Kurve B (sanft) |
|---|---|---|
| 16 bis 23 | −20 % bis +8 % | −9 % bis +5 % |
| 7 bis 11 | +19 % bis +38 % | +2 % bis +18 % |
| unter 6 | +7 % | **−8 %** |

Veränderung des Anteils am Pot gegenüber „ohne Kurve“.

- **Kurve A verschiebt deutlich:** Wer sehr lange streamt, verliert bis zu einem Fünftel. Am meisten gewinnt die Mitte (7 bis 11 Stunden).
- **Kurve B kann kleine Kanäle sogar benachteiligen.** Wer unter 5 Stunden bleibt, verliert 8 %. Der Grund: Der Einstieg mit 75 % trifft ihn voll, die Dauer-Streamer verlieren mit B aber kaum etwas. Wer kleine Kanäle stärken will, braucht einen Einstieg mit 100 % oder einen stärkeren Abfall.
- **Zuschauer schlagen Stunden:** Ein Kanal mit 16 Stunden gewinnt mit A sogar (+8 %), weil viele seiner Zuschauerstunden in die Stunden 6 bis 10 fallen. Die Kurve bremst Dauer-Werbung, macht aus einem kleinen Kanal aber keinen großen.
- **In einer echten Kampagne wirkt die Kurve viel stärker.** Hier sind es nur 3,5 Tage. In 3 Monaten liegen viele Kanäle weit über 17 Stunden, also auf der Untergrenze. Dann entscheidet vor allem die Untergrenze (20 % bei A, 50 % bei B) über die Verteilung. Das spricht dafür, die Zählung pro Woche neu zu beginnen oder die Untergrenze höher zu setzen.
- **Offen bleibt:** Einstieg 75 % ja oder nein, Untergrenze, Zählung pro Kampagne oder pro Woche. Die Werte lassen sich in `appsettings.json` ändern und auf der Spieleseite direkt vergleichen.

**Umgestellt in 10.5: Stufen nach Zuschauerstunden** (E-074). Die Tabelle oben gilt für die alte Kurve nach Stunden. Problem dort: Bei gleich vielen Stunden behält ein großer Kanal seinen Vorsprung. Jetzt zählen die ersten 100 Zuschauerstunden mit dem ersten Wert, die nächsten 100 mit dem zweiten usw., wie Steuerstufen. Gleiche Daten wie oben, Anteil am Pot:

| | ohne Kurve | Kurve A | Kurve B |
|---|---|---|---|
| Größter Kanal (19.650 Zuschauerstunden) | 26,6 % | 16,7 % | 22,9 % |
| Kanal mit 3.266 | 4,4 % | 5,3 % | 4,9 % |
| Kleinster (531) | 0,7 % | 1,4 % | 0,9 % |
| Die drei größten zusammen | 69 % | **44 %** | 60 % |

- Kurve A verteilt jetzt deutlich zu den kleineren Kanälen um. Kurve B ist dafür zu sanft.
- Die Stufe muss zur Größe des Spiels passen. Mit Stufe 500 hätten die drei größten bei A noch 57 %.
- Neue offene Frage: Stufe pro Kampagne festlegen, z. B. abhängig vom Pot oder von den erwarteten Zuschauerstunden.
- **Bestätigt mit dem Reichweiten-Rechner (11.3, E-078):** Über 30 Tage hochgerechnet verteilt Kurve A mit Stufe 100 kaum noch um (Top 3: 69 → 65 %). Mit Stufe 1.000 sind es 48 %, über 90 Tage braucht es eher 5.000. Die Stufe muss also mit der Dauer der Kampagne wachsen, oder die Zählung beginnt jede Woche neu.

---

## I-07 · Reichweiten-Rechner 🗺️

**Idee (Brainstorming 30.11.):** „Was bekomme ich für 2.000 €?“ Aus den Zuschauerzahlen der Kanäle, die mitmachen, wird hochgerechnet, was ein Pot über die ganze Kampagne bringt: Zuschauerstunden, Kosten pro 100 Zuschauerstunden und Einnahmen pro Creator.

**Wozu:** Entwickler sehen vor dem Start, was ihr Geld bringt. Das ist greifbarer als „Creator teilen sich den Pot“.

**Stand:** Gebaut in 11.3 (E-078), nur im Admin-Bereich mit den zugeschalteten Test-Creator. Später eventuell öffentlich auf der Seite für Entwickler.

**Gelernt aus Phase 11:**
- Hochgerechnet wird pro gemessener Stunde des Workers. Die Studie misst nur 37,7 von 79 Stunden (nachts Pausen). Pro Kalendertag wäre die Schätzung viel zu niedrig.
- Die Stufe der Abnahmekurve muss mit der Kampagnendauer wachsen (I-06, Tabelle in E-078).

**Offen:** Wie gut stimmt die Hochrechnung? Prüfen, sobald echte Kampagnen laufen. Vor einer öffentlichen Version: Unsicherheit zeigen (z. B. als Spanne statt einer Zahl).

---

## I-08 · Erfolgsmessung über Steam 🗺️

**Idee (Brainstorming 30.11.):** Neben den Zuschauern auf Twitch auch die Spieler auf Steam und die Zahl der Reviews mitschreiben. So sieht man, ob nach großen Streams mehr Leute spielen.

**Wozu:** Für Entwickler das stärkste Argument. Eine Kampagne soll Spieler bringen, nicht nur Zuschauer.

**Stand:** Gebaut in 11.1 und 11.2 (E-076, E-077), im Admin-Bereich. Die Website sammelt seit dem 30.11. alle 15 Minuten, solange sie läuft.

**Offen:** Ein Zusammenhang im Diagramm ist noch kein Beweis (Updates, Sales oder ein Festival wirken auch). Später eventuell Ereignisse wie „Sale“ oder „Update“ im Diagramm markieren.

---

## I-09 · Kennzeichnung „Werbung“ 💡

**Idee (Brainstorming 30.11.):** Bezahlte Werbung im Stream muss gekennzeichnet sein. PubPot lässt das beim Beitritt zu einer Kampagne bestätigen und gibt einen Hinweistext und ein Overlay-Bild mit.

**Offen:** Genaue Pflichten anwaltlich prüfen lassen. **Hängt ab von:** echten Kampagnen (I-04).

---

## I-10 · „Dein Stand“ für Creator 💡

**Idee (Brainstorming 30.11.):** In „Mein Bereich“ steht während einer Kampagne z. B. „Bisher 1.240 Zuschauerstunden, du bist in Stufe 13 (60 %), voraussichtlich 47 €“. Damit ist die Kurve für Creator nachvollziehbar (offener Punkt aus I-06).

**Hängt ab von:** echten Kampagnen (I-04).

---

## I-11 · Viewbot-Verdacht melden 💡

**Idee (Brainstorming 30.11.):** Unnatürliche Muster in den Proben finden, z. B. Sprünge von 50 auf 2.000 Zuschauer oder eine völlig flache Zuschauerkurve. Im Admin-Bereich als Warnung zeigen, nicht automatisch sperren.

**Wozu:** Sobald echtes Geld fließt, lohnt sich Betrug. **Hängt ab von:** echten Kampagnen (I-04).

---

## Vorlage für neue Ideen

```markdown
## I-0xx · Titel 💡

**Idee:** …
**Wozu:** …
**Erste Gedanken zur Umsetzung**
- …
**Offen / zu prüfen**
- …
**Hängt ab von:** …
```
