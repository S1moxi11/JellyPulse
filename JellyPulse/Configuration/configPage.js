/* JellyPulse admin page controller (Dashboard → Plugins → JellyPulse). */
const PLUGIN_ID = 'd1cfc0ec-acd6-4669-a251-e952d7ddce4c';

const NUMBER_FIELDS = [
    'SuperLikeWeight', 'LikeWeight', 'WatchHistoryWeight', 'DislikeWeight', 'WatchHistoryHalfLifeDays',
    'GenreWeight', 'TagWeight', 'DirectorWeight', 'WriterWeight', 'ActorWeight', 'StudioWeight',
    'MaxActorsPerItem', 'QualityBlend', 'ExplorationFactor',
    'RecommendedCount', 'BecauseYouLovedRows', 'BecauseYouLovedCount', 'CacheDurationMinutes', 'SeerrDiscoverCount'
];
const CHECK_FIELDS = [
    'SyncFavoritesAsLikes', 'ExcludeStartedSeries', 'EnableScriptInjection', 'ShowDetailButtons',
    'ShowContextMenuEntries', 'ShowEndOfPlaybackPrompt', 'SeerrAllowRequests', 'SeerrRequestAsUser'
];
const TEXT_FIELDS = ['NavigationLabel', 'SeerrUrl', 'SeerrApiKey'];

function loading(show) {
    if (window.Dashboard) {
        if (show) {
            window.Dashboard.showLoadingMsg();
        } else {
            window.Dashboard.hideLoadingMsg();
        }
    }
}

function call(method, path, body) {
    const options = { type: method, url: ApiClient.getUrl(path), dataType: 'json' };
    if (body !== undefined) {
        options.data = JSON.stringify(body);
        options.contentType = 'application/json';
    }
    return ApiClient.ajax(options).then((res) => res, (err) => {
        const status = err && (err.status || (err.response && err.response.status));
        if (status === 204) {
            return null;
        }
        throw err;
    });
}

function show(el, html) {
    el.hidden = false;
    el.innerHTML = html;
}

function line(ok, text) {
    const cls = ok === true ? 'jp-ok' : ok === false ? 'jp-ko' : 'jp-warn';
    const mark = ok === true ? '✔' : ok === false ? '✘' : '!';
    return `<div><span class="${cls}">${mark}</span> ${text}</div>`;
}

function fmtDate(value) {
    return value ? new Date(value).toLocaleString() : 'never';
}

export default function (view) {
    const form = view.querySelector('#JellyPulseConfigForm');

    function load() {
        loading(true);
        ApiClient.getPluginConfiguration(PLUGIN_ID).then((config) => {
            NUMBER_FIELDS.forEach((k) => { view.querySelector('#' + k).value = config[k]; });
            CHECK_FIELDS.forEach((k) => { view.querySelector('#' + k).checked = !!config[k]; });
            TEXT_FIELDS.forEach((k) => { view.querySelector('#' + k).value = config[k] || ''; });
            loading(false);
        });
    }

    view.addEventListener('viewshow', load);

    form.addEventListener('submit', (e) => {
        e.preventDefault();
        loading(true);
        ApiClient.getPluginConfiguration(PLUGIN_ID).then((config) => {
            NUMBER_FIELDS.forEach((k) => {
                const v = parseFloat(view.querySelector('#' + k).value);
                if (!isNaN(v)) {
                    config[k] = v;
                }
            });
            CHECK_FIELDS.forEach((k) => { config[k] = view.querySelector('#' + k).checked; });
            TEXT_FIELDS.forEach((k) => { config[k] = view.querySelector('#' + k).value.trim(); });
            return ApiClient.updatePluginConfiguration(PLUGIN_ID, config);
        }).then((result) => {
            // New weights must apply right away.
            return call('POST', 'JellyPulse/Cache/Clear').catch(() => null).then(() => result);
        }).then((result) => {
            loading(false);
            if (window.Dashboard && window.Dashboard.processPluginConfigurationUpdateResult) {
                window.Dashboard.processPluginConfigurationUpdateResult(result);
            }
        }, () => loading(false));
        return false;
    });

    view.querySelector('#jpTestSeerr').addEventListener('click', () => {
        const out = view.querySelector('#jpSeerrResult');
        show(out, 'Testing…');
        call('POST', 'JellyPulse/Seerr/Test', {
            Url: view.querySelector('#SeerrUrl').value.trim(),
            ApiKey: view.querySelector('#SeerrApiKey').value.trim()
        }).then((r) => show(out, line(r.Ok, r.Message)), (e) => show(out, line(false, 'Request failed: ' + (e.status || e.message || e))));
    });

    view.querySelector('#jpClearCache').addEventListener('click', () => {
        const out = view.querySelector('#jpDiagResult');
        call('POST', 'JellyPulse/Cache/Clear').then(() => show(out, line(true, 'Caches cleared.')), (e) => show(out, line(false, 'Failed: ' + (e.status || e))));
    });

    view.querySelector('#jpSelfCheck').addEventListener('click', () => {
        const out = view.querySelector('#jpDiagResult');
        show(out, 'Running…');
        const clientLoaded = !!(window.__jellyPulse && window.__jellyPulse.loaded);
        const tagPresent = !!document.querySelector('script[data-jellypulse]');
        call('GET', 'JellyPulse/Diagnostics').then((d) => {
            let html = '';
            html += line(true, `API reachable — plugin version ${d.Version}`);
            html += line(d.ScriptInjectionEnabled ? true : null, `Script injection ${d.ScriptInjectionEnabled ? 'enabled' : 'disabled (For You must then be loaded another way)'}`);
            html += line(d.InjectionCount > 0 ? true : null, `index.html patched ${d.InjectionCount} time(s) since server start (last: ${fmtDate(d.LastInjectionUtc)})`);
            if (d.LastInjectionError) {
                html += line(false, 'Injection error: ' + d.LastInjectionError);
            }
            html += line(tagPresent || clientLoaded, `Script tag in this page: ${tagPresent ? 'yes' : 'no'} — script running here: ${clientLoaded ? 'yes' : 'no'}`
                + (clientLoaded ? '' : ' (reload the page with Ctrl+F5; if a reverse proxy or service worker caches index.html, clear it)'));
            html += line(d.LastClientPingUtc ? true : null, `Last browser ping: ${fmtDate(d.LastClientPingUtc)}${d.LastClientVersion ? ' (v' + d.LastClientVersion + ')' : ''}`);
            html += line(d.DataPathWritable, `Data folder ${d.DataPathWritable ? 'writable' : 'NOT writable'}: ${d.DataPath}`);
            html += line(true, `${d.UsersWithFeedback} user(s) with feedback — ${d.CachedModels} cached recommendation set(s) — ${d.CachedItemFeatures} titles analysed`);
            if (d.RecommendationTestError) {
                html += line(false, 'Recommendation test failed: ' + d.RecommendationTestError);
            } else if (d.RecommendationTestMs != null) {
                html += line(true, `Your recommendations computed in ${d.RecommendationTestMs} ms (${d.RecommendationTestSections} row(s))`);
            }
            html += line(d.SeerrConfigured ? true : null, d.SeerrConfigured ? 'Seerr configured (use “Test Seerr connection” to verify)' : 'Seerr not configured — local mode');
            show(out, html);
        }, (e) => show(out, line(false, 'API not reachable: ' + (e.status || e.message || e) + ' — is the plugin active? Restart Jellyfin after installing.')));
    });
}
