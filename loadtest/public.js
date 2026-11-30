// Lasttest der öffentlichen Seiten (Schritt 12.1, E-080). Start über ./scripts/loadtest.sh, nicht direkt.
//
// Jeder virtuelle Nutzer (VU) verhält sich wie ein Besucher mit Browser:
//   Startseite (meist Deutsch) → kurz lesen → oft eine Anmeldeseite → manchmal ein Rechtstext.
// CSS, Schriften, Skript und Favicon lädt er beim ersten Besuch, danach kommen sie aus seinem "Cache".
// Formulare werden nie abgeschickt: Das legte echte Anmeldungen an und träfe nur das Limit pro IP (E-022).
//
// Ziel ist fest https://localhost. k6 läuft im Netzwerk des Caddy-Containers, dort ist das Caddy selbst.

import http from 'k6/http';
import { check, sleep } from 'k6';
import { parseHTML } from 'k6/html';

const BASE = 'https://localhost';
const SCENARIO = __ENV.SCENARIO || 'smoke';
const USERS = parseInt(__ENV.USERS || '50', 10);
// Ohne --dauer: smoke 30 s, last 3 Minuten halten, spitze 30 s Spitze.
const DURATION = __ENV.DURATION || (SCENARIO === 'last' ? '3m' : '30s');

function scenario() {
  switch (SCENARIO) {
    case 'smoke':
      // Ein Nutzer: Antwortet alles? Kein Belastungstest.
      return { vus: 1, duration: DURATION };
    case 'last':
      // Langsam hoch, halten, wieder runter. Zeigt, wie sich die App bei gleichmäßiger Last verhält.
      return { stages: [{ duration: '1m', target: USERS }, { duration: DURATION, target: USERS }, { duration: '30s', target: 0 }] };
    case 'spitze':
      // Plötzlich viermal so viele Nutzer, z. B. wenn ein großer Streamer den Link zeigt.
      return {
        stages: [
          { duration: '10s', target: USERS },
          { duration: '20s', target: USERS },
          { duration: '5s', target: USERS * 4 },
          { duration: DURATION, target: USERS * 4 },
          { duration: '5s', target: USERS },
          { duration: '20s', target: USERS },
          { duration: '10s', target: 0 },
        ],
      };
    default:
      throw new Error(`Unbekanntes Szenario: ${SCENARIO}`);
  }
}

export const options = {
  ...scenario(),
  // Caddy stellt lokal ein Zertifikat seiner eigenen Zertifizierungsstelle aus (E-038).
  insecureSkipTLSVerify: true,
  userAgent: 'PubPot-Lasttest/1.0 (k6)',
  thresholds: {
    // 95 % der Antworten unter 300 ms (E-080), unter 1 % Fehler, fast jede Prüfung bestanden.
    http_req_duration: ['p(95)<300'],
    http_req_failed: ['rate<0.01'],
    checks: ['rate>0.99'],
    // Seiten (HTML) einzeln, damit man sieht, welche langsam wird. Ohne Grenzwert erscheinen sie nicht in der Übersicht.
    'http_req_duration{kind:page}': ['p(95)<300'],
    'http_req_duration{kind:asset}': ['p(95)<300'],
  },
  summaryTrendStats: ['avg', 'med', 'p(90)', 'p(95)', 'p(99)', 'max'],
};

const headers = { Accept: 'text/html,application/xhtml+xml', 'Accept-Language': 'de-DE,de;q=0.9,en;q=0.8' };

// Pro VU: Wurden CSS, Schriften usw. schon geladen? (Jeder VU hat sein eigenes Modul, also seinen eigenen Wert.)
let assetsLoaded = false;

function page(path, name) {
  const response = http.get(`${BASE}${path}`, { headers, tags: { kind: 'page', name } });
  check(response, {
    [`${name}: Status 200`]: (r) => r.status === 200,
    [`${name}: Seite von PubPot`]: (r) => typeof r.body === 'string' && r.body.includes('PubPot'),
  });
  if (!assetsLoaded && response.status === 200) {
    loadAssets(response.body);
  }
  return response;
}

/** Alles, was ein Browser zur Seite nachlädt: Stylesheet, vorgeladene Schriften, Skripte, Favicon. */
function loadAssets(html) {
  const doc = parseHTML(html);
  const urls = new Set();
  doc.find('link[rel="stylesheet"], link[rel="preload"], link[rel="icon"]').each((_, el) => urls.add(el.attributes().href.value));
  doc.find('script[src]').each((_, el) => urls.add(el.attributes().src.value));
  const requests = [...urls].filter((u) => u.startsWith('/')).map((u) => ['GET', `${BASE}${u}`, null, { tags: { kind: 'asset', name: 'asset' } }]);
  for (const r of http.batch(requests)) {
    check(r, { 'Datei: Status 200': (res) => res.status === 200 });
  }
  assetsLoaded = true;
}

/** Lesezeit zwischen zwei Seiten, wie bei einem Menschen. */
function think(min, max) {
  sleep(min + Math.random() * (max - min));
}

export default function () {
  const english = Math.random() < 0.2;
  page(english ? '/en' : '/de', english ? 'start_en' : 'start_de');
  think(1, 3);

  if (Math.random() < 0.6) {
    const developer = Math.random() < 0.4;
    page(`/${english ? 'en' : 'de'}/signup/${developer ? 'developer' : 'creator'}`, developer ? 'signup_developer' : 'signup_creator');
    think(2, 5);
  }

  if (Math.random() < 0.15) {
    const privacy = Math.random() < 0.5;
    page(`/${english ? 'en' : 'de'}/legal/${privacy ? 'privacy' : 'imprint'}`, privacy ? 'privacy' : 'imprint');
    think(1, 3);
  }
}
