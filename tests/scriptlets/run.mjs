// Pruebas de comportamiento de los scriptlets: se ejecutan en un contexto vm aislado con fetch/XHR/temporizadores simulados.
// Uso: node run.mjs   (código de salida 0 si todo pasa)
import fs from 'node:fs';
import path from 'node:path';
import vm from 'node:vm';
import { fileURLToPath } from 'node:url';

const dir = path.join(path.dirname(fileURLToPath(import.meta.url)), '../../src/NovaExplorer.Core/AdBlock/Scriptlets');
const common = fs.readFileSync(path.join(dir, '_common.js'), 'utf8');
let failed = 0, passed = 0;
const results = [];

// Igual que el motor: argumentos escapados para cadenas con comillas dobles; solo se sustituye la PRIMERA aparición.
function assemble(file, args) {
  let body = fs.readFileSync(path.join(dir, file + '.js'), 'utf8').replace('/*COMMON*/', common);
  args.forEach((a, i) => {
    const esc = String(a).replace(/\\/g, '\\\\').replace(/"/g, '\\"');
    body = body.replace(`{{${i + 1}}}`, () => esc);
  });
  return body;
}

function sandbox(extra = {}) {
  const timers = [];
  const sb = {
    console, URL, Promise, Response, Request, Headers, Event, Math, Date, JSON_: JSON,
    location: { href: 'https://www.example.com/watch', hostname: 'www.example.com' },
    document: { currentScript: null, jar: [], set cookie(v) { this.jar.push(v); }, get cookie() { return this.jar.join('; '); } },
    setTimeout(cb, ms) { timers.push({ cb, ms, kind: 'timeout' }); return timers.length; },
    setInterval(cb, ms) { timers.push({ cb, ms, kind: 'interval' }); return timers.length; },
    timers,
    ...extra,
  };
  sb.window = sb;
  sb.globalThis = sb;
  sb.eval = (s) => 'evaluated:' + s;
  sb.open = () => ({ real: true });
  sb.EventTarget = class { addEventListener(t, f) { (this.l ??= []).push([t, f]); } };
  vm.createContext(sb);
  return sb;
}

function run(sb, file, args) {
  new vm.Script(assemble(file, args), { filename: file }).runInContext(sb);
}

async function test(name, fn) {
  try { await fn(); passed++; results.push('  ok   ' + name); }
  catch (e) { failed++; results.push('  FAIL ' + name + '\n         ' + (e && e.message)); }
}
function eq(a, b, msg = '') { if (JSON.stringify(a) !== JSON.stringify(b)) throw new Error(`${msg} esperado ${JSON.stringify(b)} obtenido ${JSON.stringify(a)}`); }
const ev = (sb, code) => vm.runInContext(code, sb);

// ── 1. Sintaxis: todos los archivos compilan con y sin argumentos ──
for (const f of fs.readdirSync(dir).filter(f => f.endsWith('.js') && f !== '_common.js')) {
  await test('sintaxis ' + f, () => { new vm.Script(assemble(f.replace('.js', ''), []), { filename: f }); new vm.Script(assemble(f.replace('.js', ''), ['a"b\\c', "it's", 'x', 'y', 'z', 'w', 'v']), { filename: f }); });
}

// ── 2. set / trusted-set ──
await test('set: ytInitialPlayerResponse.adPlacements -> undefined al asignar el objeto después', () => {
  const sb = sandbox();
  run(sb, 'set-constant', ['ytInitialPlayerResponse.adPlacements', 'undefined']);
  ev(sb, 'window.ytInitialPlayerResponse = {adPlacements:[1,2], playerAds:[3], videoDetails:{id:"x"}}');
  eq(ev(sb, 'typeof window.ytInitialPlayerResponse.adPlacements'), 'undefined');
  eq(ev(sb, 'window.ytInitialPlayerResponse.videoDetails.id'), 'x');
});
await test('set: varias reglas sobre la misma raíz (YouTube) siguen activas todas', () => {
  const sb = sandbox();
  run(sb, 'set-constant', ['ytInitialPlayerResponse.adPlacements', 'undefined']);
  run(sb, 'set-constant', ['ytInitialPlayerResponse.adSlots', 'undefined']);
  run(sb, 'set-constant', ['ytInitialPlayerResponse.playerAds', 'undefined']);
  ev(sb, 'window.ytInitialPlayerResponse = {adPlacements:[1], adSlots:[2], playerAds:[3], videoDetails:{id:"v"}}');
  eq(ev(sb, '[typeof ytInitialPlayerResponse.adPlacements, typeof ytInitialPlayerResponse.adSlots, typeof ytInitialPlayerResponse.playerAds]'), ['undefined','undefined','undefined']);
  eq(ev(sb, 'ytInitialPlayerResponse.videoDetails.id'), 'v');
});
await test('set: raíz ya existente + reasignación posterior', () => {
  const sb = sandbox();
  run(sb, 'set-constant', ['cfg.ads', 'false']); run(sb, 'set-constant', ['cfg.tracking', 'false']);
  ev(sb, 'window.cfg = {ads:true, tracking:true, keep:1}');
  eq(ev(sb, '[cfg.ads, cfg.tracking, cfg.keep]'), [false, false, 1]);
  ev(sb, 'window.cfg = {ads:true, tracking:true, keep:2}');
  eq(ev(sb, '[cfg.ads, cfg.tracking, cfg.keep]'), [false, false, 2]);
});
await test('aopw + set sobre la misma raíz conviven', () => {
  const sb = sandbox();
  run(sb, 'set-constant', ['obj.a', 'true']); run(sb, 'abort-on-property-write', ['obj.b']);
  ev(sb, 'window.obj = {a:false, b:1}');
  eq(ev(sb, 'obj.a'), true);
  let threw = false; try { ev(sb, 'obj.b = 2'); } catch { threw = true; } eq(threw, true);
});
await test('set: valores noopFunc / true / número', () => {
  const sb = sandbox();
  run(sb, 'set-constant', ['a.b', 'noopFunc']); run(sb, 'set-constant', ['flag', 'true']); run(sb, 'set-constant', ['n', '42']);
  ev(sb, 'window.a={b:5}');
  eq(ev(sb, 'typeof a.b'), 'function'); eq(ev(sb, 'flag'), true); eq(ev(sb, 'n'), 42);
});
await test('set: valor desconocido no hace nada', () => {
  const sb = sandbox(); run(sb, 'set-constant', ['q', '{"x":1}']); ev(sb, 'window.q=7'); eq(ev(sb, 'q'), 7);
});
await test('trusted-set: valor JSON', () => {
  const sb = sandbox(); run(sb, 'trusted-set-constant', ['cfg.opts', '{"ads":false}']); ev(sb, 'window.cfg={opts:{ads:true}}');
  eq(ev(sb, 'cfg.opts'), { ads: false });
});

// ── 3. aopr / aopw / acs / aost ──
await test('aopr: leer lanza y window.onerror lo silencia', () => {
  const sb = sandbox(); run(sb, 'abort-on-property-read', ['adsBlocked']);
  let threw = false; try { ev(sb, 'adsBlocked'); } catch (e) { threw = true; eq(e.name, 'ReferenceError'); }
  eq(threw, true);
});
await test('aopw: escribir lanza, leer no', () => {
  const sb = sandbox(); ev(sb, 'window.foo=1'); run(sb, 'abort-on-property-write', ['foo']);
  eq(ev(sb, 'foo'), 1); let threw = false; try { ev(sb, 'window.foo=2'); } catch { threw = true; } eq(threw, true);
});
await test('aost: lanza si la pila contiene el texto', () => {
  const sb = sandbox(); run(sb, 'abort-on-stack-trace', ['tracked', 'runAdCheck']);
  ev(sb, 'function runAdCheck(){ return window.tracked; }');
  let threw = false; try { ev(sb, 'runAdCheck()'); } catch { threw = true; } eq(threw, true);
  eq(ev(sb, '(function other(){ try { return typeof window.tracked } catch(e){ return "threw" } })()') !== 'threw', true);
});

// ── 4. JSON.parse / json-prune ──
await test('json-prune: JSON.parse elimina rutas, con [] y *', () => {
  const sb = sandbox(); sb.JSON_ = null; run(sb, 'json-prune', ['playerResponse.adPlacements adSlots items.[].ad']);
  const o = ev(sb, 'JSON.parse(\'{"playerResponse":{"adPlacements":[1],"k":1},"adSlots":[2],"items":[{"ad":1,"t":"a"},{"t":"b"}]}\')');
  eq(o, { playerResponse: { k: 1 }, items: [{ t: 'a' }, { t: 'b' }] });
});
await test('json-prune: con "necesita" solo actúa si existe', () => {
  const sb = sandbox(); run(sb, 'json-prune', ['ad', 'must']);
  eq(ev(sb, 'JSON.parse(\'{"ad":1,"x":1}\')'), { ad: 1, x: 1 });
  eq(ev(sb, 'JSON.parse(\'{"ad":1,"must":1}\')'), { must: 1 });
});

// ── 5. fetch ──
const fakeFetch = (bodyByUrl) => (input) => {
  const u = typeof input === 'string' ? input : input.url;
  const k = Object.keys(bodyByUrl).find(k => u.includes(k));
  return Promise.resolve(new Response(k ? bodyByUrl[k] : '{}', { status: 200, headers: { 'content-type': 'application/json' } }));
};
await test('json-prune-fetch-response: solo en URL que coincide', async () => {
  const sb = sandbox({ fetch: fakeFetch({ '/player': '{"adPlacements":[1],"ok":1}', '/other': '{"adPlacements":[1],"ok":1}' }) });
  run(sb, 'json-prune-fetch-response', ['adPlacements playerAds', '', '/player']);
  const a = await ev(sb, 'fetch("https://www.example.com/player?x=1").then(r=>r.json())');
  const b = await ev(sb, 'fetch("https://www.example.com/other").then(r=>r.json())');
  eq(a, { ok: 1 }); eq(b, { adPlacements: [1], ok: 1 });
});
await test('trusted-rpfr: reemplaza texto en player? (estilo YouTube)', async () => {
  const sb = sandbox({ fetch: fakeFetch({ 'youtubei/v1/player': '{"adPlacements":[1],"adSlots":[2]}', 'next': '{"adPlacements":[1]}' }) });
  run(sb, 'trusted-replace-fetch-response', ['"adPlacements"', '"no_ads"', 'player?']);
  // la URL real de YouTube lleva "player?"
  const a = await ev(sb, 'fetch("https://www.youtube.com/youtubei/v1/player?prettyPrint=false").then(r=>r.text())');
  eq(a, '{"no_ads":[1],"adSlots":[2]}');
  const b = await ev(sb, 'fetch("https://www.youtube.com/youtubei/v1/next").then(r=>r.text())');
  eq(b, '{"adPlacements":[1]}');
});
await test('trusted-rpfr: regex con flags y grupos ($1)', async () => {
  const sb = sandbox({ fetch: fakeFetch({ '/player': '{"x":1,"adPlacements":[{"a":1}],"adSlots":[2],"y":2}' }) });
  run(sb, 'trusted-replace-fetch-response', ['/"adPlacements.*?("adSlots")/gms', '$1', '/player']);
  eq(await ev(sb, 'fetch("https://e.com/player").then(r=>r.text())'), '{"x":1,"adSlots":[2],"y":2}');
});
await test('no-fetch-if: bloquea por url y por método; el resto pasa', async () => {
  const sb = sandbox({ fetch: fakeFetch({ '/ads': 'REAL', '/api': 'REAL' }) });
  run(sb, 'no-fetch-if', ['/ads method:POST']);
  eq(await ev(sb, 'fetch("https://e.com/ads",{method:"POST"}).then(r=>r.text())'), '');
  eq(await ev(sb, 'fetch("https://e.com/ads").then(r=>r.text())'), 'REAL');
  eq(await ev(sb, 'fetch("https://e.com/api",{method:"POST"}).then(r=>r.text())'), 'REAL');
});
await test('no-fetch-if: responseBody emptyObj', async () => {
  const sb = sandbox({ fetch: fakeFetch({}) }); run(sb, 'no-fetch-if', ['/ads', 'emptyObj']);
  eq(await ev(sb, 'fetch("https://e.com/ads").then(r=>r.json())'), {});
});

// ── 6. XMLHttpRequest ──
function fakeXHR(responses) {
  return class XMLHttpRequest {
    constructor() { this.readyState = 0; this.listeners = {}; this.sent = false; }
    open(m, u) { this._u = u; }
    send() { this.sent = true; this.readyState = 4; this._r = Object.entries(responses).find(([k]) => this._u.includes(k))?.[1] ?? ''; }
    get response() { return this._r; }
    get responseText() { return this._r; }
    dispatchEvent(e) { (this.listeners[e.type] ?? []).forEach(f => f(e)); return true; }
  };
}
await test('trusted-replace-xhr-response: reemplaza solo en la URL elegida', () => {
  const sb = sandbox({ XMLHttpRequest: fakeXHR({ '/player': '{"adPlacements":[1],"k":1}', '/x': '{"adPlacements":[1]}' }) });
  run(sb, 'trusted-replace-xhr-response', ['"adPlacements"', '"no_ads"', '/player']);
  const r = ev(sb, '(function(){var x=new XMLHttpRequest();x.open("GET","https://e.com/player?a=1");x.send();return x.responseText})()');
  eq(r, '{"no_ads":[1],"k":1}');
  const r2 = ev(sb, '(function(){var x=new XMLHttpRequest();x.open("GET","https://e.com/x");x.send();return x.response})()');
  eq(r2, '{"adPlacements":[1]}');
});
await test('trusted-replace-xhr-response: regex de YouTube quita adPlacements', () => {
  const body = '{"responseContext":{},"adPlacements":[{"adPlacementRenderer":{"config":{"adPlacementConfig":{"kind":"AD_PLACEMENT_KIND_START"}}}}],"playerAds":[1],"videoDetails":{"videoId":"abc"}}';
  const sb = sandbox({ XMLHttpRequest: fakeXHR({ '/player': body }) });
  run(sb, 'trusted-replace-xhr-response', ['/"adPlacements.*?([A-Z]"\\}|"\\}{2,4})\\}\\],/', '', '/playlist\\?list=|\\/player(?:\\?.+)?$|watch\\?[tv]=/']);
  const r = ev(sb, '(function(){var x=new XMLHttpRequest();x.open("POST","https://www.youtube.com/youtubei/v1/player?prettyPrint=false");x.send();return x.responseText})()');
  eq(r.includes('adPlacements'), false, 'adPlacements sigue presente:'); eq(r.includes('videoDetails'), true);
  JSON.parse(r);
});
await test('json-prune-xhr-response: poda el JSON de la respuesta', () => {
  const sb = sandbox({ XMLHttpRequest: fakeXHR({ '/api': '{"ads":[1],"data":2}' }) });
  run(sb, 'json-prune-xhr-response', ['ads', '', '/api']);
  eq(JSON.parse(ev(sb, '(function(){var x=new XMLHttpRequest();x.open("GET","/api");x.send();return x.responseText})()')), { data: 2 });
});
await test('no-xhr-if: no envía y simula respuesta vacía', async () => {
  const X = fakeXHR({});
  const sb = sandbox({ XMLHttpRequest: X });
  run(sb, 'no-xhr-if', ['/stats/ads method:POST']);
  const x = ev(sb, '(function(){var x=new XMLHttpRequest();x.open("POST","https://e.com/stats/ads?x");var fired=0;x.addEventListener=0;x.send();return x})()');
  eq(x.sent, false); eq(x.readyState, 4); eq(x.status, 200);
  const y = ev(sb, '(function(){var x=new XMLHttpRequest();x.open("GET","https://e.com/ok");x.send();return x})()');
  eq(y.sent, true);
});

// ── 7. window.open, timers, listeners, eval ──
await test('nowoif: bloquea según patrón', () => {
  const sb = sandbox(); run(sb, 'no-window-open-if', ['/popunder']);
  eq(ev(sb, 'window.open("https://e.com/popunder?1")'), null);
  eq(ev(sb, 'window.open("https://e.com/ok").real'), true);
});
await test('nowoif: sin patrón bloquea todo; decoy devuelve objeto', () => {
  const sb = sandbox(); run(sb, 'no-window-open-if', ['', '', '', 'obj']);
  eq(ev(sb, 'typeof window.open("https://e.com").close'), 'function');
});
await test('nostif: neutraliza el callback que contiene el texto', () => {
  const sb = sandbox(); run(sb, 'no-setTimeout-if', ['adblockDetected']);
  ev(sb, 'setTimeout(function(){ adblockDetected(); }, 100); setTimeout(function(){ ok(); }, 100);');
  eq(sb.timers[0].cb.toString().includes('adblockDetected'), false); eq(sb.timers[1].cb.toString().includes('ok'), true);
});
await test('nostif: respeta el retardo indicado', () => {
  const sb = sandbox(); run(sb, 'no-setTimeout-if', ['bad', '500']);
  ev(sb, 'setTimeout(function(){bad()},500); setTimeout(function(){bad()},100);');
  eq(sb.timers[0].cb.toString().includes('bad'), false); eq(sb.timers[1].cb.toString().includes('bad'), true);
});
await test('nosiif: neutraliza setInterval', () => {
  const sb = sandbox(); run(sb, 'no-setInterval-if', ['/ad.?check/']);
  ev(sb, 'setInterval(function(){ adcheck() }, 10);'); eq(sb.timers[0].cb.toString().includes('adcheck'), false);
});
await test('nano-stb: reduce el retardo (estilo YouTube [native code] 17000 0.001)', () => {
  const sb = sandbox(); run(sb, 'nano-setTimeout-booster', ['[native code]', '17000', '0.001']);
  // un callback nativo (bound) se serializa como "function () { [native code] }"
  ev(sb, 'setTimeout(Function.prototype.bind.call(function(){}, null), 17000); setTimeout(function(){}, 17000);');
  eq(sb.timers[0].ms, 17);        // 17000 * 0.001 -> 17 ms
  eq(sb.timers[1].ms, 17000);     // no contiene [native code]
});
await test('nano-sib: boost por defecto 0.05 con retardo 1000', () => {
  const sb = sandbox(); run(sb, 'nano-setInterval-booster', ['tick']);
  ev(sb, 'setInterval(function(){tick()}, 1000); setInterval(function(){tick()}, 300);');
  eq(sb.timers[0].ms, 50); eq(sb.timers[1].ms, 300);
});
await test('aeld: no registra el listener que coincide', () => {
  const sb = sandbox(); run(sb, 'addEventListener-defuser', ['load', 'adblock']);
  const t = ev(sb, '(function(){var t=new EventTarget(); t.addEventListener("load",function(){adblock()}); t.addEventListener("load",function(){fine()}); t.addEventListener("click",function(){adblock()}); return t})()');
  eq(t.l.length, 2);
});
await test('noeval-if: bloquea eval con el texto', () => {
  const sb = sandbox(); run(sb, 'noeval-if', ['adblock']);
  eq(ev(sb, 'eval("var adblock=1")'), undefined); eq(ev(sb, 'eval("1+1")'), 'evaluated:1+1');
});
await test('noeval sin argumentos: bloquea todo', () => {
  const sb = sandbox(); run(sb, 'noeval-if', []); eq(ev(sb, 'eval("1+1")'), undefined);
});

// ── 8. cookies / storage ──
await test('set-cookie y trusted-set-cookie escriben la cookie', () => {
  const sb = sandbox(); run(sb, 'set-cookie', ['consent', 'yes', '/']); run(sb, 'trusted-set-cookie', ['SOCS', 'abc=', '3600', '/']);
  const c = sb.document.cookie; eq(c.includes('consent=yes'), true); eq(c.includes('SOCS=abc%3D'), true);
});
await test('set-local-storage-item', () => {
  const store = {}; const sb = sandbox({ localStorage: { setItem: (k, v) => { store[k] = v; } } });
  run(sb, 'set-local-storage-item', ['k', 'emptyStr']); run(sb, 'set-local-storage-item', ['k2', 'v2']);
  eq(store, { k: '', k2: 'v2' });
});

// ── 9. Argumentos con comillas/apóstrofos llegan intactos ──
await test('argumentos con " y \' y \\ se interpretan bien', () => {
  const sb = sandbox({ fetch: fakeFetch({ 'q': 'x"y' }) });
  run(sb, 'trusted-replace-fetch-response', ['x"y', "it's \\ ok", 'q']);
  return ev(sb, 'fetch("https://e.com/q").then(r=>r.text())').then(t => eq(t, "it's \\ ok"));
});

// ── 10. Propiedades añadidas a un prototipo no aparecen en for..in (regresión de Outlook) ──
for (const file of ['set-constant', 'trusted-set-constant']) {
  await test(file + ': Object.prototype.x no es enumerable', () => {
    const sb = sandbox();
    run(sb, file, ['Object.prototype.showNativeAdFormat', '0']);
    eq(ev(sb, '(function(){var out=[];for(var k in {a:1})out.push(k);return JSON.stringify(out);})()'), '["a"]');
    eq(ev(sb, '({}).showNativeAdFormat'), 0);
  });
}

console.log(results.join('\n'));
console.log(`\n${passed} correctas, ${failed} con error`);
process.exit(failed ? 1 : 0);
