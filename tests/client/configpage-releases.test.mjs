// Tests of the release picker in the settings page: node tests/client/configpage-releases.test.mjs (jsdom required).
import assert from 'node:assert/strict';
import { test, wait, finish } from './harness.mjs';
import { open, cfg, FR, DE, ES, submit } from './configpage.harness.mjs';

const EN = { '/RecoPlus/I18n': { lang: 'en', dict: {} } };
const baseCfg = {
    ...cfg, Language: 'English', RadarrUrl: 'http://radarr:7878', SonarrUrl: 'http://sonarr:8989',
    ProwlarrUrl: 'http://prowlarr:9696', TorrentMetaUrl: 'http://release-picker:8080',
};
const query = (o) => new URL(o.url, 'http://test').searchParams;
const bodyOf = (o) => (o.data ? JSON.parse(o.data) : null);
const fire = (d, e, type) => e.dispatchEvent(new d.defaultView.Event(type, { bubbles: true }));

const STATUS = {
    radarr: { url: 'http://radarr:7878', apiKey: 'set (…1234)' },
    sonarr: { url: 'http://sonarr:8989', apiKey: 'not set' },
    torrentMeta: { url: 'http://release-picker:8080', apiKey: 'set (…9999)' },
};
const MOVIES = [
    { id: 1, title: 'Dune', year: 2021, hasFile: false, file: null, size: 0, added: '2026-12-01T00:00:00Z' },
    { id: 2, title: 'Arrival', year: 2016, hasFile: true, file: 'Arrival.2016.mkv', size: 5000000000, added: '2026-11-01T00:00:00Z' },
];
const SERIES = [
    {
        id: 10, title: 'Severance', year: 2022, hasFile: true, episodeCount: 18, episodeFileCount: 10,
        seasons: [{ seasonNumber: 0, monitored: false }, { seasonNumber: 1, monitored: true }, { seasonNumber: 2, monitored: true }],
    },
];
const EPISODES = {
    1: [
        { id: 101, seasonNumber: 1, episodeNumber: 1, title: 'Good News About Hell', hasFile: true, monitored: true },
        { id: 102, seasonNumber: 1, episodeNumber: 2, title: 'Half Loop', hasFile: false, monitored: true },
    ],
    2: [{ id: 201, seasonNumber: 2, episodeNumber: 1, title: 'Hello, Ms. Cobel', hasFile: false, monitored: true }],
};
const RELEASES = [
    { guid: 'rel-1', indexerId: 1, indexer: 'IndexerA', title: 'Dune.2021.2160p.WEB-DL', size: 8000000000, seeders: 20, leechers: 4, quality: 'WEB-DL 2160p', languages: ['English'], ageDays: 3, protocol: 'torrent', rejections: [] },
    { guid: 'rel-2', indexerId: 2, indexer: 'IndexerB', title: 'Dune.2021.1080p.BluRay', size: 4000000000, seeders: 50, leechers: 10, quality: 'Bluray-1080p', languages: ['French'], ageDays: 10, protocol: 'torrent', rejections: ['Unknown Movie'] },
    { guid: 'rel-3', indexerId: 3, indexer: 'IndexerC', title: 'Dune.2021.720p.HDTV', size: 1200000000, seeders: 5, leechers: 1, quality: 'HDTV-720p', languages: [], ageDays: 100, protocol: 'torrent', rejections: [] },
    { guid: 'rel-4', indexerId: 4, indexer: 'IndexerD', title: 'Dune.2021.1080p.REMUX', size: 20000000000, seeders: 99, leechers: 30, quality: 'Remux-1080p', languages: ['English'], ageDays: null, protocol: 'usenet', rejections: ['Not an upgrade'] },
];

