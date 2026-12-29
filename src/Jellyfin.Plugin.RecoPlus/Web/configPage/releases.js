import { fixed, t, tf } from './i18n.js';
import { $, api, el, page } from './util.js';

// Radarr (movies) and Sonarr (series) release picker: interactive search and grab through the Arr APIs. Lists are
// loaded when the tab is first opened or Refresh is clicked; selecting a movie searches at once, selecting a series
// loads the episodes of the chosen season and the Search button runs the interactive search.
var service = 'radarr';
var titles = {};
var loading = {};
var current = null;
var rows = [];
var sortKey = 'seeders';
var sortDir = -1;
var searchToken = 0;
var episodesToken = 0;
var wired = false;

function serviceName(svc) { return svc === 'sonarr' ? 'Sonarr' : 'Radarr'; }
function endpoint(svc, path) { return 'Releases/' + serviceName(svc) + '/' + path; }
function gb(bytes) { return fixed(Number(bytes || 0) / 1e9, 2) + ' GB'; }
function say(id, ok, text) { var e = $('#' + id); e.className = 'rp-result ' + (ok === null ? 'mute' : (ok ? 'ok' : 'ko')); e.textContent = text; }
function errText(e) { return (e && (e.message || e.error)) || t('call failed'); }

function refreshReleaseStatus() {
    return api('GET', 'Releases/Status').then(function (s) {
        if (s && s.radarr) { $('#rpRadarrKeyState').textContent = s.radarr.apiKey || ''; }
        if (s && s.sonarr) { $('#rpSonarrKeyState').textContent = s.sonarr.apiKey || ''; }
        if (s && s.torrentMeta) { $('#rpTorrentMetaTokenState').textContent = s.torrentMeta.apiKey || ''; }
    }, function () {
        $('#rpRadarrKeyState').textContent = t('call failed');
        $('#rpSonarrKeyState').textContent = t('call failed');
        $('#rpTorrentMetaTokenState').textContent = t('call failed');
    });
}

function wireService(name, keyId, urlId, testId, clearId, resultId, clearText) {
    $('#' + testId).addEventListener('click', function () {
        say(resultId, null, t('testing…'));
        api('POST', 'Releases/' + name + '/Test', { Url: $('#' + urlId).value, ApiKey: $('#' + keyId).value })
            .then(function (r) { say(resultId, r.ok, (r.ok ? '✔ ' : '✖ ') + r.message + (r.ok ? t(' — remember to Save.') : '')); },
                function () { say(resultId, false, '✖ ' + t('call failed')); });
    });
    $('#' + clearId).addEventListener('click', function () {
        if (confirm(clearText)) { api('POST', 'Secret', { Name: name + 'ApiKey', Value: '' }).then(refreshReleaseStatus); }
    });
}

function headingFor(svc) {
    if (svc === 'sonarr') { return t('Pick a series on the left'); }
    return t('Pick a movie on the left');
}
function emptyListText(svc) {
    if (svc === 'sonarr') { return t('No series in Sonarr.'); }
    return t('No movies in Radarr.');
}
function markActive(btn) {
    $('#rpRelTitles').querySelectorAll('.rp-rel-titlebtn').forEach(function (b) { b.classList.toggle('on', b === btn); });
}
function clearSelection() {
    current = null;
    rows = [];
    searchToken += 1;
    episodesToken += 1;
    var rowsEl = $('#rpRelRows');
    rowsEl.innerHTML = '';
    $('#rpRelSeriesOpts').classList.add('rp-hidden');
    $('#rpRelControls').classList.add('rp-hidden');
    $('#rpRelTable').classList.add('rp-hidden');
    $('#rpRelFilter').value = '';
    $('#rpRelUnrelated').checked = false;
    $('#rpRelHeading').textContent = headingFor(service);
}

function renderTitles() {
    var host = $('#rpRelTitles');
    host.innerHTML = '';
    var list = titles[service];
    if (!list) { host.appendChild(el('p', { 'class': 'rp-rel-empty mute' }, t('Loading…'))); return; }
    if (!list.length) { host.appendChild(el('p', { 'class': 'rp-rel-empty mute' }, emptyListText(service))); return; }
    list.forEach(function (item) {
        var btn = el('button', { type: 'button', 'class': 'rp-rel-titlebtn' + (current && current.id === item.id ? ' on' : '') });
        btn.appendChild(el('span', {}, item.title + (item.year ? ' (' + item.year + ')' : '')));
        var sub = service === 'sonarr' ? tf('{0} / {1} episodes', item.episodeFileCount || 0, item.episodeCount || 0)
            : (item.hasFile ? tf('Have: {0}', gb(item.size)) : t('Missing'));
        btn.appendChild(el('small', {}, sub));
        btn.addEventListener('click', function () { if (service === 'sonarr') { selectSeries(item, btn); } else { selectMovie(item, btn); } });
        host.appendChild(btn);
    });
}

