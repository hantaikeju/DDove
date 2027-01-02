const { test } = require('node:test');
const assert = require('node:assert/strict');
const { resolveRoutes, createPacks } = require('../../../Adapters/LeanCLR.Godot/minigame-packs.js');

const flush = () => new Promise(resolve => setImmediate(resolve));
const hash = 'a'.repeat(64);
const routes = {
    'res://one': { hash, size: 4 },
    'res://alias': { hash, size: 4 },
    'res://two': { hash: 'b'.repeat(64), size: 4 },
    'res://three': { hash: 'c'.repeat(64), size: 4 }
};
const one = 'res://one';
const ok = (request, size = 4) => request.success({ statusCode: 200, data: new ArrayBuffer(size) });

test('one manifest selects new bytes directly, no fallback or channel pointer', async () => {
    const remote = { url: 'https://example.invalid/CDNVersionConfig.json', platform: 'WebGL',
        channel: 'default', paths: [one] };
    const manifest = { platform: 'WebGL', channel: 'default', version: 'older',
        routes: { [one]: { hash: 'b'.repeat(64), size: 8 } } };
    let data = manifest;
    const requests = [];
    const api = { request({url, success}) { requests.push(url); success({statusCode: 200, data}); } };
    assert.equal(await resolveRoutes(api, routes, null), routes);
    assert.equal(await resolveRoutes(api, routes, remote), manifest.routes);
    assert.deepEqual(requests, [remote.url]);
    for (const bad of [{channel: 'qa'}, {platform: 'WeChat'}, {routes}, {routes: {}},
        {routes: {[one]: {hash, size: 9000000}}}, {routes: {[one]: {hash: '../', size: 3}}}]) {
        data = {...manifest, ...bad};
        await assert.rejects(resolveRoutes(api, routes, remote), /CDN/);
    }
    assert.equal(requests.length, 7);
});

test('CDN updates preserve scene and static dependency groups', async () => {
    const alias = 'res://alias';
    const remote = { url: 'https://example.invalid/CDNVersionConfig.json', platform: 'WebGL',
        channel: 'default', paths: [one, alias], groups: [[one, alias]] };
    const data = { platform: 'WebGL', channel: 'default', version: '1',
        routes: { [one]: routes[one], [alias]: routes[alias] } };
    const api = { request({success}) { success({statusCode: 200, data}); } };
    assert.equal(await resolveRoutes(api, {}, remote), data.routes);
    data.routes[alias] = routes['res://two'];
    await assert.rejects(resolveRoutes(api, {}, remote), /CDN/);
});

function fixture({ base = 'https://example.invalid/data', cache, writeFails = false, budget } = {}) {
    const reads = [], writes = [], requests = [], staged = [], logs = [];
    const files = {
        readFile({ filePath, success, fail }) {
            reads.push(filePath);
            if (cache) success({ data: cache });
            else fail({ errMsg: 'missing' });
        },
        writeFile({ filePath, data, success, fail }) {
            writes.push({ filePath, data });
            if (writeFails) fail();
            else success();
        }
    };
    const api = {
        env: { USER_DATA_PATH: '/user' }, getFileSystemManager: () => files,
        request(request) { requests.push(request); }
    };
    const removed = [];
    let warning;
    api.onMemoryWarning = fn => { warning = fn; };
    const engine = {
        copyToFS: (file, data) => staged.push({ file, data }),
        ddoveUnmount(file) { removed.push(file); return true; }
    };
    const packs = createPacks(api, engine, routes, base, (...args) => logs.push(args), budget);
    return { packs, reads, writes, requests, staged, logs, removed, warning };
}

test('bundled data skips cache and network, unknown paths stay local', async () => {
    const { packs, reads, requests, writes } = fixture({ base: '', cache: new ArrayBuffer(4) });
    assert.equal(packs.poll('res://other'), 'local');
    assert.equal(packs.poll(one), 'pending');
    await flush();
    assert.deepEqual(reads, ['ddove-' + hash + '.bin']);
    assert.equal(packs.poll(one), hash);
    packs.accept(one);
    assert.equal(packs.poll('res://alias'), 'local');
    assert.equal(requests.length + writes.length, 0);
});