const releaseRoutes = (extra = {}) => ({
    '/RecoPlus/Releases/Status': STATUS,
    '/RecoPlus/Releases/Radarr/Movies': MOVIES,
    '/RecoPlus/Releases/Radarr/Releases': RELEASES,
    '/RecoPlus/Releases/Sonarr/Series': SERIES,
    '/RecoPlus/Releases/Sonarr/Episodes': (o) => EPISODES[query(o).get('seasonNumber')] || [],
    '/RecoPlus/Releases/Sonarr/Releases': RELEASES,
    ...extra,
});
const rowsOf = (d) => [...d.querySelectorAll('#rpRelRows tr')];
const rowTitles = (d) => rowsOf(d).map((tr) => tr.querySelector('.rp-rel-titlecell').firstChild.textContent);
const openMovies = async (extra) => {
    const res = await open(baseCfg, { ...EN, ...releaseRoutes(extra) });
    await wait(30);
    res.d.querySelector('.rp-tab[data-tab="releases"]').click();
    await wait(30);
    return res;
};

await test('releases tab: before Preview, Save bar shown, lists loaded lazily on the first open and kept until Refresh', async () => {
    const { d, calls } = await open(baseCfg, { ...EN, ...releaseRoutes() });
    await wait(30);
    const tabs = [...d.querySelectorAll('.rp-tab')].map((b) => b.getAttribute('data-tab'));
    assert.ok(tabs.indexOf('releases') >= 0 && tabs.indexOf('releases') === tabs.indexOf('apercu') - 1, tabs.join());
    assert.equal(d.querySelectorAll('#rpForm .rp-pane[data-pane="releases"] .rp-box').length, 4);
    assert.ok(!calls.some((u) => u.startsWith('/RecoPlus/Releases/Radarr/Movies')), 'not fetched before the tab is opened');
    d.querySelector('.rp-tab[data-tab="releases"]').click();
    await wait(30);
    assert.equal(d.getElementById('rpSaveBar').style.display, '');
    assert.equal(calls.filter((u) => u.startsWith('/RecoPlus/Releases/Radarr/Movies')).length, 1);
    assert.equal(d.getElementById('rpRelMovies').getAttribute('aria-pressed'), 'true');
    assert.equal(d.getElementById('rpRelSeries').getAttribute('aria-pressed'), 'false');
    assert.deepEqual([...d.querySelectorAll('.rp-rel-titlebtn')].map((b) => b.textContent), ['Dune (2021)Missing', 'Arrival (2016)Have: 5.00 GB']);
    // switching away and back, or opening the tab again, uses the loaded list
    d.querySelector('.rp-tab[data-tab="general"]').click();
    d.querySelector('.rp-tab[data-tab="releases"]').click();
    await wait(20);
    assert.equal(calls.filter((u) => u.startsWith('/RecoPlus/Releases/Radarr/Movies')).length, 1);
    // Refresh asks again
    d.getElementById('rpRelRefresh').click();
    await wait(30);
    assert.equal(calls.filter((u) => u.startsWith('/RecoPlus/Releases/Radarr/Movies')).length, 2);
});