function loadTitles(force) {
    var svc = service;
    if (!force && titles[svc]) { renderTitles(); return; }
    if (loading[svc]) { return; }
    loading[svc] = true;
    say('rpRelStatus', null, t('Loading…'));
    clearSelection();
    if (force) { delete titles[svc]; }
    renderTitles();
    api('GET', endpoint(svc, svc === 'sonarr' ? 'Series' : 'Movies')).then(function (list) {
        loading[svc] = false;
        titles[svc] = Array.isArray(list) ? list : [];
        if (svc === service) { renderTitles(); say('rpRelStatus', null, ''); }
    }, function (e) {
        loading[svc] = false;
        if (svc === service) { titles[svc] = []; renderTitles(); say('rpRelStatus', false, tf('Loading failed: {0}', errText(e))); }
    });
}

function setService(svc) {
    service = svc;
    $('#rpRelMovies').classList.toggle('rp-rel-active', svc === 'radarr');
    $('#rpRelMovies').setAttribute('aria-pressed', String(svc === 'radarr'));
    $('#rpRelSeries').classList.toggle('rp-rel-active', svc === 'sonarr');
    $('#rpRelSeries').setAttribute('aria-pressed', String(svc === 'sonarr'));
    clearSelection();
    say('rpRelStatus', null, '');
    loadTitles(false);
}

function showResults(item) {
    var text = tf('{0} releases. Click a column to sort.', rows.length);
    if (item.hasFile && item.file) { text += ' ' + tf('Current file: {0} ({1}).', item.file, gb(item.size)); }
    say('rpRelStatus', null, text);
    $('#rpRelControls').classList.remove('rp-hidden');
    $('#rpRelTable').classList.remove('rp-hidden');
    renderReleases();
}

function selectMovie(movie, btn) {
    current = movie;
    markActive(btn);
    $('#rpRelHeading').textContent = movie.title + (movie.year ? ' (' + movie.year + ')' : '');
    $('#rpRelSeriesOpts').classList.add('rp-hidden');
    $('#rpRelControls').classList.add('rp-hidden');
    $('#rpRelTable').classList.add('rp-hidden');
    $('#rpRelRows').innerHTML = '';
    var token = ++searchToken;
    var saved = movie;
    say('rpRelStatus', null, saved.hasFile && saved.file
        ? tf('Current file: {0} ({1}). Searching indexers…', saved.file, gb(saved.size))
        : t('Searching indexers… (can take up to a minute)'));
    api('GET', endpoint('radarr', 'Releases?movieId=' + encodeURIComponent(saved.id))).then(function (list) {
        if (token !== searchToken || current !== saved) { return; }
        rows = Array.isArray(list) ? list : [];
        showResults(saved);
    }, function (e) {
        if (token === searchToken && current === saved) { say('rpRelStatus', false, tf('Search failed: {0}', errText(e))); }
    });
}

function loadEpisodes(series, seasonNumber) {
    var token = ++episodesToken;
    var sel = $('#rpRelEpisode');
    sel.innerHTML = '';
    sel.appendChild(el('option', { value: '' }, t('Whole season')));
    api('GET', endpoint('sonarr', 'Episodes?seriesId=' + encodeURIComponent(series.id) + '&seasonNumber=' + encodeURIComponent(seasonNumber))).then(function (list) {
        if (token !== episodesToken || current !== series) { return; }
        (Array.isArray(list) ? list : []).forEach(function (ep) {
            var label = ep.title ? tf('Episode {0}: {1}', ep.episodeNumber, ep.title) : tf('Episode {0}', ep.episodeNumber);
            sel.appendChild(el('option', { value: String(ep.episodeNumber) }, label));
        });
    }, function () {
        if (token === episodesToken && current === series) { say('rpRelStatus', false, t('call failed')); }
    });
}

