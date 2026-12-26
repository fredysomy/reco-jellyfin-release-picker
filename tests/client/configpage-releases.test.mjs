// Tests of the release picker in the settings page: node tests/client/configpage-releases.test.mjs (jsdom required).
import assert from 'node:assert/strict';
import { test, wait, finish } from './harness.mjs';
import { open, cfg, FR, DE, ES, submit } from './configpage.harness.mjs';

const EN = { '/RecoPlus/I18n': { lang: 'en', dict: {} } };
const baseCfg = { ...cfg, Language: 'English', RadarrUrl: 'http://radarr:7878', SonarrUrl: 'http://sonarr:8989' };
const query = (o) => new URL(o.url, 'http://test').searchParams;
const bodyOf = (o) => (o.data ? JSON.parse(o.data) : null);
const fire = (d, e, type) => e.dispatchEvent(new d.defaultView.Event(type, { bubbles: true }));

const STATUS = {
    radarr: { url: 'http://radarr:7878', apiKey: 'set (…1234)' },
    sonarr: { url: 'http://sonarr:8989', apiKey: 'not set' },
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
    assert.equal(d.querySelectorAll('#rpForm .rp-pane[data-pane="releases"] .rp-box').length, 3);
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
    const states = { Radarr: 'not set', Sonarr: 'not set' };
    const { d, saved, calls } = await open(baseCfg, {
        ...EN,
        '/RecoPlus/Releases/Status': () => ({
            radarr: { url: 'http://radarr:7878', apiKey: states.Radarr },
            sonarr: { url: 'http://sonarr:8989', apiKey: states.Sonarr },
        }),
        '/RecoPlus/Secret': (o) => {
            const b = bodyOf(o);
            secretPosts.push(b);
            const svc = b.Name.replace(/ApiKey$/, '');
            if (svc === 'Radarr' || svc === 'Sonarr') { states[svc] = b.Value ? 'set (…' + b.Value.slice(-4) + ')' : 'not set'; }
            return { state: 'set' };
        },
    });
    await wait(30);
    assert.equal(d.getElementById('rp_c_RadarrUrl').value, 'http://radarr:7878');
    assert.equal(d.getElementById('rp_c_SonarrUrl').value, 'http://sonarr:8989');
    assert.equal(d.getElementById('rpRadarrKey').value, '', 'no saved key in the field');
    assert.equal(d.getElementById('rpRadarrKeyState').textContent, 'not set');
    assert.equal(d.getElementById('rpSonarrKeyState').textContent, 'not set');
    d.getElementById('rp_c_RadarrUrl').value = 'http://radarr.internal:7878';
    d.getElementById('rp_c_SonarrUrl').value = 'http://sonarr.internal:8989';
    d.getElementById('rpRadarrKey').value = 'radarr-secret-9876';
    d.getElementById('rpSonarrKey').value = 'sonarr-secret-4321';
    await submit(d);
    assert.equal(saved.length, 1);
    assert.equal(saved[0].RadarrUrl, 'http://radarr.internal:7878');
    assert.equal(saved[0].SonarrUrl, 'http://sonarr.internal:8989');
    assert.deepEqual(secretPosts, [
        { Name: 'RadarrApiKey', Value: 'radarr-secret-9876', For: 'http://radarr.internal:7878' },
        { Name: 'SonarrApiKey', Value: 'sonarr-secret-4321', For: 'http://sonarr.internal:8989' },
    ]);
    assert.equal(d.getElementById('rpRadarrKey').value, '', 'cleared after save');
    assert.equal(d.getElementById('rpSonarrKey').value, '', 'cleared after save');
    assert.equal(d.getElementById('rpRadarrKeyState').textContent, 'set (…9876)');
    assert.equal(d.getElementById('rpSonarrKeyState').textContent, 'set (…4321)');
    const statusCall = calls.filter((u) => u.startsWith('/RecoPlus/Releases/Status')).length;
    assert.ok(statusCall >= 2, 'state refreshed after save');
});

finish();