await test('connection fields: URLs round-trip, keys saved bound to their own URL and never prefilled, status refreshed', async () => {
    const secretPosts = [];
    const states = { Radarr: 'not set', Sonarr: 'not set', TorrentMeta: 'not set' };
    const { d, saved, calls } = await open(baseCfg, {
        ...EN,
        '/RecoPlus/Releases/Status': () => ({
            radarr: { url: 'http://radarr:7878', apiKey: states.Radarr },
            sonarr: { url: 'http://sonarr:8989', apiKey: states.Sonarr },
            torrentMeta: { url: 'http://release-picker:8080', apiKey: states.TorrentMeta },
        }),
        '/RecoPlus/Secret': (o) => {
            const b = bodyOf(o);
            secretPosts.push(b);
            const svc = b.Name.replace(/ApiKey$|Token$/, '');
            if (svc === 'Radarr' || svc === 'Sonarr' || svc === 'TorrentMeta') { states[svc] = b.Value ? 'set (…' + b.Value.slice(-4) + ')' : 'not set'; }
            return { state: 'set' };
        },
    });
    await wait(30);
    assert.equal(d.getElementById('rp_c_RadarrUrl').value, 'http://radarr:7878');
    assert.equal(d.getElementById('rp_c_SonarrUrl').value, 'http://sonarr:8989');
    assert.equal(d.getElementById('rp_c_ProwlarrUrl').value, 'http://prowlarr:9696');
    assert.equal(d.getElementById('rp_c_TorrentMetaUrl').value, 'http://release-picker:8080');
    assert.equal(d.getElementById('rpRadarrKey').value, '', 'no saved key in the field');
    assert.equal(d.getElementById('rpTorrentMetaToken').value, '', 'no saved token in the field');
    assert.equal(d.getElementById('rpRadarrKeyState').textContent, 'not set');
    assert.equal(d.getElementById('rpSonarrKeyState').textContent, 'not set');
    assert.equal(d.getElementById('rpTorrentMetaTokenState').textContent, 'not set');
    d.getElementById('rp_c_RadarrUrl').value = 'http://radarr.internal:7878';
    d.getElementById('rp_c_SonarrUrl').value = 'http://sonarr.internal:8989';
    d.getElementById('rp_c_ProwlarrUrl').value = 'http://prowlarr.internal:9696';
    d.getElementById('rp_c_TorrentMetaUrl').value = 'http://helper.internal:8080';
    d.getElementById('rpRadarrKey').value = 'radarr-secret-9876';
    d.getElementById('rpSonarrKey').value = 'sonarr-secret-4321';
    d.getElementById('rpTorrentMetaToken').value = 'torrent-secret-5555';
    await submit(d);
    assert.equal(saved.length, 1);
    assert.equal(saved[0].RadarrUrl, 'http://radarr.internal:7878');
    assert.equal(saved[0].SonarrUrl, 'http://sonarr.internal:8989');
    assert.equal(saved[0].ProwlarrUrl, 'http://prowlarr.internal:9696');
    assert.equal(saved[0].TorrentMetaUrl, 'http://helper.internal:8080');
    assert.deepEqual(secretPosts, [
        { Name: 'RadarrApiKey', Value: 'radarr-secret-9876', For: 'http://radarr.internal:7878' },
        { Name: 'SonarrApiKey', Value: 'sonarr-secret-4321', For: 'http://sonarr.internal:8989' },
        { Name: 'TorrentMetaToken', Value: 'torrent-secret-5555', For: 'http://helper.internal:8080' },
    ]);
    assert.equal(d.getElementById('rpRadarrKey').value, '', 'cleared after save');
    assert.equal(d.getElementById('rpSonarrKey').value, '', 'cleared after save');
    assert.equal(d.getElementById('rpTorrentMetaToken').value, '', 'token cleared after save');
    assert.equal(d.getElementById('rpRadarrKeyState').textContent, 'set (…9876)');
    assert.equal(d.getElementById('rpSonarrKeyState').textContent, 'set (…4321)');
    assert.equal(d.getElementById('rpTorrentMetaTokenState').textContent, 'set (…5555)');
    const statusCall = calls.filter((u) => u.startsWith('/RecoPlus/Releases/Status')).length;
    assert.ok(statusCall >= 2, 'state refreshed after save');
});