function selectSeries(series, btn) {
    current = series;
    markActive(btn);
    $('#rpRelHeading').textContent = series.title + (series.year ? ' (' + series.year + ')' : '');
    $('#rpRelSeriesOpts').classList.remove('rp-hidden');
    $('#rpRelControls').classList.add('rp-hidden');
    $('#rpRelTable').classList.add('rp-hidden');
    $('#rpRelRows').innerHTML = '';
    rows = [];
    searchToken += 1;
    var sel = $('#rpRelSeason');
    sel.innerHTML = '';
    var seasons = Array.isArray(series.seasons) && series.seasons.length ? series.seasons : [{ seasonNumber: 1 }];
    seasons.forEach(function (se) {
        var label = se.seasonNumber === 0 ? t('Specials') : tf('Season {0}', se.seasonNumber);
        sel.appendChild(el('option', { value: String(se.seasonNumber) }, label));
    });
    var preferred = seasons.filter(function (x) { return x.seasonNumber > 0; })[0] || seasons[0];
    sel.value = String(preferred.seasonNumber);
    say('rpRelStatus', null, '');
    loadEpisodes(series, preferred.seasonNumber);
}

function seasonChanged() {
    if (!current || service !== 'sonarr') { return; }
    var number = parseInt($('#rpRelSeason').value, 10);
    if (isNaN(number)) { return; }
    rows = [];
    searchToken += 1;
    $('#rpRelControls').classList.add('rp-hidden');
    $('#rpRelTable').classList.add('rp-hidden');
    $('#rpRelRows').innerHTML = '';
    say('rpRelStatus', null, '');
    loadEpisodes(current, number);
}

function searchSeries() {
    if (!current || service !== 'sonarr') { return; }
    var series = current;
    var number = parseInt($('#rpRelSeason').value, 10);
    if (isNaN(number)) { return; }
    var ep = $('#rpRelEpisode').value;
    var token = ++searchToken;
    $('#rpRelControls').classList.add('rp-hidden');
    $('#rpRelTable').classList.add('rp-hidden');
    $('#rpRelRows').innerHTML = '';
    say('rpRelStatus', null, t('Searching indexers… (can take up to a minute)'));
    var path = 'Releases?seriesId=' + encodeURIComponent(series.id) + '&seasonNumber=' + encodeURIComponent(number) + (ep ? '&episodeNumber=' + encodeURIComponent(ep) : '');
    api('GET', endpoint('sonarr', path)).then(function (list) {
        if (token !== searchToken || current !== series) { return; }
        rows = Array.isArray(list) ? list : [];
        showResults(series);
    }, function (e) {
        if (token === searchToken && current === series) { say('rpRelStatus', false, tf('Search failed: {0}', errText(e))); }
    });
}

function sortBy(key) {
    sortDir = sortKey === key ? -sortDir : (key === 'title' || key === 'indexer' ? 1 : -1);
    sortKey = key;
    renderReleases();
}

function updateHeaders() {
    page.querySelectorAll('#rpRelTable th button[data-k]').forEach(function (b) {
        if (!b.__label) { b.__label = b.textContent; }
        var on = sortKey === b.getAttribute('data-k');
        b.textContent = b.__label + (on ? (sortDir > 0 ? ' ▲' : ' ▼') : '');
        var th = b.closest('th');
        if (th) { th.setAttribute('aria-sort', on ? (sortDir > 0 ? 'ascending' : 'descending') : 'none'); }
    });
}

function compareValues(a, b) {
    var x = a[sortKey], y = b[sortKey];
    if (x === null || x === undefined) { x = -1; }
    if (y === null || y === undefined) { y = -1; }
    if (typeof x === 'number' && typeof y === 'number') { return (x - y) * sortDir; }
    x = String(x).toLowerCase();
    y = String(y).toLowerCase();
    return (x > y ? 1 : x < y ? -1 : 0) * sortDir;
}

