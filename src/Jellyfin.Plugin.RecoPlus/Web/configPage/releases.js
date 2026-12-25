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
    }, function () {
        $('#rpRadarrKeyState').textContent = t('call failed');
        $('#rpSonarrKeyState').textContent = t('call failed');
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