await test('connection test: sends the typed URL and key, shows the server answer or the failure; clear asks then refreshes', async () => {
    const posts = [];
    let statusCalls = 0;
    let state = 'set (…1234)';
    let tokenState = 'set (…5555)';
    const asked = [];
    const { d, w, calls } = await open(baseCfg, {
        ...EN,
        '/RecoPlus/Releases/Status': () => { statusCalls++; return { radarr: { url: baseCfg.RadarrUrl, apiKey: state }, sonarr: { url: baseCfg.SonarrUrl, apiKey: 'not set' }, torrentMeta: { url: baseCfg.TorrentMetaUrl, apiKey: tokenState } }; },
        '/RecoPlus/Releases/Radarr/Test': (o) => {
            posts.push({ path: 'radarr', body: bodyOf(o) });
            return { ok: true, message: 'connected to Radarr v5.14.1' };
        },
        '/RecoPlus/Releases/Sonarr/Test': (o) => {
            posts.push({ path: 'sonarr', body: bodyOf(o) });
            return { ok: false, message: 'Sonarr answered 401 on api/v3/system/status' };
        },
        '/RecoPlus/Secret': (o) => {
            const b = bodyOf(o);
            posts.push({ path: 'secret', body: b });
            if (b.Name === 'RadarrApiKey' && b.Value === '') { state = 'not set'; }
            if (b.Name === 'TorrentMetaToken' && b.Value === '') { tokenState = 'not set'; }
            return { state: 'set' };
        },
    });
    await wait(30);
    assert.equal(d.getElementById('rpRadarrKeyState').textContent, 'set (…1234)');
    d.getElementById('rp_c_RadarrUrl').value = 'http://typed-radarr:7878';
    d.getElementById('rpRadarrKey').value = 'typed-key';
    d.getElementById('rpRadarrTest').click();
    await wait(30);
    assert.deepEqual(posts[0], { path: 'radarr', body: { Url: 'http://typed-radarr:7878', ApiKey: 'typed-key' } });
    const okResult = d.getElementById('rpRadarrTestResult');
    assert.match(okResult.className, /\bok\b/);
    assert.equal(okResult.textContent, '✔ connected to Radarr v5.14.1 — remember to Save.');
    d.getElementById('rp_c_SonarrUrl').value = 'http://typed-sonarr:8989';
    d.getElementById('rpSonarrKey').value = 'bad-key';
    d.getElementById('rpSonarrTest').click();
    await wait(30);
    assert.deepEqual(posts[1], { path: 'sonarr', body: { Url: 'http://typed-sonarr:8989', ApiKey: 'bad-key' } });
    const koResult = d.getElementById('rpSonarrTestResult');
    assert.match(koResult.className, /\bko\b/);
    assert.equal(koResult.textContent, '✖ Sonarr answered 401 on api/v3/system/status');
    // clearing asks first; refused, nothing is sent; accepted, the key is erased and the state asked again
    w.confirm = (m) => { asked.push(m); return false; };
    d.getElementById('rpRadarrKeyClear').click();
    await wait(20);
    assert.equal(asked.at(-1), 'Clear the saved Radarr key?');
    assert.ok(!posts.some((p) => p.path === 'secret'));
    const before = statusCalls;
    w.confirm = () => true;
    d.getElementById('rpRadarrKeyClear').click();
    await wait(30);
    const cleared = posts.find((p) => p.path === 'secret');
    assert.deepEqual(cleared.body, { Name: 'RadarrApiKey', Value: '' });
    assert.ok(statusCalls > before, 'status asked again after clearing');
    assert.equal(d.getElementById('rpRadarrKeyState').textContent, 'not set');
    // the torrent files helper token asks too, then erases and refreshes
    w.confirm = (m) => { asked.push(m); return false; };
    d.getElementById('rpTorrentMetaTokenClear').click();
    await wait(20);
    assert.equal(asked.at(-1), 'Clear the saved torrent files token?');
    assert.ok(!posts.some((p) => p.path === 'secret' && p.body.Name === 'TorrentMetaToken'));
    w.confirm = () => true;
    d.getElementById('rpTorrentMetaTokenClear').click();
    await wait(30);
    assert.deepEqual(posts.find((p) => p.path === 'secret' && p.body.Name === 'TorrentMetaToken').body, { Name: 'TorrentMetaToken', Value: '' });
    assert.equal(d.getElementById('rpTorrentMetaTokenState').textContent, 'not set');
    // a network failure of the test call is reported in the result area
    const { d: d2, w: w2 } = await open(baseCfg, { ...EN, ...releaseRoutes({ '/RecoPlus/Releases/Radarr/Test': () => Promise.reject(new Error('down')) }) });
    await wait(30);
    d2.getElementById('rpRadarrTest').click();
    await wait(30);
    assert.equal(d2.getElementById('rpRadarrTestResult').textContent, '✖ call failed');
    assert.match(d2.getElementById('rpRadarrTestResult').className, /\bko\b/);
    void w2; void calls;
});

