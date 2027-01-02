// Only opt-in builds delegate pack selection to the project's trusted HTTPS origin.
async function resolveRoutes(api, local, remote) {
    if (!remote) return local;
    const data = await new Promise((resolve, reject) => {
        let task;
        const timer = setTimeout(() => {
            reject(new Error('CDN 清单请求超时'));
            if (task && task.abort) task.abort();
        }, 16000);
        try {
            task = api.request({
                url: remote.url, method: 'GET', dataType: 'json', timeout: 15000,
                success(res) {
                    clearTimeout(timer);
                    if (res.statusCode !== 200) reject(new Error('CDN 清单 HTTP ' + res.statusCode));
                    else resolve(res.data);
                },
                fail(err) { clearTimeout(timer); reject(new Error((err && err.errMsg) || 'CDN 清单请求失败')); }
            });
        } catch (err) { clearTimeout(timer); reject(err); }
    });
    const info = typeof data === 'string' ? JSON.parse(data) : data;
    if (!info || info.platform !== remote.platform || info.channel !== remote.channel ||
        typeof info.version !== 'string' || !info.version.trim() || !info.routes ||
        Object.keys(info.routes).length !== remote.paths.length) throw new Error('CDN 清单与当前包不匹配');
    const sizes = new Map();
    for (const path of remote.paths) {
        const part = info.routes[path];
        if (!part || typeof part.hash !== 'string' || !/^[a-f0-9]{64}$/.test(part.hash) ||
            !Number.isSafeInteger(part.size) || part.size < 1 || part.size > 8 * 1024 * 1024 ||
            (sizes.has(part.hash) && sizes.get(part.hash) !== part.size))
            throw new Error('CDN 分包记录错误 ' + path);
        sizes.set(part.hash, part.size);
    }
    // Static scene dependencies must still mount in the same file after a CDN update.
    for (const group of remote.groups || []) {
        const hash = info.routes[group[0]].hash;
        if (group.some(path => info.routes[path].hash !== hash))
            throw new Error('CDN 分包依赖不匹配 ' + group[0]);
    }
    return info.routes;
}

function readFile(files, filePath) {
    return new Promise((resolve, reject) => files.readFile({
        filePath, success: result => resolve(result.data), fail: reject
    }));
}

