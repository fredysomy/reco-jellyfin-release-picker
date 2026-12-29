(function () {
    'use strict';
    var releasePickerHooked = false;
    var api = function () { return window.ApiClient; }, je = function () { return window.JellyfinEnhanced; };
    var el = window.__recoPlusCreate || function (tag, cls, text) {
        var e = document.createElement(tag);
        if (cls) { e.className = cls; }
        if (text !== undefined) { e.textContent = text; }
        return e;
    };
    var releaseFileCache = {};
    var releaseDrawer = null, releaseDrawerTitle = null, releaseDrawerDetails = null, releaseDrawerFiles = null;
    var releaseDrawerState = { mediaType: 'movie', tmdbId: null };

    // ---- API, formatting and messages

    function releaseErrorMessage(e) {
        if (!e) { return 'request failed'; }
        if (typeof e === 'string') { return e; }
        if (e.responseJSON && e.responseJSON.message) { return String(e.responseJSON.message); }
        if (e.error) {
            if (typeof e.error === 'string') { return e.error; }
            if (typeof e.error.message === 'string') { return e.error.message; }
        }
        var text = e.responseText || e.message || e.statusText;
        if (typeof text === 'string') {
            try {
                var parsed = JSON.parse(text);
                if (parsed && typeof parsed.message === 'string') { return parsed.message; }
                if (parsed && typeof parsed.error === 'string') { return parsed.error; }
            } catch (ignored) { /* plain text error body */ }
            return text;
        }
        return 'request failed';
    }
    function releaseApi(path, options) {
        var a = api();
        if (!a) { return Promise.reject(new Error('Jellyfin API unavailable')); }
        if (!options) { return a.getJSON(a.getUrl('RecoPlus/' + path)); }
        return new Promise(function (resolve, reject) {
            a.ajax(Object.assign({ url: a.getUrl('RecoPlus/' + path), dataType: 'json' }, options))
                .then(resolve, function (e) { reject(new Error(releaseErrorMessage(e))); });
        });
    }
    function fmtBytes(bytes) {
        var n = Number(bytes) || 0;
        if (n >= 1e9) { return (n / 1e9).toFixed(2) + ' GB'; }
        if (n >= 1e6) { return (n / 1e6).toFixed(1) + ' MB'; }
        if (n >= 1e3) { return (n / 1e3).toFixed(0) + ' KB'; }
        return n + ' B';
    }
    function fmtVal(v) {
        if (v === null || v === undefined || v === '') { return '–'; }
        if (typeof v === 'boolean') { return v ? 'Yes' : 'No'; }
        if (Array.isArray(v)) { return v.length ? v.map(fmtVal).join(', ') : '–'; }
        if (typeof v === 'object') { return JSON.stringify(v); }
        return String(v);
    }
    function seasonLabel(n) { return n === 0 ? 'Specials' : 'S' + n; }

    // ---- styles, panel and controls

    function releasePickerStyles() {
        if (document.getElementById('recoplus-release-picker-style')) { return; }
        var s = document.createElement('style');
        s.id = 'recoplus-release-picker-style';
        s.textContent = '.recoplus-release-picker{margin:1em 0;padding:1em;border:1px solid color-mix(in srgb,currentColor 20%,transparent);border-radius:8px}'
            + '.recoplus-release-picker h3{margin:.1em 0 .6em}.recoplus-release-picker-controls{display:flex;gap:.6em;flex-wrap:wrap;align-items:end;margin-top:.6em}'
            + '.recoplus-release-picker select,.recoplus-release-picker button{font:inherit}.recoplus-release-table{width:100%;margin-top:.8em;border-collapse:collapse}'
            + '.recoplus-release-table th{text-align:left;color:color-mix(in srgb,currentColor 65%,transparent);font-weight:600;white-space:nowrap;padding:.45em;border-bottom:1px solid color-mix(in srgb,currentColor 18%,transparent)}'
            + '.recoplus-release-table td{padding:.45em;border-top:1px solid color-mix(in srgb,currentColor 14%,transparent);vertical-align:top}'
            + '.recoplus-release-title{font-weight:600;word-break:break-word}.recoplus-release-muted{opacity:.75;font-size:.9em}.recoplus-release-rejected{opacity:.65}.recoplus-release-why{color:#e6a23c;font-size:.85em;word-break:break-word}'
            + '.recoplus-release-table td.recoplus-release-num{text-align:right;white-space:nowrap}.recoplus-release-k{display:none}.recoplus-release-actions{display:flex;gap:.35em;flex-wrap:wrap;white-space:nowrap}'
            + '.recoplus-release-btn{background:color-mix(in srgb,currentColor 12%,transparent);color:inherit;border:0;border-radius:8px;padding:.35em .65em;cursor:pointer;font:600 .85em system-ui,sans-serif}'
            + '.recoplus-release-why-list{margin:0;padding-left:1.2em;color:#e6a23c;font-size:.88em}'
            + '.recoplus-release-drawer{position:fixed;top:0;right:0;bottom:0;width:min(560px,100vw);background:var(--jf-palette-background-paper,#0f172a);color:var(--jf-palette-text-primary,#e5e7eb);border-left:1px solid color-mix(in srgb,currentColor 18%,transparent);z-index:10000;display:none;flex-direction:column;box-shadow:-8px 0 30px #0008}'
            + '.recoplus-release-drawer.open{display:flex}.recoplus-release-drawer-head{display:flex;align-items:flex-start;gap:10px;padding:12px 14px;border-bottom:1px solid color-mix(in srgb,currentColor 18%,transparent)}'
            + '.recoplus-release-drawer-head h2{font-size:14px;margin:0;flex:1;word-break:break-word}.recoplus-release-drawer-head button{background:color-mix(in srgb,currentColor 14%,transparent);color:inherit;border:0;border-radius:8px;padding:6px 10px;cursor:pointer;font:600 12px system-ui,sans-serif}'
            + '.recoplus-release-drawer-body{overflow:auto;padding:12px 14px 30px}.recoplus-release-section{margin-bottom:14px}.recoplus-release-section h3{font-size:12px;text-transform:uppercase;letter-spacing:.04em;opacity:.7;margin:0 0 6px}'
            + '.recoplus-release-kv{display:grid;grid-template-columns:minmax(120px,38%) 1fr;gap:4px 10px;font-size:13px}.recoplus-release-kv .key{opacity:.7}.recoplus-release-kv .val{word-break:break-word}.recoplus-release-kv .val a{color:var(--jf-palette-primary-main,#93c5fd)}'
            + '.recoplus-release-files-panel{border-top:1px solid color-mix(in srgb,currentColor 18%,transparent);padding-top:10px}.recoplus-release-files-title{font-size:12px;text-transform:uppercase;letter-spacing:.04em;opacity:.7;margin:0 0 6px}'
            + '.recoplus-release-file-row{display:grid;grid-template-columns:1fr auto;gap:8px;padding:5px 0;border-bottom:1px solid color-mix(in srgb,currentColor 14%,transparent);font-size:12px}'
            + '.recoplus-release-file-row .path{word-break:break-word}.recoplus-release-file-row .size{opacity:.7;white-space:nowrap}.recoplus-release-badge{display:inline-block;font-size:10px;padding:1px 6px;border-radius:999px;background:#1f2937;color:#9ca3af;margin-left:5px}.recoplus-release-badge.vid{background:#1e3a8a;color:#bfdbfe}.recoplus-release-badge.sub{background:#3b0764;color:#e9d5ff}'
            + '.recoplus-release-raw{white-space:pre-wrap;word-break:break-word;background:color-mix(in srgb,currentColor 8%,transparent);padding:8px;border-radius:8px;font-size:11px;max-height:340px;overflow:auto}'
            + '.recoplus-release-details summary{cursor:pointer;color:var(--jf-palette-primary-main,#93c5fd)}.recoplus-release-spinner{display:inline-block;width:14px;height:14px;border:2px solid #6366f1;border-right-color:transparent;border-radius:50%;animation:recoplus-release-spin .8s linear infinite;vertical-align:-2px;margin-right:6px}'
            + '@keyframes recoplus-release-spin{to{transform:rotate(360deg)}}'
            + '@media (max-width:720px){.recoplus-release-table thead{display:none}.recoplus-release-table,.recoplus-release-table tbody{display:block}.recoplus-release-table tr{display:grid;grid-template-columns:1fr 1fr 1fr;gap:6px 10px;padding:12px;margin-bottom:10px;background:color-mix(in srgb,currentColor 10%,transparent);border-radius:12px}'
            + '.recoplus-release-table td{display:block;padding:0;border:0;text-align:left!important}.recoplus-release-table td.recoplus-release-titlecell{grid-column:1/-1;font-weight:600;font-size:13px}'
            + '.recoplus-release-table td.recoplus-release-idx{grid-column:1/3;align-self:center}.recoplus-release-table td.recoplus-release-actions{grid-column:1/-1}.recoplus-release-actions button{flex:1;padding:9px 6px;font-size:12px}'
            + '.recoplus-release-k{display:block;opacity:.7;font-size:11px;text-transform:uppercase;letter-spacing:.03em}.recoplus-release-rejected td{opacity:1}.recoplus-release-rejected{opacity:.8}.recoplus-release-drawer{width:100vw;max-width:100vw;border-left:0}}';
        (document.head || document.documentElement).appendChild(s);
    }
    function releasePickerMount(modal) {
        return modal.querySelector('.je-more-info-button-group, .je-more-info-actions, .je-more-info-content, .modal-content') || modal;
    }
    function setReleaseStatus(ctx, text, error) {
        ctx.status.textContent = text;
        ctx.status.style.color = error ? 'var(--jf-palette-error-main, #ec6262)' : '';
    }
    function releaseOption(label, value) {
        var o = document.createElement('option');
        o.value = String(value);
        o.textContent = label;
        return o;
    }
    function releasePickerPanel(tmdbId, mediaType, modal, openPicker) {
        if (!modal || modal.querySelector('.recoplus-release-picker')) { return; }
        releasePickerStyles();
        ensureReleaseDrawer();
        var panel = el('section', 'recoplus-release-picker');
        panel.setAttribute('aria-label', 'Release picker');
        panel.appendChild(el('h3', '', 'Release picker'));
        var status = el('p', 'recoplus-release-picker-status', 'Looking for this title in Radarr or Sonarr…');
        status.setAttribute('role', 'status');
        var controls = el('div', 'recoplus-release-picker-controls');
        var results = el('div', 'recoplus-release-results');
        panel.appendChild(status);
        panel.appendChild(controls);
        panel.appendChild(results);
        var ctx = {
            tmdbId: Number(tmdbId), mediaType: mediaType === 'tv' ? 'tv' : 'movie', status: status,
            controls: controls, results: results, rows: [], target: null
        };
        releasePickerMount(modal).appendChild(panel);
        releasePickerControls(ctx, !!openPicker);
    }

    // ---- details and files drawer

    function kvSection(title, pairs) {
        var grid = el('div', 'recoplus-release-kv');
        pairs.forEach(function (pair) {
            grid.appendChild(el('div', 'key', pair[0]));
            var val = el('div', 'val');
            if (pair[1] && typeof pair[1] === 'object' && pair[1].nodeType) { val.appendChild(pair[1]); }
            else { val.textContent = pair[1] === null || pair[1] === undefined || pair[1] === '' ? '–' : String(pair[1]); }
            grid.appendChild(val);
        });
        var section = el('div', 'recoplus-release-section');
        section.appendChild(el('h3', '', title));
        section.appendChild(grid);
        return section;
    }
    function safeReleaseLink(url) {
        if (!url) { return '–'; }
        try {
            var u = new URL(url, window.location.origin);
            if (u.protocol !== 'http:' && u.protocol !== 'https:') { return String(url); }
            var a = el('a', '', String(url));
            a.href = u.href;
            a.target = '_blank';
            a.rel = 'noopener noreferrer';
            return a;
        } catch (e) { return String(url); }
    }
    function qualityRevisionText(r) {
        if (!r.qualityRevision) { return '–'; }
        var rev = r.qualityRevision;
        return [rev.version || '', rev.isRepack ? 'repack' : '', rev.real ? 'real' : ''].join(' ').trim() || '–';
    }
    function tvPairs(r) {
        var mappedInformation = (r.mappedEpisodeInfo || []).map(function (e) {
            var s = String(e.seasonNumber === null || e.seasonNumber === undefined ? '' : e.seasonNumber).padStart(2, '0');
            var ep = String(e.episodeNumber === null || e.episodeNumber === undefined ? '' : e.episodeNumber).padStart(2, '0');
            return 'S' + s + 'E' + ep + (e.title ? ' - ' + e.title : '');
        });
        var seasons = (r.seasons || []).map(seasonLabel).join(', ');
        return [
            ['Series', r.seriesTitle || '–'], ['TVDB ID', r.tvdbId ?? '–'], ['Season', r.seasonNumber ?? '–'],
            ['Episodes', (r.episodeNumbers || []).length ? r.episodeNumbers.join(', ') : '–'],
            ['Full season', r.fullSeason === true ? 'Yes' : r.fullSeason === false ? 'No' : '–'],
            ['Mapped season', r.mappedSeasonNumber ?? '–'],
            ['Mapped episodes', (r.mappedEpisodeNumbers || []).length ? r.mappedEpisodeNumbers.join(', ') : '–'],
            ['Mapped episode info', mappedInformation.length ? mappedInformation.join('; ') : '–'],
            ['Scene mapping', r.sceneMapping ? JSON.stringify(r.sceneMapping) : '–'],
            ['Absolute episodes', (r.absoluteEpisodeNumbers || []).length ? r.absoluteEpisodeNumbers.join(', ') : '–'],
            ['Absolute numbering', r.isAbsoluteNumbering ? 'Yes' : 'No'],
            ['Episode requested', r.episodeRequested === true ? 'Yes' : r.episodeRequested === false ? 'No' : '–'],
            ['Queried season(s)', seasons || '–']
        ];
    }
    function moviePairs(r, tmdbId) {
        return [['TMDB ID', r.tmdbId ?? tmdbId ?? '–'], ['IMDB ID', r.imdbId ?? '–']];
    }
    function rejectionSection(r) {
        var section = el('div', 'recoplus-release-section');
        section.appendChild(el('h3', '', 'Rejection reasons'));
        if (r.rejections && r.rejections.length) {
            var list = el('ul', 'recoplus-release-why-list');
            r.rejections.forEach(function (x) { list.appendChild(el('li', '', x)); });
            section.appendChild(list);
        } else {
            section.appendChild(el('div', 'recoplus-release-muted', 'None'));
        }
        return section;
    }
    function rawJsonSection(r) {
        var section = el('details', 'recoplus-release-details');
        section.appendChild(el('summary', '', 'Raw JSON'));
        section.appendChild(el('pre', 'recoplus-release-raw', JSON.stringify(r, null, 2)));
        return section;
    }
    function renderReleaseDetails(r) {
        var mediaType = releaseDrawerState.mediaType || 'movie';
        releaseDrawerDetails.textContent = '';
        releaseDrawerDetails.appendChild(kvSection('Release', [
            ['Title', r.title || '–'], ['Indexer', r.indexer || '–'], ['Indexer ID', r.indexerId ?? '–'],
            ['Protocol', r.protocol || '–'], ['GUID', r.guid || '–'], ['Size', fmtBytes(r.size)],
            ['Age', r.ageDays !== null && r.ageDays !== undefined ? r.ageDays + 'd' : '–'],
            ['Published', r.publishDate ? new Date(r.publishDate).toLocaleString() : '–'],
            ['Release group', r.releaseGroup || '–'],
            ['Languages', (r.languages || []).length ? r.languages.join(', ') : '–'],
            ['Info URL', safeReleaseLink(r.infoUrl)], ['Comment URL', safeReleaseLink(r.commentUrl)]
        ]));
        releaseDrawerDetails.appendChild(kvSection('Quality & scoring', [
            ['Quality', r.quality || '–'], ['Revision', qualityRevisionText(r)],
            ['Custom formats', (r.customFormats || []).length ? r.customFormats.join(', ') : '–'],
            ['CF score', r.customFormatScore ?? '–'],
            ['Indexer flags', (r.indexerFlags || []).length ? r.indexerFlags.join(', ') : '–'],
            ['Download allowed', r.downloadAllowed === null || r.downloadAllowed === undefined ? '–' : (r.downloadAllowed ? 'Yes' : 'No')],
            ['Approved', r.approved === null || r.approved === undefined ? '–' : (r.approved ? 'Yes' : 'No')],
            ['Rejected', r.rejected ? 'Yes' : 'No'], ['Temporarily rejected', r.temporarilyRejected ? 'Yes' : 'No'],
            ['Seeders / leechers', r.protocol === 'torrent' ? (r.seeders ?? '?') + ' / ' + (r.leechers ?? '?') : 'usenet']
        ]));
        releaseDrawerDetails.appendChild(kvSection(mediaType === 'tv' ? 'TV mapping' : 'Movie IDs',
            mediaType === 'tv' ? tvPairs(r) : moviePairs(r, releaseDrawerState.tmdbId)));
        releaseDrawerDetails.appendChild(rejectionSection(r));
        releaseDrawerDetails.appendChild(rawJsonSection(r));
    }
    function ensureReleaseDrawer() {
        if (releaseDrawer && document.body && document.body.contains(releaseDrawer)) { return releaseDrawer; }
        var drawer = el('div', 'recoplus-release-drawer');
        drawer.id = 'recoplus-release-drawer';
        drawer.setAttribute('role', 'dialog');
        drawer.setAttribute('aria-label', 'Release details');
        var head = el('div', 'recoplus-release-drawer-head');
        releaseDrawerTitle = el('h2', '', 'Release details');
        var close = el('button', '', 'Close');
        close.type = 'button';
        close.setAttribute('aria-label', 'Close details');
        close.addEventListener('click', function () { drawer.classList.remove('open'); });
        head.appendChild(releaseDrawerTitle);
        head.appendChild(close);
        var body = el('div', 'recoplus-release-drawer-body');
        releaseDrawerDetails = el('div', 'recoplus-release-details');
        releaseDrawerFiles = el('div', 'recoplus-release-files-panel');
        body.appendChild(releaseDrawerDetails);
        body.appendChild(releaseDrawerFiles);
        drawer.appendChild(head);
        drawer.appendChild(body);
        (document.body || document.documentElement).appendChild(drawer);
        document.addEventListener('keydown', function (e) { if (e.key === 'Escape') { drawer.classList.remove('open'); } });
        releaseDrawer = drawer;
        return drawer;
    }
    function releaseFileKey(r) { return String(r.guid) + '|' + Number(r.indexerId); }
    function renderReleaseFiles(panel, res) {
        var wrap = el('div', 'recoplus-release-files-body');
        if (res.supported === false) {
            wrap.appendChild(el('div', 'recoplus-release-muted', res.reason || 'File list is not supported for this release.'));
            panel.appendChild(wrap);
            return;
        }
        var files = res.files || [];
        var count = res.fileCount === null || res.fileCount === undefined ? files.length : res.fileCount;
        var summary = count + ' file' + (count === 1 ? '' : 's') + ' · ' + fmtBytes(res.totalSize);
        if (res.source) { summary += ' · ' + res.source + (res.cached ? ' (cached)' : ''); }
        wrap.appendChild(el('div', 'recoplus-release-muted', summary));
        if (!files.length) {
            wrap.appendChild(el('div', 'recoplus-release-muted', 'No files reported.'));
            panel.appendChild(wrap);
            return;
        }
        files.forEach(function (f) {
            var row = el('div', 'recoplus-release-file-row');
            var path = el('div', 'path', f.path || '');
            if (f.isVideo) { path.appendChild(el('span', 'recoplus-release-badge vid', 'video')); }
            else if (f.isSubtitle) { path.appendChild(el('span', 'recoplus-release-badge sub', 'subtitle')); }
            row.appendChild(path);
            row.appendChild(el('div', 'size', fmtBytes(f.size)));
            wrap.appendChild(row);
        });
        panel.appendChild(wrap);
    }
    function loadReleaseFiles(panel, r) {
        panel.textContent = '';
        panel.appendChild(el('h3', 'recoplus-release-files-title', 'Files in torrent'));
        var key = releaseFileKey(r);
        if (releaseFileCache[key]) {
            renderReleaseFiles(panel, releaseFileCache[key]);
            return;
        }
        var loading = el('div', 'recoplus-release-muted');
        loading.appendChild(el('span', 'recoplus-release-spinner'));
        loading.appendChild(document.createTextNode('Reading torrent metadata…'));
        panel.appendChild(loading);
        releaseApi('Releases/Picker/Files', {
            type: 'POST', contentType: 'application/json',
            data: JSON.stringify({ Guid: r.guid, IndexerId: r.indexerId })
        }).then(function (res) {
            releaseFileCache[key] = res;
            if (loading.parentNode === panel) { panel.removeChild(loading); }
            renderReleaseFiles(panel, res);
        }, function (e) {
            if (loading.parentNode === panel) { panel.removeChild(loading); }
            panel.appendChild(el('div', 'recoplus-release-why', 'Could not list files: ' + releaseErrorMessage(e)));
        });
    }
    function openReleaseDrawer(r, withFiles, ctx) {
        var drawer = ensureReleaseDrawer();
        releaseDrawerState.mediaType = ctx.mediaType;
        releaseDrawerState.tmdbId = ctx.tmdbId;
        releaseDrawerTitle.textContent = r.title || 'Release details';
        renderReleaseDetails(r);
        releaseDrawerFiles.textContent = '';
        if (withFiles) { loadReleaseFiles(releaseDrawerFiles, r); }
        else { releaseDrawerFiles.appendChild(el('div', 'recoplus-release-muted', 'Use the Files button to load the torrent file list.')); }
        drawer.classList.add('open');
    }

    // ---- target lookup, search and table

    function releaseSeasonSummary(r, mediaType) {
        if (mediaType !== 'tv') {
            var movieParts = [];
            if (r.languages && r.languages.length) { movieParts.push(r.languages.join(', ')); }
            if (r.releaseGroup) { movieParts.push(r.releaseGroup); }
            return movieParts.join(' · ');
        }
        var relSeason = r.seasonNumber !== null && r.seasonNumber !== undefined ? r.seasonNumber : (r.seasons && r.seasons.length === 1 ? r.seasons[0] : null);
        var ss = relSeason !== null && relSeason !== undefined ? seasonLabel(relSeason) : '';
        var scope = r.fullSeason ? 'Full season' : ((r.episodeNumbers || []).length ? 'E' + r.episodeNumbers.join(', E') : '');
        var mapped = [];
        if (r.mappedSeasonNumber !== null && r.mappedSeasonNumber !== undefined && r.seasonNumber !== null && r.seasonNumber !== undefined
            && r.mappedSeasonNumber !== r.seasonNumber) { mapped.push('mapped S' + r.mappedSeasonNumber); }
        if ((r.mappedEpisodeNumbers || []).length && String(r.mappedEpisodeNumbers) !== String(r.episodeNumbers)) { mapped.push('mapped E' + r.mappedEpisodeNumbers.join(', E')); }
        var bits = [ss, scope].concat(mapped).filter(Boolean);
        if (r.languages && r.languages.length) { bits.push(r.languages.join(', ')); }
        if (r.releaseGroup) { bits.push(r.releaseGroup); }
        return bits.join(' · ');
    }

    function releaseCell(label, value, cls) {
        var td = el('td', cls || '');
        td.appendChild(el('span', 'recoplus-release-k', label));
        if (value && typeof value === 'object' && value.nodeType) { td.appendChild(value); }
        else { td.appendChild(document.createTextNode(value === null || value === undefined ? '' : String(value))); }
        return td;
    }

    function grabRelease(ctx, r, target, btn) {
        var service = (target && target.service) || (ctx.mediaType === 'movie' ? 'radarr' : 'sonarr');
        if (!confirm('Grab this release through ' + service + '?\n\n' + (r.title || ''))) { return; }
        btn.disabled = true;
        btn.textContent = 'Sending…';
        releaseApi('Releases/Picker/Grab', {
            type: 'POST', contentType: 'application/json',
            data: JSON.stringify({ MediaType: ctx.mediaType, TmdbId: ctx.tmdbId, Guid: r.guid, IndexerId: r.indexerId })
        }).then(function () { btn.textContent = 'Sent ✓'; }, function (e) {
            btn.disabled = false;
            btn.textContent = 'Grab';
            setReleaseStatus(ctx, 'Grab failed: ' + releaseErrorMessage(e), true);
        });
    }

    function releaseTableRow(ctx, r, target) {
        var tr = el('tr', r.rejections && r.rejections.length ? 'recoplus-release-rejected' : '');
        var title = el('td', 'recoplus-release-titlecell');
        title.appendChild(el('span', 'recoplus-release-k', 'Release'));
        title.appendChild(el('div', 'recoplus-release-title', r.title || ''));
        var summary = releaseSeasonSummary(r, ctx.mediaType);
        if (summary) { title.appendChild(el('div', 'recoplus-release-muted', summary)); }
        (r.rejections || []).forEach(function (x) { title.appendChild(el('div', 'recoplus-release-why', '⚠ ' + x)); });
        tr.appendChild(title);
        tr.appendChild(releaseCell('Quality', r.quality || '–'));
        tr.appendChild(releaseCell('Size', fmtBytes(r.size), 'recoplus-release-num'));
        tr.appendChild(releaseCell('Seeders', r.protocol === 'torrent' ? (r.seeders ?? '?') + ' / ' + (r.leechers ?? '?') : (r.protocol || ''), 'recoplus-release-num'));
        tr.appendChild(releaseCell('Age', r.ageDays !== null && r.ageDays !== undefined ? r.ageDays + 'd' : '–', 'recoplus-release-num'));
        tr.appendChild(releaseCell('Indexer', r.indexer || '', 'recoplus-release-idx'));
        var action = el('td', 'recoplus-release-actions');
        var grab = el('button', 'raised emby-button', 'Grab');
        grab.type = 'button';
        grab.addEventListener('click', function () { grabRelease(ctx, r, target, grab); });
        var details = el('button', 'recoplus-release-btn', 'Details');
        details.type = 'button';
        details.addEventListener('click', function () { openReleaseDrawer(r, false, ctx); });
        var files = el('button', 'recoplus-release-btn', 'Files');
        files.type = 'button';
        files.addEventListener('click', function () { openReleaseDrawer(r, true, ctx); });
        action.appendChild(grab);
        action.appendChild(details);
        action.appendChild(files);
        tr.appendChild(action);
        return tr;
    }

    function renderReleaseTable(ctx, target) {
        ctx.results.textContent = '';
        if (!ctx.rows.length) { setReleaseStatus(ctx, 'No releases found.', false); return; }
        setReleaseStatus(ctx, ctx.rows.length + ' releases', false);
        var table = el('table', 'recoplus-release-table');
        var head = document.createElement('thead');
        var headRow = document.createElement('tr');
        ['Release', 'Quality', 'Size', 'Seeders', 'Age', 'Indexer', ''].forEach(function (h) { headRow.appendChild(el('th', '', h)); });
        head.appendChild(headRow);
        var body = document.createElement('tbody');
        ctx.rows.forEach(function (r) { body.appendChild(releaseTableRow(ctx, r, target)); });
        table.appendChild(head);
        table.appendChild(body);
        ctx.results.appendChild(table);
    }

    function searchReleases(ctx, target, season, episode) {
        ctx.results.textContent = '';
        setReleaseStatus(ctx, 'Searching indexers…', false);
        var query = 'Releases/Picker/Search?mediaType=' + encodeURIComponent(ctx.mediaType)
            + '&tmdbId=' + encodeURIComponent(ctx.tmdbId) + '&seasonNumber=' + encodeURIComponent(season || 0)
            + (episode ? '&episodeNumber=' + encodeURIComponent(episode) : '');
        releaseApi(query).then(function (rows) {
            ctx.rows = Array.isArray(rows) ? rows : [];
            renderReleaseTable(ctx, target);
        }, function () { setReleaseStatus(ctx, 'Search failed.', true); });
    }

    function showReleaseTarget(ctx, target, autoSearch) {
        ctx.target = target;
        ctx.controls.textContent = '';
        if (ctx.mediaType === 'movie') {
            setReleaseStatus(ctx, 'Found in Radarr: ' + target.title + '.', false);
            if (autoSearch) { searchReleases(ctx, target, 0, null); }
            return;
        }
        var season = document.createElement('select');
        season.className = 'emby-select';
        (target.seasons || []).forEach(function (x) {
            season.appendChild(releaseOption(x.seasonNumber === 0 ? 'Specials' : 'Season ' + x.seasonNumber, x.seasonNumber));
        });
        var episode = document.createElement('select');
        episode.className = 'emby-select';
        episode.appendChild(releaseOption('Whole season', ''));
        function episodes() {
            episode.textContent = '';
            episode.appendChild(releaseOption('Whole season', ''));
            releaseApi('Releases/Picker/Episodes?mediaType=tv&tmdbId=' + encodeURIComponent(ctx.tmdbId)
                + '&seasonNumber=' + encodeURIComponent(season.value)).then(function (list) {
                (list || []).forEach(function (x) {
                    episode.appendChild(releaseOption('Episode ' + x.episodeNumber + (x.title ? ': ' + x.title : ''), x.episodeNumber));
                });
            });
        }
        season.addEventListener('change', episodes);
        var searchButton = el('button', 'raised emby-button', 'Search releases');
        searchButton.type = 'button';
        searchButton.addEventListener('click', function () { searchReleases(ctx, target, season.value, episode.value); });
        ctx.controls.appendChild(el('label', '', 'Season'));
        ctx.controls.appendChild(season);
        ctx.controls.appendChild(el('label', '', 'Episode'));
        ctx.controls.appendChild(episode);
        ctx.controls.appendChild(searchButton);
        episodes();
        setReleaseStatus(ctx, 'Found in Sonarr: ' + target.title + '. Select a season and episode, then search.', false);
    }

    function showExistingSeries(ctx, target) {
        ctx.controls.textContent = '';
        var more = el('button', 'raised emby-button', 'Grab another season');
        more.type = 'button';
        more.addEventListener('click', function () { showReleaseTarget(ctx, target, true); });
        ctx.controls.appendChild(more);
        setReleaseStatus(ctx, 'Series is already in Sonarr: ' + target.title + '.', false);
    }

    function lookupReleaseTarget(ctx) {
        return releaseApi('Releases/Picker/Lookup?mediaType=' + encodeURIComponent(ctx.mediaType) + '&tmdbId=' + encodeURIComponent(ctx.tmdbId));
    }

    function waitForArr(ctx, attempt) {
        lookupReleaseTarget(ctx).then(function (target) { showReleaseTarget(ctx, target, true); }, function () {
            if (attempt >= 15) {
                ctx.controls.textContent = '';
                setReleaseStatus(ctx, 'Added/requested. Radarr or Sonarr is still preparing it; try again shortly.', false);
                return;
            }
            setTimeout(function () { waitForArr(ctx, attempt + 1); }, 2000);
        });
    }

    function addReleaseAndWait(ctx) {
        ctx.controls.textContent = '';
        var add = el('button', 'raised emby-button', 'Show available downloads');
        add.type = 'button';
        add.disabled = true;
        ctx.controls.appendChild(add);
        setReleaseStatus(ctx, 'Adding through Seerr…', false);
        releaseApi('Releases/Picker/Add', {
            type: 'POST', contentType: 'application/json',
            data: JSON.stringify({ MediaType: ctx.mediaType, TmdbId: ctx.tmdbId })
        }).then(function () {
            setReleaseStatus(ctx, 'Added/requested unmonitored. Waiting for Radarr or Sonarr…', false);
            waitForArr(ctx, 0);
        }, function () {
            add.disabled = false;
            setReleaseStatus(ctx, 'Could not add this title through Seerr.', true);
        });
    }

    function releasePickerControls(ctx, openPicker) {
        lookupReleaseTarget(ctx).then(function (target) {
            if (ctx.mediaType === 'tv' && !openPicker) { showExistingSeries(ctx, target); }
            else { showReleaseTarget(ctx, target, true); }
        }, function () {
            ctx.controls.textContent = '';
            var add = el('button', 'raised emby-button', 'Show available downloads');
            add.type = 'button';
            add.addEventListener('click', function () { addReleaseAndWait(ctx); });
            ctx.controls.appendChild(add);
            setReleaseStatus(ctx, 'This title is not in Radarr or Sonarr yet.', false);
        });
    }

    // ---- Jellyfin Enhanced modal and native series details hooks

    function nativeDetailsId() {
        var text = (window.location.hash || '') + (window.location.search || '') + (window.location.pathname || '');
        var m = /[?&]id=([0-9a-fA-F-]{32,36})(?:&|$)/.exec(text);
        return m ? m[1] : null;
    }

    function nativeSeriesPicker() {
        var page = document.querySelector('.itemDetailPage:not(.hide), #itemDetailPage:not(.hide)');
        var a = api();
        var itemId = page && nativeDetailsId();
        if (!page || !itemId || !a || !a.getCurrentUserId || typeof a.getItem !== 'function') { return; }
        if (page.querySelector('.recoplus-native-series-button, .recoplus-native-series-picker')) { return; }
        a.getItem(a.getCurrentUserId(), itemId).then(function (item) {
            var tmdbId = item && item.ProviderIds && (item.ProviderIds.Tmdb || item.ProviderIds.TMDB);
            if (!item || item.Type !== 'Series' || !tmdbId || page.querySelector('.recoplus-native-series-button')) { return; }
            var mount = page.querySelector('.detailPagePrimaryContainer .itemDetailButtons, .detailPagePrimaryContainer .detailPageButtonContainer, .detailPagePrimaryContainer') || page;
            var button = el('button', 'raised emby-button recoplus-native-series-button', 'Grab another season');
            button.type = 'button';
            mount.appendChild(button);
            button.addEventListener('click', function () {
                button.disabled = true;
                var host = el('section', 'recoplus-native-series-picker');
                mount.appendChild(host);
                releasePickerPanel(Number(tmdbId), 'tv', host, true);
            });
        }, function () {});
    }

    function injectReleasePicker(tmdbId, mediaType) {
        var tries = 0;
        function find() {
            var modal = Array.prototype.find.call(document.querySelectorAll('.je-more-info-modal'), function (x) {
                return String(x.dataset && x.dataset.tmdbId) === String(tmdbId);
            }) || document.querySelector('.je-more-info-modal:last-of-type');
            if (modal) { releasePickerPanel(tmdbId, mediaType, modal); return; }
            if (++tries < 30) { setTimeout(find, 100); }
        }
        find();
    }

    function observeReleasePickerModal() {
        function scan() {
            Array.prototype.forEach.call(document.querySelectorAll('.je-more-info-modal'), function (modal) {
                if (modal.dataset && modal.dataset.tmdbId && modal.dataset.mediaType) {
                    releasePickerPanel(Number(modal.dataset.tmdbId), modal.dataset.mediaType, modal);
                }
            });
        }
        scan();
        if (typeof MutationObserver !== 'function' || !document.documentElement) { return; }
        new MutationObserver(scan).observe(document.documentElement, { childList: true, subtree: true });
    }

    function installReleasePicker() {
        var j = je();
        if (releasePickerHooked || !j || !j.jellyseerrMoreInfo || typeof j.jellyseerrMoreInfo.open !== 'function'
            || j.jellyseerrMoreInfo.open.jeLazyGroup) { return; }
        var original = j.jellyseerrMoreInfo.open;
        j.jellyseerrMoreInfo.open = function (tmdbId, mediaType) {
            var result = original.apply(this, arguments);
            setTimeout(function () { injectReleasePicker(tmdbId, mediaType); }, 20);
            return result;
        };
        releasePickerHooked = true;
    }

    observeReleasePickerModal();
    nativeSeriesPicker();
    setInterval(nativeSeriesPicker, 500);
    var releasePickerTimer = setInterval(function () {
        if (releasePickerHooked) { clearInterval(releasePickerTimer); return; }
        var j = je();
        if (j && j.jellyseerrMoreInfo && typeof j.jellyseerrMoreInfo.open === 'function'
            && !j.jellyseerrMoreInfo.open.jeLazyGroup) { installReleasePicker(); }
    }, 250);
})();