await test('movies: selecting a movie runs the interactive search, rejections are flagged, unrelated titles hidden until asked', async () => {
    const searched = [];
    const { d } = await openMovies({
        '/RecoPlus/Releases/Radarr/Releases': (o) => { searched.push(query(o).get('movieId')); return RELEASES; },
    });
    assert.equal(searched.length, 0, 'no search before a movie is picked');
    d.querySelectorAll('.rp-rel-titlebtn')[0].click();
    await wait(30);
    assert.deepEqual(searched, ['1']);
    assert.equal(d.getElementById('rpRelHeading').textContent, 'Dune (2021)');
    assert.match(d.getElementById('rpRelStatus').textContent, /^4 releases\. Click a column to sort\.$/);
    assert.ok(!d.getElementById('rpRelControls').classList.contains('rp-hidden'));
    assert.ok(!d.getElementById('rpRelTable').classList.contains('rp-hidden'));
    // default order: seeders descending; « Unknown Movie » hidden unless « show unrelated titles » is ticked
    assert.deepEqual(rowTitles(d), ['Dune.2021.1080p.REMUX', 'Dune.2021.2160p.WEB-DL', 'Dune.2021.720p.HDTV']);
    const rejected = rowsOf(d)[0];
    assert.ok(rejected.classList.contains('rp-rel-rejected'));
    assert.match(rejected.textContent, /⚠ Not an upgrade/);
    const web = rowsOf(d)[1].querySelectorAll('td');
    assert.deepEqual([...web].map((x) => x.textContent), ['Dune.2021.2160p.WEB-DLEnglish', 'WEB-DL 2160p', '8.00 GB', '20 / 4', '3 d', 'IndexerA', 'Grab']);
    const usenet = rowsOf(d)[0].querySelectorAll('td');
    assert.equal(usenet[3].textContent, 'usenet');
    assert.equal(usenet[4].textContent, '');
    // the unrelated title comes back with its warning when asked
    const box = d.getElementById('rpRelUnrelated');
    box.checked = true;
    fire(d, box, 'change');
    assert.deepEqual(rowTitles(d), ['Dune.2021.1080p.REMUX', 'Dune.2021.1080p.BluRay', 'Dune.2021.2160p.WEB-DL', 'Dune.2021.720p.HDTV']);
    assert.match(rowsOf(d)[1].textContent, /French/);
    assert.match(rowsOf(d)[1].textContent, /⚠ Unknown Movie/);
    // a movie that has a file says so in the status line
    d.querySelectorAll('.rp-rel-titlebtn')[1].click();
    await wait(30);
    assert.deepEqual(searched, ['1', '2']);
    assert.match(d.getElementById('rpRelStatus').textContent, /Current file: Arrival\.2016\.mkv \(5\.00 GB\)\./);
});

await test('releases table: text filters, Enter in the filter does not submit, header sorts toggle and say their direction', async () => {
    const { d, saved } = await openMovies();
    d.querySelectorAll('.rp-rel-titlebtn')[0].click();
    await wait(30);
    const filter = d.getElementById('rpRelFilter');
    const unrelated = d.getElementById('rpRelUnrelated');
    unrelated.checked = true;
    fire(d, unrelated, 'change');
    // filter: all words must match title, quality, indexer or languages
    filter.value = 'english 2160p';
    fire(d, filter, 'input');
    assert.deepEqual(rowTitles(d), ['Dune.2021.2160p.WEB-DL']);
    filter.value = 'indexerb';
    fire(d, filter, 'input');
    assert.deepEqual(rowTitles(d), ['Dune.2021.1080p.BluRay']);
    filter.value = 'nothing-like-this';
    fire(d, filter, 'input');
    assert.equal(rowsOf(d).length, 0);
    filter.value = '';
    fire(d, filter, 'input');
    assert.equal(rowsOf(d).length, 4);
    // Enter in the search field never submits the settings form
    const ev = new d.defaultView.KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true });
    filter.dispatchEvent(ev);
    assert.equal(ev.defaultPrevented, true);
    assert.equal(saved.length, 0);
    // sorting: default seeders descending, shown on its header
    const header = (k) => d.querySelector(`#rpRelTable th button[data-k="${k}"]`);
    assert.match(header('seeders').textContent, /▼$/);
    assert.equal(header('seeders').closest('th').getAttribute('aria-sort'), 'descending');
    header('title').click();
    assert.deepEqual(rowTitles(d), ['Dune.2021.1080p.BluRay', 'Dune.2021.1080p.REMUX', 'Dune.2021.2160p.WEB-DL', 'Dune.2021.720p.HDTV']);
    assert.match(header('title').textContent, /▲$/);
    assert.equal(header('title').closest('th').getAttribute('aria-sort'), 'ascending');
    assert.equal(header('seeders').closest('th').getAttribute('aria-sort'), 'none');
    header('title').click();
    assert.deepEqual(rowTitles(d), ['Dune.2021.720p.HDTV', 'Dune.2021.2160p.WEB-DL', 'Dune.2021.1080p.REMUX', 'Dune.2021.1080p.BluRay']);
    header('indexer').click();
    assert.deepEqual(rowTitles(d), ['Dune.2021.2160p.WEB-DL', 'Dune.2021.1080p.BluRay', 'Dune.2021.720p.HDTV', 'Dune.2021.1080p.REMUX']);
    header('size').click();
    assert.equal(rowTitles(d)[0], 'Dune.2021.1080p.REMUX', 'numeric column starts descending');
    header('ageDays').click();
    assert.equal(rowTitles(d)[0], 'Dune.2021.720p.HDTV', 'oldest first when descending');
    assert.equal(rowTitles(d).at(-1), 'Dune.2021.1080p.REMUX', 'unknown age last');
});