test('aliases share work, at most two requests are in flight', async () => {
    const { packs, requests, reads } = fixture();
    for (const path of Object.keys(routes)) assert.equal(packs.poll(path), 'pending');
    await flush();
    assert.equal(requests.length, 2);
    assert.equal(requests[0].url, 'https://example.invalid/data/' + hash + '.pck');
    ok(requests[0]);
    await flush();
    assert.equal(requests.length, 2);
    assert.equal(packs.next(), one);
    packs.accept(one);
    await flush();
    assert.equal(requests.length, 3);
    assert.equal(reads.length, 3);
    ok(requests[1]);
    ok(requests[2]);
    await flush();
    assert.equal(packs.poll('res://alias'), 'local');
});

test('shared pins protect the pack across warnings and allow verified reloading', async () => {
    const { packs, removed, warning, reads } = fixture({ cache: new ArrayBuffer(4), budget: 0 });
    packs.retain(one);
    packs.retain('res://alias');
    packs.poll(one);
    await flush();
    packs.accept(one);
    packs.release(one);
    warning();
    assert.equal(packs.stats().resident, 4);
    assert.equal(removed.length, 0);
    packs.release('res://alias');
    assert.equal(packs.stats().resident, 0);
    assert.equal(removed.length, 1);
    assert.equal(packs.poll(one), 'pending');
    await flush();
    assert.equal(reads.length, 2);
    assert.equal(packs.poll(one), hash);
});

test('idle LRU uses the most recent release and trims on platform memory warning', async () => {
    const { packs, removed, warning } = fixture({ cache: new ArrayBuffer(4), budget: 8 });
    for (const path of [one, 'res://two', one, 'res://three']) {
        packs.retain(path);
        if (packs.poll(path) !== 'local') {
            await flush();
            packs.accept(path);
        }
        packs.release(path);
    }
    assert.deepEqual(removed, ['/tmp/ddove-' + routes['res://two'].hash + '.pck']);
    assert.equal(packs.stats().resident, 8);
    warning();
    assert.equal(packs.stats().resident, 0);
    assert.equal(packs.stats().evictions, 3);
});

test('shutdown drops staged and queued work and ignores late I/O', async () => {
    const { packs, staged, requests } = fixture();
    for (const path of Object.keys(routes)) packs.poll(path);
    await flush();
    ok(requests[0]);
    await flush();
    assert.equal(packs.shutdown(), hash);
    ok(requests[1]);
    await flush();
    assert.equal(staged.length, 1);
    assert.equal(requests.length, 2);
    assert.equal(packs.next(), '');
});

test('bad cache and bad network payload are replaced only after approval', async () => {
    const { packs, requests, staged, writes, logs } = fixture({ cache: new ArrayBuffer(4), writeFails: true });
    packs.poll(one);
    await flush();
    assert.equal(requests.length, 0);
    assert.equal(packs.poll(one), hash);
    packs.reject(one);
    ok(requests[0]);
    await flush();
    packs.reject(one);
    ok(requests[1]);
    await flush();
    assert.equal(writes.length, 0);
    assert.equal(staged.length, 3);
    packs.accept(one);
    assert.equal(writes[0].data, staged[2].data);
    assert.equal(logs.at(-1)[0], 'pack cache unavailable');
    assert.equal(packs.poll(one), 'local');
});

test('truncated cache and response, then network outage, cooldown and recovery', async t => {
    t.mock.timers.enable({ apis: ['Date', 'setTimeout'] });
    const { packs, requests, staged, writes } = fixture({ cache: new ArrayBuffer(1) });
    packs.poll(one);
    await flush();
    ok(requests[0], 3);
    await flush();
    t.mock.timers.tick(250);
    await flush();
    requests[1].fail({ errMsg: 'offline' });
    await flush();
    assert.match(packs.poll(one), /^failed: offline/);
    t.mock.timers.tick(2999);
    assert.match(packs.poll(one), /^failed:/);
    assert.equal(requests.length, 2);
    assert.equal(staged.length + writes.length, 0);
    t.mock.timers.tick(1);
    assert.equal(packs.poll(one), 'pending');
    await flush();
    ok(requests[2]);
    await flush();
    assert.equal(packs.poll(one), hash);
    packs.accept(one);
    assert.equal(writes.length, 1);
});

test('failed mount and repeated digest errors never publish to cache', async () => {
    for (const mount of [true, false]) {
        const { packs, requests, writes } = fixture();
        packs.poll(one);
        await flush();
        ok(requests[0]);
        await flush();
        if (mount) packs.mountFailed(one);
        else {
            packs.reject(one);
            ok(requests[1]);
            await flush();
            packs.reject(one);
        }
        assert.match(packs.poll(one), /^failed:/);
        assert.equal(requests.length, mount ? 1 : 2);
        assert.equal(writes.length, 0);
    }
});
