/* Single-threaded simulator host. */
const { createPacks, readFile, resolveRoutes } = require('./ddove-packs.js');
const remote = __REMOTE__;
const cdn = __CDN__;
const api = __API__;
const wasm = typeof __WASM__ !== 'undefined' ? __WASM__ : api.__WASM__;
const log = (...args) => console.log('[DDove/__HOST__]', ...args);
const failed = error => console.error('DDOVE_START_FAILED', String(error), String(error && error.stack).split('\n').slice(0, 3).join('\n'));

function element() {
    return {
        style: {},
        appendChild() {}, removeChild() {}, remove() {}, focus() {}, blur() {},
        addEventListener() {}, removeEventListener() {}, setAttribute() {}
    };
}

// Keep browser assumptions inside the generated module. Never overwrite GameGlobal.
function environment(canvas, info) {
    const width = info.windowWidth;
    const height = info.windowHeight;
    const scale = Math.min(info.pixelRatio || 1, 2);
    canvas.width = Math.round(width * scale);
    canvas.height = Math.round(height * scale);
    const body = element();
    const surface = {
        ...element(), id: 'canvas', parentElement: body,
        get width() { return canvas.width; },
        set width(v) { canvas.width = v; },
        get height() { return canvas.height; },
        set height(v) { canvas.height = v; },
        getContext: (type, options) => canvas.getContext(type, options),
        getBoundingClientRect: () => ({ left: 0, top: 0, width, height, right: width, bottom: height })
    };
    const handlers = new Map();
    const touches = { touchstart: 'TouchStart', touchmove: 'TouchMove', touchend: 'TouchEnd', touchcancel: 'TouchCancel' };
    surface.addEventListener = (event, listener) => {
        const name = touches[event];
        if (!name || !api['on' + name]) return;
        const handler = e => listener({changedTouches: Array.from(e.changedTouches, t => ({
            identifier: t.identifier, clientX: t.clientX ?? t.x, clientY: t.clientY ?? t.y
        })), cancelable: false});
        handlers.set(listener, handler);
        api['on' + name](handler);
    };
    surface.removeEventListener = (event, listener) => {
        const off = 'off' + touches[event];
        if (handlers.has(listener) && api[off]) api[off](handlers.get(listener));
        handlers.delete(listener);
    };
    const document = {
        ...element(), body, head: element(), activeElement: surface,
        querySelector: selector => selector === '#canvas' ? surface : null,
        getElementById: id => id === 'canvas' ? surface : null,
        createElement: type => type === 'canvas' ? api.createCanvas() : element()
    };
    const navigator = { language: info.language || 'zh-CN', platform: info.platform || '', userAgent: '' };
    const window = {
        ...element(), document, navigator, innerWidth: width, innerHeight: height,
        screen: { width, height }, devicePixelRatio: scale,
        Int32Array, Float64Array, setInterval,
        requestAnimationFrame: typeof requestAnimationFrame === 'function' ? requestAnimationFrame : undefined,
        TextDecoder: typeof TextDecoder === 'function' ? TextDecoder : undefined,
    };
    window.window = window;
    if (api.getStorageSync && api.setStorageSync) {
        window.localStorage = {
            getItem: key => api.getStorageSync(key) || '',
            setItem: (key, value) => api.setStorageSync(key, value)
        };
    }
    window.performance = typeof performance !== 'undefined' ? performance : { now: () => Date.now() };
    return window;
}

async function start() {
    const standard = typeof WebAssembly !== 'undefined' ? WebAssembly : null;
    if (!wasm && !standard) throw new Error('__WASM__ unavailable');
    const routes = await resolveRoutes(api, __ROUTES__, remote);
    const files = api.getFileSystemManager();
    const canvas = api.createCanvas();
    const env = environment(canvas, api.getWindowInfo ? api.getWindowInfo() : api.getSystemInfoSync());
    env.crypto = typeof crypto !== 'undefined' && crypto.getRandomValues ? crypto : null;
    env.WebAssembly = wasm || standard;
    const factory = require('./ddove-engine.js')(env);
    log('Loading Godot via', wasm ? '__WASM__' : 'WebAssembly');
    const binary = wasm ? 'ddove.wasm' : await readFile(files, 'ddove.wasm');
    const engine = await new Promise((resolve, reject) => {
        factory({
            thisProgram: 'index', print: log, printErr: (...args) => console.warn(...args),
            instantiateWasm(imports, ready) {
                env.WebAssembly.instantiate(binary, imports)
                    .then(result => ready(result.instance || result, result.module)).catch(reject);
                return {};
            }
        }).then(resolve, reject);
    });
    log('Wasm loaded, reading pack');
    await engine.initFS([]);
    engine.initConfig({
        canvas: env.document.activeElement, canvasResizePolicy: 0, locale: 'zh_CN',
        virtualKeyboard: false, focusCanvas: false, godotPoolSize: 0, pid: 1, debugPort: -1,
        onExit: code => log('EXIT', code)
    });
    if (Object.keys(routes).length) {
        env.DDovePacks = createPacks(api, engine, routes, cdn, log, __PACK_BUDGET__);
        engine.copyToFS('/tmp/ddove-packs.enabled', new Uint8Array([1]).buffer);
    }
    const pack = await readFile(files, 'ddove.bin');
    if (pack.byteLength !== __PACK_BYTES__) throw new Error('Missing or truncated PCK');
    engine.copyToFS('index.pck', pack);
    log('Starting Godot', pack.byteLength);
    engine.callMain(['--main-pack', 'index.pck', '--audio-driver', 'Dummy']);
}

start().catch(failed);