await test('grab: confirmation carries the rejection warnings, cancels without a call, sends guid and indexer, reports failure', async () => {
    const grabs = [];
    const asked = [];
    const { d, w } = await openMovies({
        '/RecoPlus/Releases/Radarr/Grab': (o) => {
            const b = bodyOf(o);
            grabs.push(b);
            if (b.Guid === 'rel-1') { return Promise.reject(new Error('no response')); }
            return { ok: true };
        },
    });
    d.querySelectorAll('.rp-rel-titlebtn')[0].click();
    await wait(30);
    const answers = [false, true];
    w.confirm = (m) => { asked.push(m); return answers.shift(); };
    // reject a release with a rejection warning: the warning is repeated in the prompt, refusal sends nothing
    const remux = rowsOf(d)[0];
    const remuxBtn = remux.querySelector('button');
    remuxBtn.click();
    await wait(20);
    assert.equal(grabs.length, 0);
    assert.match(asked[0], /^Grab this release through Radarr\?/);
    assert.match(asked[0], /Dune\.2021\.1080p\.REMUX/);
    assert.match(asked[0], /20\.00 GB/);
    assert.match(asked[0], /Radarr rejected this release:\n- Not an upgrade\n\nGrab anyway\?/);
    // accept: grabbed, button says so and stays disabled
    remuxBtn.click();
    await wait(30);
    assert.deepEqual(grabs, [{ Guid: 'rel-4', IndexerId: 4 }]);
    assert.equal(remuxBtn.textContent, 'Sent ✓');
    assert.equal(remuxBtn.disabled, true);
    // a clean release: no rejection warning in the prompt; a refused call re-enables the button and says why
    const clean = rowsOf(d).find((tr) => /2160p\.WEB-DL/.test(tr.textContent));
    const cleanBtn = clean.querySelector('button');
    w.confirm = (m) => { asked.push(m); return true; };
    cleanBtn.click();
    await wait(30);
    assert.ok(!/rejected this release/.test(asked.at(-1)));
    assert.deepEqual(grabs.at(-1), { Guid: 'rel-1', IndexerId: 1 });
    assert.equal(cleanBtn.disabled, false);
    assert.equal(cleanBtn.textContent, 'Grab');
    assert.match(d.getElementById('rpRelStatus').textContent, /^Radarr refused: no response$/);
    assert.match(d.getElementById('rpRelStatus').className, /\bko\b/);
});

