/** Generate one local-only IDE project. Preserve IDE-managed settings. */
import { mkdirSync, readFileSync, writeFileSync, existsSync, copyFileSync, statSync, rmSync, readdirSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { strict as assert } from 'node:assert';

import { createHash } from 'node:crypto';
import { parseArgs } from 'node:util';

const probeRoot = fileURLToPath(new URL('../Output/MiniGameProbe/', import.meta.url));
const { positionals, values: { packs, cdn, remote, portrait, output, 'app-id': appId = '', 'pack-mib': mib } } = parseArgs({
    allowPositionals: true, options: { portrait: { type: 'boolean' }, remote: { type: 'string' }, 'app-id': { type: 'string' }, output: { type: 'string' }, packs: { type: 'string' }, cdn: { type: 'string' }, 'pack-mib': { type: 'string' } }
});
const root = output ?? probeRoot;
if (output !== undefined) assert.ok(output && positionals.length === 2, 'Custom output requires a Web build');
const budget = Number(mib ?? 16) * 1024 * 1024;
assert.ok(Number.isSafeInteger(budget) && budget >= 0 && (mib === undefined || packs), 'Invalid --pack-mib');
const [platform, web] = positionals;
const platforms = JSON.parse(readFileSync(new URL('./Build/platforms.json', import.meta.url), 'utf8').replace(/^\uFEFF/, ''));
const hosts = {
    wechat: { api: 'wx', runtime: 'WXWebAssembly', workers: true, project: { compileType: 'game' }, game: {} },
    douyin: { api: 'tt', runtime: 'TTWebAssembly', workers: false, project: {}, game: { enableWebGL2: true } }
};
const spec = platforms[platform];
assert.ok(spec?.adapter === 'minigame' && Object.hasOwn(hosts, spec.host) && positionals.length <= 2
    && (!packs || web) && (!cdn || packs),
    'Usage: node Tools/minigame_probe.mjs WeChat|Douyin [web-directory [--packs directory [--pack-mib 16] [--cdn https://host/path]]]');
assert.ok(!appId || (output && /^[A-Za-z0-9_-]{1,80}$/.test(appId)), 'AppID requires a new build directory');
if (cdn) {
    const url = new URL(cdn);
    assert.ok((url.protocol === 'https:' || (url.protocol === 'http:' && url.hostname === '127.0.0.1'))
        && !url.username && !url.password && !url.search && !url.hash, 'Use an HTTPS CDN base or HTTP loopback');
}
const routes = {};
const packFile = packs ? join(packs, 'boot.pck') : web && join(web, 'index.pck');
const parts = new Map();
const digest = file => createHash('sha256').update(readFileSync(file)).digest('hex');
if (packs) {
    const index = JSON.parse(readFileSync(join(packs, 'packs.json'), 'utf8'));
    assert.equal(digest(packFile), index.bootstrap, 'Mismatched boot pack');
    for (const [path, { hash, size }] of Object.entries(index.routes)) {
        assert.ok(path.startsWith('res://') && /^[a-f0-9]{64}$/.test(hash));
        if (!parts.has(hash)) {
            const part = join(packs, 'cdn', hash + '.pck');
            assert.equal(digest(part), hash, 'Corrupt data pack');
            parts.set(hash, part);
        }
        assert.equal(statSync(parts.get(hash)).size, size);
        routes[path] = { hash, size };
    }
    assert.ok(parts.size, 'Empty pack manifest');
}
let source;
let packSize;
if (web) {
    packSize = statSync(packFile).size;
    assert.ok(packSize > 0 && statSync(join(web, 'index.wasm')).size > 0);
    const glue = readFileSync(join(web, 'index.js'), 'utf8');
    if (packs) assert.ok(glue.includes('Module["ddoveUnmount"]'), 'Rebuild Web template with web-unmount.patch');
    const end = glue.indexOf('// Export using a UMD style export');
    assert.ok(end > 0 && glue.includes('var Godot =') && glue.includes('Module["copyToFS"]'),
        'Expected a single-threaded, unminified Godot 4.8 Web template');
    // Use the Emscripten factory without the HTML loader. Mini games have no page icon or JS eval.
    let body = glue.slice(0, end);
    function replaceRange(start, next, replacement) {
        const left = body.indexOf(start);
        const right = body.indexOf(next, left);
        assert.ok(left >= 0 && right > left && body.lastIndexOf(start) === left, 'Unexpected Godot glue: ' + start);
        body = body.slice(0, left) + replacement + '\n' + body.slice(right);
    }
    replaceRange('function _godot_js_display_window_icon_set(', 'function _godot_js_display_window_size_get(',
        'function _godot_js_display_window_icon_set() {}');
    replaceRange('function _godot_js_eval(', 'var GodotFetch =', 'function _godot_js_eval() { return 0; }');
    // WASI ENOSYS. Never return fabricated bytes via random_get or the virtual /dev/urandom.
    const randomGet = 'var _random_get = (buffer, size) => randomFill(';
    const shader = 'source += UTF8Decoder.decode(slice);';
    assert.ok(body.includes(randomGet) && body.includes(shader), 'Unsupported Emscripten glue');
    body = body.replace(randomGet, 'var _random_get = (buffer, size) => !crypto ? 52 : randomFill(')
        .replace(shader, 'source += UTF8Decoder ? UTF8Decoder.decode(slice) : UTF8ToString(ptr, len);');
    source = `module.exports = function (env) {
const {window, document, navigator, performance, crypto, TextDecoder} = env;
const globalThis = env, process = undefined;
const WebAssembly = {RuntimeError: env.WebAssembly.RuntimeError || Error};
${body}
return Godot;
};
`;
}
const template = web
    ? readFileSync(new URL('../Framework/Adapters/LeanCLR.Godot/minigame.template.js', import.meta.url), 'utf8')
    : readFileSync(new URL('../Framework/Tests/Smoke/MiniGame/game.template.js', import.meta.url), 'utf8');
// (module (func (export "run") (result i32) i32.const 42))
const wasm = Buffer.from('0061736d010000000105016000017f030201000707010372756e00000a06010400412a0b', 'hex');
const { instance } = await WebAssembly.instantiate(wasm);
assert.equal(instance.exports.run(), 42);

function generate(host) {
    const { api, runtime, workers, project: projectOptions, game: gameOptions } = hosts[spec.host];
    const dir = join(root, host);
    if (output) assert.ok(!existsSync(dir), 'Custom output must be a new project');
    mkdirSync(dir, { recursive: true });
    const config = join(dir, 'project.config.json');
    const projectname = (output ? 'DDoveBuild' : 'DDoveProbe') + host;
    if (existsSync(config)) {
        const existing = JSON.parse(readFileSync(config, 'utf8').replace(/^\uFEFF/, ''));
        assert.equal(existing.projectname, projectname, 'Refusing to overwrite another project in ' + dir);
    } else {
        const project = { projectname, appid: appId, setting: { es6: true }, ...projectOptions };
        writeFileSync(config, JSON.stringify(project, null, 2) + '\n', { flag: 'wx' });
    }
    const game = { deviceOrientation: portrait ? 'portrait' : 'landscape', ...gameOptions };
    if (workers) {
        // DevTools also requests a worker bundle for this single-threaded probe.
        game.workers = 'workers';
        mkdirSync(join(dir, game.workers), { recursive: true });
        writeFileSync(join(dir, game.workers, 'probe.js'), '// No workers are started by this probe.\n');
    }
    const js = template.replaceAll('__API__', api).replaceAll('__WASM__', runtime).replaceAll('__HOST__', host);
    const local = new Set();
    if (web) {
        if (!cdn) {
            for (const [hash, part] of parts) {
                const file = 'ddove-' + hash + '.bin';
                copyFileSync(part, join(dir, file));
                local.add(file);
            }
        }
        copyFileSync(new URL('../Framework/Adapters/LeanCLR.Godot/minigame-packs.js', import.meta.url),
            join(dir, 'ddove-packs.js'));
        copyFileSync(join(web, 'index.wasm'), join(dir, 'ddove.wasm'));
        copyFileSync(packFile, join(dir, 'ddove.bin'));
        writeFileSync(join(dir, 'ddove-engine.js'), source);
    } else {
        for (const name of ['ddove-engine.js', 'ddove-packs.js', 'ddove.bin', 'ddove.wasm']) rmSync(join(dir, name), { force: true });
    }
    for (const file of readdirSync(dir)) {
        if (/^ddove-[a-f0-9]{64}\.bin$/.test(file) && !local.has(file)) rmSync(join(dir, file));
    }
    const entry = web ? js.replace('__PACK_BYTES__', packSize)
        .replace('__PACK_BUDGET__', budget)
        .replace('__ROUTES__', () => JSON.stringify(remote ? {} : routes))
        .replace('__REMOTE__', () => remote ? JSON.stringify(JSON.parse(readFileSync(remote, 'utf8'))) : 'null')
        .replace('__CDN__', () => JSON.stringify((cdn || '').replace(/\/+$/, ''))) : js;
    writeFileSync(join(dir, 'game.js'), entry);
    writeFileSync(join(dir, 'game.json'), JSON.stringify(game, null, 2) + '\n');
    if (!web) writeFileSync(join(dir, 'probe.wasm'), wasm);
    console.log('Generated', dir);
}
generate(platform);
if (web) console.log('Local Godot test only. Verify the scene in the IDE.');
else console.log('Node Wasm returned 42. Check Canvas, WebGL 2 and Wasm in the selected simulator.');