function createPacks(api, engine, routes, base, log, budget = 16 * 1024 * 1024) {
    if (!Number.isSafeInteger(budget) || budget < 0) throw new Error('Invalid pack budget');
    if (typeof engine.ddoveUnmount !== 'function') throw new Error('Missing DDove Web pack support');
    const files = api.getFileSystemManager();
    const root = api.env && api.env.USER_DATA_PATH;
    const jobs = new Map();
    const pins = new Map();
    const idle = new Map();
    const staged = new Set();
    const queue = [];
    let active = 0;
    let resident = 0;
    let evictions = 0;
    let writes = 0;

    function trim(target) {
        if (resident <= target) return;
        for (const [hash, job] of idle) {
            if (!engine.ddoveUnmount('/tmp/ddove-' + hash + '.pck')) continue;
            idle.delete(hash);
            jobs.delete(hash);
            resident -= job.size;
            evictions++;
            log('pack evicted', hash, resident);
            if (resident <= target) break;
        }
    }

    function collect() { trim(0); }
    if (api.onMemoryWarning) api.onMemoryWarning(collect);

    function download(job) {
        return new Promise((resolve, reject) => {
            const url = base + '/' + job.hash + '.pck';
            const timer = setTimeout(() => {
                reject(new Error('Request timed out'));
                if (task && task.abort) task.abort();
            }, 16000);
            let task;
            try {
                task = api.request({
                    url, method: 'GET', responseType: 'arraybuffer', timeout: 15000,
                    success(res) {
                        clearTimeout(timer);
                        if (res.statusCode !== 200) reject(new Error('HTTP ' + res.statusCode));
                        else resolve(res.data);
                    },
                    fail(err) { clearTimeout(timer); reject(new Error((err && err.errMsg) || 'Download failed')); }
                });
            } catch (err) { clearTimeout(timer); reject(err); }
        });
    }

    function stage(job, data, source) {
        if (jobs.get(job.hash) !== job) return; // Host shut down during I/O.
        if (!data || data.byteLength !== job.size) throw new Error('Invalid pack length');
        trim(Math.max(0, budget - job.size));
        engine.copyToFS('/tmp/ddove-' + job.hash + '.pck', data);
        staged.add(job);
        job.data = source === 'network' ? data : null;
        job.state = job.hash; // Await Godot SHA-256 validation before publishing to disk.
        log('pack', source, job.hash, job.size);
    }

    async function load(job) {
        if (!base) {
            stage(job, await readFile(files, 'ddove-' + job.hash + '.bin'), 'bundled');
            return;
        }
        if (job.cache && !job.checkedCache) {
            job.checkedCache = true;
            try {
                stage(job, await readFile(files, job.cache), 'cache');
                return;
            } catch (_) { /* Missing, unreadable or truncated. Try the pinned version online. */ }
        }
        while (jobs.get(job.hash) === job && job.attempts < 2) {
            job.attempts++;
            try {
                stage(job, await download(job), 'network');
                return;
            } catch (err) {
                if (job.attempts === 2) throw err;
                await new Promise(resolve => setTimeout(resolve, 250));
            }
        }
    }

    function failed(job, reason) {
        job.data = null;
        job.state = 'failed: ' + reason;
        job.retryAfter = Date.now() + 3000;
    }

    function pump() {
        // Bound completed-but-not-yet-verified downloads as well as network requests.
        while (active + staged.size < 2 && queue.length) {
            const job = queue.shift();
            active++;
            load(job).catch(err => {
                failed(job, (err && (err.errMsg || err.message)) || String(err));
            }).then(() => { active--; pump(); });
        }
    }

    function enqueue(job) {
        job.state = 'pending';
        queue.push(job);
        pump();
    }

    return {
        retain(path) {
            const entry = routes[path];
            if (!entry) return;
            idle.delete(entry.hash);
            pins.set(entry.hash, (pins.get(entry.hash) || 0) + 1);
        },
        release(path) {
            const entry = routes[path];
            if (!entry) return;
            const hash = entry.hash;
            const count = pins.get(hash);
            if (!count) throw new Error('Unbalanced pack release');
            if (count > 1) { pins.set(hash, count - 1); return; }
            pins.delete(hash);
            const job = jobs.get(hash);
            if (job && job.state === 'local') idle.set(hash, job);
            trim(budget);
        },
        trim: collect,
        next() { return staged.size ? staged.values().next().value.path : ''; },
        stats() { return { resident, evictions, pinned: pins.size, idle: idle.size, staged: staged.size }; },
        shutdown() {
            queue.length = 0;
            pins.clear();
            const pending = [];
            for (const [hash, job] of jobs) {
                if (job.state === 'local') idle.set(hash, job);
                else {
                    if (staged.has(job)) pending.push(hash);
                    job.data = null;
                    jobs.delete(hash);
                }
            }
            staged.clear();
            collect();
            return pending.join(',');
        },
        poll(path) {
            const entry = routes[path];
            if (!entry) return 'local';
            let job = jobs.get(entry.hash);
            // Report the terminal error to the caller even after a long background pause.
            // Only a later request can start another bounded attempt.
            if (job && job.retryAfter) {
                if (job.reported && Date.now() >= job.retryAfter) job = null;
                else job.reported = true;
            }
            if (!job) {
                job = { path, hash: entry.hash, size: entry.size, attempts: 0,
                    cache: root && root + '/ddove-' + entry.hash + '.pck' };
                jobs.set(entry.hash, job);
                enqueue(job);
            }
            return job.state;
        },
        reject(path) {
            const job = jobs.get(routes[path].hash);
            staged.delete(job);
            job.data = null;
            if (base && job.attempts < 2) enqueue(job);
            else { failed(job, 'pack SHA-256 mismatch'); pump(); }
        },
        mountFailed(path) {
            const job = jobs.get(routes[path].hash);
            staged.delete(job);
            failed(job, 'cannot mount verified pack');
            job.reported = true;
            pump();
        },
        accept(path) {
            const job = jobs.get(routes[path].hash);
            if (!staged.delete(job)) throw new Error('Pack was not staged');
            job.state = 'local';
            resident += job.size;
            if (!pins.has(job.hash)) idle.set(job.hash, job);
            trim(budget);
            pump();
            const data = job.data;
            job.data = null;
            if (data && job.cache && writes < 2) {
                // A cache failure must not invalidate the already verified, mounted copy.
                writes++;
                const success = () => { writes--; };
                const fail = () => { writes--; log('pack cache unavailable', job.hash); };
                try { files.writeFile({ filePath: job.cache, data, success, fail }); }
                catch (_) { fail(); }
            }
        }
    };
}

module.exports = { createPacks, readFile, resolveRoutes };