await test('series: episodes of the first real season loaded, whole season or one episode searched, season change resets the results', async () => {
    const requests = [];
    const { d } = await open(baseCfg, {
        ...EN,
        ...releaseRoutes({
            '/RecoPlus/Releases/Sonarr/Episodes': (o) => { requests.push(o.url); return EPISODES[query(o).get('seasonNumber')] || []; },
            '/RecoPlus/Releases/Sonarr/Releases': (o) => { requests.push(o.url); return RELEASES; },
        }),
    });
    await wait(30);
    d.querySelector('.rp-tab[data-tab="releases"]').click();
    await wait(30);
    d.getElementById('rpRelSeries').click();
    await wait(30);
    assert.equal(d.getElementById('rpRelSeries').getAttribute('aria-pressed'), 'true');
    assert.equal(d.getElementById('rpRelMovies').getAttribute('aria-pressed'), 'false');
    assert.equal(d.querySelector('.rp-rel-titlebtn').textContent, 'Severance (2022)10 / 18 episodes');
    assert.equal(d.getElementById('rpRelHeading').textContent, 'Pick a series on the left');
    d.querySelector('.rp-rel-titlebtn').click();
    await wait(30);
    assert.equal(d.getElementById('rpRelHeading').textContent, 'Severance (2022)');
    assert.ok(!d.getElementById('rpRelSeriesOpts').classList.contains('rp-hidden'));
    assert.deepEqual([...d.getElementById('rpRelSeason').options].map((o) => o.textContent), ['Specials', 'Season 1', 'Season 2']);
    assert.equal(d.getElementById('rpRelSeason').value, '1', 'specials skipped when a real season exists');
    assert.match(requests[0], /seriesId=10/);
    assert.match(requests[0], /seasonNumber=1/);
    assert.match(requests[0], /&lang=en/);
    const episode = d.getElementById('rpRelEpisode');
    assert.deepEqual([...episode.options].map((o) => o.textContent), ['Whole season', 'Episode 1: Good News About Hell', 'Episode 2: Half Loop']);
    assert.equal(episode.value, '', 'whole season by default');
    // whole season search
    d.getElementById('rpRelSearch').click();
    await wait(30);
    const whole = requests.at(-1);
    assert.match(whole, /\/RecoPlus\/Releases\/Sonarr\/Releases\?/);
    assert.match(whole, /seriesId=10/);
    assert.match(whole, /seasonNumber=1/);
    assert.ok(!/episodeNumber=/.test(whole), 'no episode chosen: whole season');
    assert.equal(rowsOf(d).length, 3, 'same unrelated filter applies to series');
    assert.ok(!d.getElementById('rpRelTable').classList.contains('rp-hidden'));
    // one episode
    episode.value = '2';
    d.getElementById('rpRelSearch').click();
    await wait(30);
    const one = requests.at(-1);
    assert.match(one, /episodeNumber=2/);
    assert.match(one, /seasonNumber=1/);
    // changing season reloads its episodes and hides the previous results
    const season = d.getElementById('rpRelSeason');
    season.value = '2';
    fire(d, season, 'change');
    await wait(30);
    const reload = requests.filter((u) => /Sonarr\/Episodes/.test(u)).at(-1);
    assert.match(reload, /seriesId=10/);
    assert.match(reload, /seasonNumber=2/);
    assert.deepEqual([...episode.options].map((o) => o.textContent), ['Whole season', 'Episode 1: Hello, Ms. Cobel']);
    assert.ok(d.getElementById('rpRelTable').classList.contains('rp-hidden'));
    assert.ok(d.getElementById('rpRelControls').classList.contains('rp-hidden'));
    assert.equal(rowsOf(d).length, 0);
    assert.equal(d.getElementById('rpRelStatus').textContent, '');
    // Refresh reloads the list and clears the selection
    await wait(20);
    const before = requests.length;
    d.getElementById('rpRelRefresh').click();
    await wait(30);
    assert.equal(requests.length, before, 'series list is not an episodes/releases call');
    assert.equal(d.getElementById('rpRelHeading').textContent, 'Pick a series on the left');
    assert.ok(d.getElementById('rpRelSeriesOpts').classList.contains('rp-hidden'));
});