function releaseRow(release) {
    var tr = el('tr', release.rejections && release.rejections.length ? { 'class': 'rp-rel-rejected' } : {});
    var titleTd = el('td', { 'class': 'rp-rel-titlecell' }, release.title);
    if (release.languages && release.languages.length) { titleTd.appendChild(el('div', { 'class': 'mute' }, release.languages.join(', '))); }
    (release.rejections || []).forEach(function (x) { titleTd.appendChild(el('div', { 'class': 'rp-rel-why' }, '⚠ ' + x)); });
    tr.appendChild(titleTd);
    tr.appendChild(el('td', {}, release.quality || ''));
    tr.appendChild(el('td', { 'class': 'rp-rel-num' }, gb(release.size)));
    var peers = release.protocol === 'torrent'
        ? tf('{0} / {1}', release.seeders === null || release.seeders === undefined ? '?' : release.seeders,
            release.leechers === null || release.leechers === undefined ? '?' : release.leechers)
        : t('usenet');
    tr.appendChild(el('td', { 'class': 'rp-rel-num' }, peers));
    var age = release.ageDays === null || release.ageDays === undefined ? '' : tf('{0} d', fixed(release.ageDays, Number.isInteger(release.ageDays) ? 0 : 1));
    tr.appendChild(el('td', { 'class': 'rp-rel-num' }, age));
    tr.appendChild(el('td', {}, release.indexer || ''));
    var grab = el('button', { type: 'button', 'class': 'raised emby-button rp-rel-grab' }, t('Grab'));
    grab.addEventListener('click', function () { doGrab(release, grab); });
    var action = el('td');
    action.appendChild(grab);
    tr.appendChild(action);
    return tr;
}

function renderReleases() {
    var words = String($('#rpRelFilter').value || '').toLowerCase().split(/\s+/).filter(Boolean);
    var showRejected = $('#rpRelUnrelated').checked;
    var shown = rows.filter(function (r) {
        if (!showRejected && (r.rejections || []).some(function (x) { return /^Unknown (Movie|Series)/.test(x); })) { return false; }
        if (!words.length) { return true; }
        var hay = [r.title, r.quality, r.indexer].concat(r.languages || []).join(' ').toLowerCase();
        return words.every(function (w) { return hay.indexOf(w) >= 0; });
    }).sort(compareValues);
    var host = $('#rpRelRows');
    host.innerHTML = '';
    shown.forEach(function (r) { host.appendChild(releaseRow(r)); });
    updateHeaders();
}

function doGrab(release, btn) {
    var svc = service;
    var name = serviceName(svc);
    var msg = tf('Grab this release through {0}?', name) + '\n\n' + release.title + '\n' + gb(release.size);
    if (release.rejections && release.rejections.length) {
        msg += '\n\n' + tf('{0} rejected this release:', name) + '\n- ' + release.rejections.join('\n- ') + '\n\n' + t('Grab anyway?');
    }
    if (!confirm(msg)) { return; }
    btn.disabled = true;
    btn.textContent = t('Sending…');
    api('POST', endpoint(svc, 'Grab'), { Guid: release.guid, IndexerId: release.indexerId }).then(function () {
        btn.textContent = t('Sent ✓');
    }, function (e) {
        btn.disabled = false;
        btn.textContent = t('Grab');
        say('rpRelStatus', false, tf('{0} refused: {1}', name, errText(e)));
    });
}

function wireReleases() {
    if (wired) { return; }
    wired = true;
    $('#rpRelMovies').addEventListener('click', function () { setService('radarr'); });
    $('#rpRelSeries').addEventListener('click', function () { setService('sonarr'); });
    $('#rpRelRefresh').addEventListener('click', function () { loadTitles(true); });
    $('#rpRelSeason').addEventListener('change', seasonChanged);
    $('#rpRelSearch').addEventListener('click', searchSeries);
    $('#rpRelFilter').addEventListener('input', renderReleases);
    $('#rpRelFilter').addEventListener('keydown', function (e) { if (e.key === 'Enter') { e.preventDefault(); } });
    $('#rpRelUnrelated').addEventListener('change', renderReleases);
    page.querySelectorAll('#rpRelTable th button[data-k]').forEach(function (b) {
        b.addEventListener('click', function () { sortBy(b.getAttribute('data-k')); });
    });
    wireService('Radarr', 'rpRadarrKey', 'rp_c_RadarrUrl', 'rpRadarrTest', 'rpRadarrKeyClear', 'rpRadarrTestResult', t('Clear the saved Radarr key?'));
    wireService('Sonarr', 'rpSonarrKey', 'rp_c_SonarrUrl', 'rpSonarrTest', 'rpSonarrKeyClear', 'rpSonarrTestResult', t('Clear the saved Sonarr key?'));
    $('#rpTorrentMetaTokenClear').addEventListener('click', function () {
        if (confirm(t('Clear the saved torrent files token?'))) { api('POST', 'Secret', { Name: 'TorrentMetaToken', Value: '' }).then(refreshReleaseStatus); }
    });
    page.querySelector('.rp-tab[data-tab="releases"]').addEventListener('click', function () { loadTitles(false); });
}

export { refreshReleaseStatus, wireReleases };
