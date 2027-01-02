/* Local capabilities only. This entry never loads game content or contacts a server. */
const api = __API__;
const screen = api.createCanvas();
const info = api.getWindowInfo ? api.getWindowInfo() : api.getSystemInfoSync();
const width = screen.width = Math.round(info.windowWidth * (info.pixelRatio || 1));
const height = screen.height = Math.round(info.windowHeight * (info.pixelRatio || 1));
const ctx = screen.getContext('2d');
if (!ctx) throw new Error('DDOVE_PROBE___HOST__ Canvas 2D unavailable');

let graphics = 'unavailable';
try {
    const gl = api.createCanvas().getContext('webgl2');
    if (gl) graphics = gl.getParameter(gl.VERSION);
} catch (error) {
    console.warn('DDOVE_PROBE_GL', String(error));
}

function draw(result, ok) {
    const unit = Math.min(width / 38, height / 12);
    ctx.fillStyle = '#151d24';
    ctx.fillRect(0, 0, width, height);
    ctx.fillStyle = '#89e2cc';
    ctx.font = 'bold ' + (1.1 * unit) + 'px sans-serif';
    ctx.fillText('DDove  /  __HOST__  /  Host test', 2 * unit, 2.5 * unit);
    ctx.fillStyle = '#f3f5f8';
    ctx.font = unit + 'px sans-serif';
    ctx.fillText('Canvas 2D    ' + width + ' x ' + height, 2 * unit, 5 * unit);
    ctx.fillText('WebGL 2       ' + graphics, 2 * unit, 7 * unit, width - 4 * unit);
    ctx.fillStyle = ok ? '#89e2cc' : '#f5c788';
    ctx.fillText('Wasm            ' + result, 2 * unit, 9 * unit, width - 4 * unit);
    console.log('DDOVE_PROBE___HOST__', width, height, graphics, result);
}

function fail(error) {
    draw(String(error && error.message || error).slice(0, 80), false);
    console.error(error);
}

draw('checking...', false);
try {
    const runtime = typeof __WASM__ !== 'undefined' ? __WASM__ : api.__WASM__;
    if (!runtime) {
        draw('__WASM__ unavailable', false);
    } else {
        runtime.instantiate('probe.wasm', {}).then(function (module) {
            const value = (module.instance || module).exports.run();
            draw('__WASM__   ' + value + ' / 42', value === 42);
        }).catch(fail);
    }
} catch (error) {
    fail(error);
}