await test('loading failures: list, search and episodes report the error instead of failing silently', async () => {
    const { d } = await open(baseCfg, {
        ...EN,
        ...releaseRoutes({
            '/RecoPlus/Releases/Radarr/Movies': () => Promise.reject(new Error('radarr down')),
        }),
    });
    await wait(30);
    d.querySelector('.rp-tab[data-tab="releases"]').click();
    await wait(30);
    assert.match(d.getElementById('rpRelStatus').textContent, /^Loading failed: radarr down$/);
    assert.match(d.getElementById('rpRelStatus').className, /\bko\b/);
    assert.equal(d.getElementById('rpRelTitles').textContent, 'No movies in Radarr.');

    const second = await openMovies({
        '/RecoPlus/Releases/Radarr/Releases': () => Promise.reject(new Error('indexers offline')),
        '/RecoPlus/Releases/Sonarr/Episodes': () => Promise.reject(new Error('no episodes')),
    });
    second.d.querySelector('.rp-rel-titlebtn').click();
    await wait(30);
    assert.equal(second.d.getElementById('rpRelStatus').textContent, 'Search failed: indexers offline');
    assert.ok(second.d.getElementById('rpRelTable').classList.contains('rp-hidden'));
    assert.ok(second.d.getElementById('rpRelControls').classList.contains('rp-hidden'));
    second.d.getElementById('rpRelSeries').click();
    await wait(30);
    second.d.querySelector('.rp-rel-titlebtn').click();
    await wait(30);
    assert.equal(second.d.getElementById('rpRelStatus').textContent, 'call failed');
});

await test('translations: the picker speaks the page\'s language (French page, German and Spanish dictionaries cover its keys)', async () => {
    const asked = [];
    const fr = await open({ ...baseCfg, Language: 'French' }, releaseRoutes());
    await wait(30);
    assert.equal(fr.d.querySelector('.rp-tab[data-tab="releases"]').textContent, FR['Releases']);
    assert.equal(fr.d.getElementById('rpRelHeading').textContent, FR['Pick a movie on the left']);
    const boxes = [...fr.d.querySelectorAll('.rp-pane[data-pane="releases"] .rp-box h3')].map((x) => x.textContent);
    assert.deepEqual(boxes, [FR['Radarr connection'], FR['Sonarr connection'], FR['Torrent file lists'], FR['Release picker']]);
    fr.w.confirm = (m) => { asked.push(m); return false; };
    fr.d.querySelector('.rp-tab[data-tab="releases"]').click();
    await wait(30);
    fr.d.getElementById('rpRadarrKeyClear').click();
    await wait(20);
    assert.equal(asked.at(-1), FR['Clear the saved Radarr key?']);
    fr.d.querySelector('.rp-rel-titlebtn').click();
    await wait(30);
    const headers = [...fr.d.querySelectorAll('#rpRelTable th')].map((x) => x.textContent.trim());
    for (const k of ['Release', 'Quality', 'Size', 'Seeders', 'Age', 'Indexer']) {
        assert.ok(headers.some((x) => x.startsWith(FR[k])), k + ': ' + headers.join(' | '));
    }
    assert.match(fr.d.getElementById('rpRelStatus').textContent, /^4 versions\./);
    // the keys built at run time by the picker are in all three dictionaries
    const pickerKeys = ['Releases', 'Radarr connection', 'Sonarr connection', 'Release picker', 'Pick a movie on the left', 'Pick a series on the left',
        'Season', 'Episode', 'Search', 'Whole season', 'Specials', 'Season {0}', 'Episode {0}', 'Episode {0}: {1}', 'No movies in Radarr.',
        'No series in Sonarr.', 'Missing', 'Have: {0}', '{0} / {1} episodes', 'Grab', 'Grab this release through {0}?', '{0} rejected this release:',
        'Grab anyway?', 'Sending…', 'Sent ✓', '{0} refused: {1}', 'Clear the saved Radarr key?', 'Clear the saved Sonarr key?',
        'Clear the saved torrent files token?'];
    for (const [lang, dict] of [['fr', FR], ['de', DE], ['es', ES]]) {
        assert.deepEqual(pickerKeys.filter((k) => !dict[k]), [], lang);
    }
});

finish();
