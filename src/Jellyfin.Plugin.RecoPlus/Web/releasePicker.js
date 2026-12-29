(function () {
    'use strict';
    var releasePickerHooked = false;
    function api() { return window.ApiClient; }
    function je() { return window.JellyfinEnhanced; }
    function el(tag, cls, text) {
        var e = document.createElement(tag);
        if (cls) { e.className = cls; }
        if (text !== undefined) { e.textContent = text; }
        return e;
    }

    // ---- Release picker in Jellyfin Enhanced's Seerr More Info modal

    function releaseApi(path, options) {
        var a = api();
        if (!a) { return Promise.reject(new Error('Jellyfin API unavailable')); }
        if (!options) { return a.getJSON(a.getUrl('RecoPlus/' + path)); }
        return new Promise(function (resolve, reject) {
            a.ajax(Object.assign({ url: a.getUrl('RecoPlus/' + path), dataType: 'json' }, options)).then(resolve, reject);
        });
    }

    function releaseSize(bytes) {
        var n = Number(bytes || 0);
        return n > 0 ? (n / 1e9).toFixed(2) + ' GB' : '';
    }

    function releasePickerStyles() {
        if (document.getElementById('recoplus-release-picker-style')) { return; }
        var s = document.createElement('style');
        s.id = 'recoplus-release-picker-style';
        s.textContent = '.recoplus-release-picker{margin:1em 0;padding:1em;border:1px solid color-mix(in srgb,currentColor 20%,transparent);border-radius:8px}'
            + '.recoplus-release-picker h3{margin:.1em 0 .6em}.recoplus-release-picker-controls{display:flex;gap:.6em;flex-wrap:wrap;align-items:end}'
            + '.recoplus-release-picker select,.recoplus-release-picker button{font:inherit}.recoplus-release-picker table{width:100%;margin-top:.8em;border-collapse:collapse}'
            + '.recoplus-release-picker td{padding:.45em;border-top:1px solid color-mix(in srgb,currentColor 14%,transparent);vertical-align:top}'
            + '.recoplus-release-picker .recoplus-release-title{font-weight:600}.recoplus-release-picker .recoplus-release-muted{opacity:.75;font-size:.9em}'
            + '.recoplus-release-picker .recoplus-release-rejected{opacity:.65}.recoplus-release-picker .recoplus-release-why{color:#e6a23c;font-size:.85em}';
        (document.head || document.documentElement).appendChild(s);
    }

    function releasePickerMount(modal) {
        return modal.querySelector('.je-more-info-button-group, .je-more-info-actions, .je-more-info-content, .modal-content') || modal;
    }

    function releasePickerPanel(tmdbId, mediaType, modal) {
        if (!modal || modal.querySelector('.recoplus-release-picker')) { return; }
        releasePickerStyles();
        var panel = el('section', 'recoplus-release-picker');
        panel.setAttribute('aria-label', 'Release picker');
        panel.appendChild(el('h3', '', 'Release picker'));
        var status = el('p', 'recoplus-release-picker-status', 'Looking for this title in Radarr or Sonarr…');
        status.setAttribute('role', 'status');
        panel.appendChild(status);
        var controls = el('div', 'recoplus-release-picker-controls');
        var table = el('table', 'recoplus-release-picker-table');
        panel.appendChild(controls);
        panel.appendChild(table);
        releasePickerMount(modal).appendChild(panel);
        releasePickerControls(tmdbId, mediaType, status, controls, table);
    }

    function releasePickerControls(tmdbId, mediaType, status, controls, table) {
    function message(text, error) { status.textContent = text; status.style.color = error ? 'var(--jf-palette-error-main, #ec6262)' : ''; }
    function option(label, value) { var o = document.createElement('option'); o.value = String(value); o.textContent = label; return o; }
    function render(rows, target) {
        table.textContent = '';
        if (!rows.length) { message('No releases found.'); return; }
        message(rows.length + ' releases');
        rows.forEach(function (r) {
            var tr = document.createElement('tr');
            if (r.rejections && r.rejections.length) { tr.className = 'recoplus-release-rejected'; }
            var td = document.createElement('td');
            td.className = 'recoplus-release-title';
            td.textContent = r.title || '';
            if (r.quality) { td.appendChild(el('div', 'recoplus-release-muted', r.quality)); }
            (r.rejections || []).forEach(function (x) { td.appendChild(el('div', 'recoplus-release-why', '⚠ ' + x)); });
            tr.appendChild(td);
            tr.appendChild(el('td', 'recoplus-release-muted', releaseSize(r.size)));
            tr.appendChild(el('td', 'recoplus-release-muted', r.protocol === 'torrent' ? String(r.seeders ?? '?') + ' seeders' : (r.protocol || '')));
            tr.appendChild(el('td', 'recoplus-release-muted', r.indexer || ''));
            var action = document.createElement('td');
            var grab = document.createElement('button');
            grab.type = 'button'; grab.className = 'raised emby-button'; grab.textContent = 'Grab';
            grab.addEventListener('click', function () {
                if (!confirm('Grab this release through ' + target.service + '?\n\n' + (r.title || ''))) { return; }
                grab.disabled = true; grab.textContent = 'Sending…';
                releaseApi('Releases/Picker/Grab', { type: 'POST', data: JSON.stringify({ MediaType: mediaType, TmdbId: tmdbId, Guid: r.guid, IndexerId: r.indexerId }), contentType: 'application/json' })
                    .then(function () { grab.textContent = 'Sent ✓'; }, function () { grab.disabled = false; grab.textContent = 'Grab'; message('Grab failed.', true); });
            });
            action.appendChild(grab); tr.appendChild(action); table.appendChild(tr);
        });
    }
    function search(target, season, episode) {
        table.textContent = ''; message('Searching indexers…');
        var q = 'Releases/Picker/Search?mediaType=' + encodeURIComponent(mediaType) + '&tmdbId=' + encodeURIComponent(tmdbId)
            + '&seasonNumber=' + encodeURIComponent(season || 0) + (episode ? '&episodeNumber=' + encodeURIComponent(episode) : '');
        releaseApi(q).then(function (rows) { render(Array.isArray(rows) ? rows : [], target); }, function () { message('Search failed.', true); });
    }
    function showTarget(target, autoSearch) {
        controls.textContent = '';
        if (mediaType === 'movie') {
            var b = document.createElement('button'); b.type = 'button'; b.className = 'raised emby-button'; b.textContent = 'Search releases';
            b.addEventListener('click', function () { search(target, 0, null); }); controls.appendChild(b);
            message('Found in Radarr: ' + target.title + '.');
            if (autoSearch) { search(target, 0, null); }
            return;
        }
        var season = document.createElement('select'); season.className = 'emby-select';
        (target.seasons || []).forEach(function (x) { season.appendChild(option(x.seasonNumber === 0 ? 'Specials' : 'Season ' + x.seasonNumber, x.seasonNumber)); });
        var episode = document.createElement('select'); episode.className = 'emby-select'; episode.appendChild(option('Whole season', ''));
        var searchButton = document.createElement('button'); searchButton.type = 'button'; searchButton.className = 'raised emby-button'; searchButton.textContent = 'Search releases';
        function episodes() {
            episode.innerHTML = ''; episode.appendChild(option('Whole season', ''));
            releaseApi('Releases/Picker/Episodes?mediaType=tv&tmdbId=' + encodeURIComponent(tmdbId) + '&seasonNumber=' + encodeURIComponent(season.value))
                .then(function (list) { (list || []).forEach(function (x) { episode.appendChild(option('Episode ' + x.episodeNumber + (x.title ? ': ' + x.title : ''), x.episodeNumber)); }); });
        }
        season.addEventListener('change', episodes); searchButton.addEventListener('click', function () { search(target, season.value, episode.value); });
        controls.appendChild(el('label', '', 'Season')); controls.appendChild(season); controls.appendChild(el('label', '', 'Episode')); controls.appendChild(episode); controls.appendChild(searchButton);
        episodes(); message('Found in Sonarr: ' + target.title + '.');
    }
    function lookup() {
        return releaseApi('Releases/Picker/Lookup?mediaType=' + encodeURIComponent(mediaType) + '&tmdbId=' + encodeURIComponent(tmdbId));
    }
    function waitForArr(attempt) {
        lookup().then(function (target) { showTarget(target, true); }, function () {
            if (attempt >= 15) {
                controls.textContent = '';
                message('Added/requested. Radarr or Sonarr is still preparing it; try again shortly.');
                return;
            }
            setTimeout(function () { waitForArr(attempt + 1); }, 2000);
        });
    }
    function addAndSearch() {
        controls.textContent = '';
        var add = document.createElement('button'); add.type = 'button'; add.className = 'raised emby-button'; add.textContent = 'Add to Radarr/Sonarr and search';
        add.disabled = true; controls.appendChild(add); message('Adding through Seerr…');
        releaseApi('Releases/Picker/Add', { type: 'POST', data: JSON.stringify({ MediaType: mediaType, TmdbId: tmdbId }), contentType: 'application/json' })
            .then(function () { message('Added/requested. Waiting for Radarr or Sonarr…'); waitForArr(0); }, function () {
                add.disabled = false; message('Could not add this title through Seerr.', true);
            });
    }
    lookup().then(showTarget, function () {
        controls.textContent = '';
        var add = document.createElement('button'); add.type = 'button'; add.className = 'raised emby-button'; add.textContent = 'Add to Radarr/Sonarr and search';
        add.addEventListener('click', addAndSearch); controls.appendChild(add);
        message('This title is not in Radarr or Sonarr yet.');
    });
    }

    function injectReleasePicker(tmdbId, mediaType) {
        var tries = 0;
        function find() {
            var modal = document.querySelector('.je-more-info-modal');
            if (modal) { releasePickerPanel(tmdbId, mediaType, modal); return; }
            if (++tries < 30) { setTimeout(find, 100); }
        }
        find();
    }

    function installReleasePicker() {
        var j = je();
        if (releasePickerHooked || !j || !j.jellyseerrMoreInfo || typeof j.jellyseerrMoreInfo.open !== 'function') { return; }
        var original = j.jellyseerrMoreInfo.open;
        j.jellyseerrMoreInfo.open = function (tmdbId, mediaType) {
            var result = original.apply(this, arguments);
            setTimeout(function () { injectReleasePicker(tmdbId, mediaType); }, 20);
            return result;
        };
        releasePickerHooked = true;
    }


    var releasePickerTimer = setInterval(function () {
        if (releasePickerHooked) { clearInterval(releasePickerTimer); return; }
        var j = je();
        if (j && j.jellyseerrMoreInfo && typeof j.jellyseerrMoreInfo.open === 'function') { installReleasePicker(); }
    }, 250);
})();
