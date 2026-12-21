/*!
 * JellyPulse web client (injected by the JellyPulse plugin into Jellyfin Web 12.2).
 * - "For You" page at #/jellypulse (+ entries in the drawer and the header)
 * - Like / SuperLike / Dislike on item detail pages, in the "..." menu and on every For You card
 * - Quick rating prompt after a movie / episode was watched to the end
 * Plain ES2017-ish JavaScript, no build step, no dependency. Errors stay inside this file.
 */
(function () {
    'use strict';

    if (window.__jellyPulse) {
        return;
    }

    var JP = window.__jellyPulse = { version: '1.0.0.0', loaded: true, config: null };
    var ROUTE = '/jellypulse';
    var STORAGE_PREFIX = 'jellypulse.';

    // ------------------------------------------------------------------ i18n
    var STRINGS = {
        en: {
            nav: 'For You',
            subtitle: 'Movies and shows picked from your likes and watch history.',
            basedOn: 'Your taste: {0}',
            all: 'All', movies: 'Movies', series: 'Shows',
            srcAll: 'Everything', srcLocal: 'On the server', srcDiscover: 'Discover (Seerr)',
            reshuffle: 'Reshuffle',
            recommended: 'Recommended for you',
            popular: 'Popular on this server',
            coldStart: 'Rate a few titles (thumbs on any poster, on a detail page or in the … menu) to personalise this page.',
            because: 'Because you liked {0}',
            becauseLoved: 'Because you loved {0}',
            becauseWatched: 'Because you watched {0}',
            discover: 'To discover — not on the server yet',
            discoverBecause: 'To discover, because you loved {0}',
            like: 'I like it', superlike: 'I love it!', dislike: 'Not for me',
            removeRating: 'Remove rating',
            request: 'Request', requested: 'Requested', processing: 'Processing', partial: 'Partially available', available: 'Available',
            requestOk: 'Request sent!', requestFail: 'Request failed: {0}',
            movie: 'Movie', show: 'Show',
            match: '{0}% match',
            empty: 'Nothing to recommend with these filters yet.',
            error: 'Could not load recommendations.',
            retry: 'Retry',
            saved: 'Saved',
            hidden: 'Hidden from your recommendations',
            didYouLike: 'Did you like {0}?',
            rateShow: 'Rate the show',
            seed: 'Like {0}',
            favorite: 'Favorite — counts as a Like',
            loading: 'Loading…',
            close: 'Close'
        },
        fr: {
            nav: 'Pour vous',
            subtitle: 'Films et séries choisis d\u2019après vos likes et votre historique.',
            basedOn: 'Vos goûts : {0}',
            all: 'Tous', movies: 'Films', series: 'Séries',
            srcAll: 'Tout', srcLocal: 'Sur le serveur', srcDiscover: 'Découvrir (Seerr)',
            reshuffle: 'Rafraîchir',
            recommended: 'Recommandé pour vous',
            popular: 'Populaire sur ce serveur',
            coldStart: 'Notez quelques titres (pouces sur une affiche, sur une fiche ou dans le menu …) pour personnaliser cette page.',
            because: 'Parce que vous avez aimé {0}',
            becauseLoved: 'Parce que vous avez adoré {0}',
            becauseWatched: 'Parce que vous avez regardé {0}',
            discover: 'À découvrir — pas encore sur le serveur',
            discoverBecause: 'À découvrir, parce que vous avez adoré {0}',
            like: 'J\u2019aime', superlike: 'J\u2019adore !', dislike: 'Je n\u2019aime pas',
            removeRating: 'Retirer ma note',
            request: 'Demander', requested: 'Demandé', processing: 'En cours', partial: 'Partiellement dispo', available: 'Disponible',
            requestOk: 'Demande envoyée !', requestFail: 'Échec de la demande : {0}',
            movie: 'Film', show: 'Série',
            match: '{0} % pour vous',
            empty: 'Rien à recommander avec ces filtres pour le moment.',
            error: 'Impossible de charger les recommandations.',
            retry: 'Réessayer',
            saved: 'Enregistré',
            hidden: 'Masqué de vos recommandations',
            didYouLike: 'Vous avez aimé {0} ?',
            rateShow: 'Noter la série',
            seed: 'Comme {0}',
            favorite: 'Favori — compte comme « J\u2019aime »',
            loading: 'Chargement…',
            close: 'Fermer'
        }
    };

    function lang() {
        var l = (document.documentElement.getAttribute('lang') || navigator.language || 'en').slice(0, 2).toLowerCase();
        return STRINGS[l] ? l : 'en';
    }

    function t(key) {
        var s = (STRINGS[lang()] || STRINGS.en)[key] || STRINGS.en[key] || key;
        for (var i = 1; i < arguments.length; i++) {
            s = s.replace('{' + (i - 1) + '}', arguments[i]);
        }
        return s;
    }

    function esc(value) {
        return String(value == null ? '' : value)
            .replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;').replace(/'/g, '&#39;');
    }

    function store(key, value) {
        try {
            if (value === undefined) {
                return localStorage.getItem(STORAGE_PREFIX + key);
            }
            localStorage.setItem(STORAGE_PREFIX + key, value);
        } catch (e) { /* private mode */ }
        return null;
    }

    // ------------------------------------------------------------------ API
    function client() {
        var c = window.ApiClient;
        return c && typeof c.accessToken === 'function' && c.accessToken() && c.getCurrentUserId() ? c : null;
    }

    function api(method, path, params, body) {
        var c = client();
        if (!c) {
            return Promise.reject(new Error('not signed in'));
        }
        var headers = {
            'Accept': 'application/json',
            'Authorization': 'MediaBrowser Token="' + c.accessToken() + '"'
        };
        var init = { method: method, headers: headers };
        if (body !== undefined) {
            headers['Content-Type'] = 'application/json';
            init.body = JSON.stringify(body);
        }
        return fetch(c.getUrl(path, params || {}), init).then(function (r) {
            if (r.status === 204) {
                return null;
            }
            if (!r.ok) {
                var err = new Error('HTTP ' + r.status);
                err.status = r.status;
                throw err;
            }
            return r.json();
        });
    }

    function imageUrl(item, width) {
        if (item.ImageUrl) {
            return item.ImageUrl;
        }
        var c = client();
        if (!c || !item.Id || !item.PrimaryImageTag) {
            return null;
        }
        return c.getUrl('Items/' + item.Id + '/Images/Primary', {
            fillWidth: width, fillHeight: Math.round(width * 1.5), quality: 90, tag: item.PrimaryImageTag
        });
    }

    function detailsHref(id) {
        var c = client();
        return '#/details?id=' + encodeURIComponent(id) + (c ? '&serverId=' + encodeURIComponent(c.serverId()) : '');
    }

    var configPromise = null;
    var configUser = null;
    function loadConfig() {
        var c = client();
        var uid = c ? c.getCurrentUserId() : null;
        if (!configPromise || configUser !== uid) {
            configUser = uid;
            configPromise = api('GET', 'JellyPulse/ClientConfig').then(function (cfg) {
                JP.config = cfg;
                return cfg;
            }, function (e) {
                configPromise = null;
                throw e;
            });
        }
        return configPromise;
    }

    function setFeedback(target, type) {
        var body = target.tmdbId
            ? { TmdbId: target.tmdbId, MediaType: target.mediaType, Name: target.name, Type: type }
            : { ItemId: target.id, Type: type };
        return api('POST', 'JellyPulse/Feedback', null, body);
    }

    // ------------------------------------------------------------------ UI helpers
    function toast(text) {
        var el = document.createElement('div');
        el.className = 'jp-toast';
        el.textContent = text;
        document.body.appendChild(el);
        setTimeout(function () { el.classList.add('jp-toast-in'); }, 10);
        setTimeout(function () {
            el.classList.remove('jp-toast-in');
            setTimeout(function () { el.remove(); }, 300);
        }, 2200);
    }

    var THUMB = '<span class="material-icons" aria-hidden="true">thumb_up</span>';
    var THUMB_DOWN = '<span class="material-icons" aria-hidden="true">thumb_down</span>';
    var DOUBLE_THUMB = '<span class="jp-double" aria-hidden="true"><span class="material-icons">thumb_up</span><span class="material-icons">thumb_up</span></span>';

    function ratingButtonsHtml(current, extraClass) {
        function btn(type, icon, label) {
            var active = current === type ? ' jp-active' : '';
            return '<button type="button" class="jp-rate jp-rate-' + type.toLowerCase() + active + ' ' + (extraClass || '') +
                '" data-rate="' + type + '" title="' + esc(label) + '" aria-label="' + esc(label) + '" aria-pressed="' + (current === type) + '">' + icon + '</button>';
        }
        return btn('Dislike', THUMB_DOWN, t('dislike')) + btn('Like', THUMB, t('like')) + btn('SuperLike', DOUBLE_THUMB, t('superlike'));
    }

    function paintRating(container, type) {
        var buttons = container.querySelectorAll('[data-rate]');
        for (var i = 0; i < buttons.length; i++) {
            var on = buttons[i].getAttribute('data-rate') === type;
            buttons[i].classList.toggle('jp-active', on);
            buttons[i].setAttribute('aria-pressed', String(on));
        }
    }

    /** Click on a rating button: toggles, saves, repaints. Returns the promise of the new type. */
    function handleRateClick(button, container, target, current) {
        var wanted = button.getAttribute('data-rate');
        var next = current === wanted ? 'None' : wanted;
        paintRating(container, next);
        return setFeedback(target, next).then(function () {
            if (next !== 'None') {
                toast(next === 'Dislike' ? t('hidden') : t('saved'));
            }
            return next;
        }, function (e) {
            paintRating(container, current);
            toast('JellyPulse: ' + e.message);
            return current;
        });
    }

    // ------------------------------------------------------------------ routing helpers
    function hashPath() {
        var h = location.hash || '';
        var q = h.indexOf('?');
        return (q >= 0 ? h.slice(1, q) : h.slice(1)).replace(/^!/, '');
    }

    function hashParams() {
        var h = location.hash || '';
        var q = h.indexOf('?');
        return new URLSearchParams(q >= 0 ? h.slice(q + 1) : '');
    }

    function isVisible(el) {
        return !!(el && el.offsetParent !== null && !el.classList.contains('hide'));
    }

    // ------------------------------------------------------------------ navigation entries
    function navLabel() {
        return (JP.config && JP.config.NavigationLabel) || t('nav');
    }

    function shown(el) {
        return !!(el && el.getClientRects().length > 0 && getComputedStyle(el).visibility !== 'hidden');
    }

    function replaceIcon(root, iconName) {
        var svg = root.querySelector('svg');
        if (svg) {
            var span = document.createElement('span');
            span.className = 'material-icons jp-mui-icon';
            span.setAttribute('aria-hidden', 'true');
            span.textContent = iconName;
            svg.parentNode.replaceChild(span, svg);
        }
    }

    function replaceLabel(root, label) {
        var text = root.querySelector('.MuiListItemText-primary, .MuiTypography-root');
        if (text) {
            text.textContent = label;
            return;
        }
        // MUI Button: the label is the last text node
        for (var n = root.lastChild; n; n = n.previousSibling) {
            if (n.nodeType === 3 && n.textContent.trim()) {
                n.textContent = label;
                return;
            }
        }
        root.appendChild(document.createTextNode(label));
    }

    function ensureNav() {
        var label = navLabel();
        var active = hashPath() === ROUTE;
        var href = '#' + ROUTE;

        // 1. Legacy layout: side drawer entry after "Home"
        var home = document.querySelector('.mainDrawer a.navMenuOption[href="#/home"]');
        if (home && !home.parentNode.querySelector('.jp-nav-legacy')) {
            var a = document.createElement('a');
            a.setAttribute('is', 'emby-linkbutton');
            a.className = 'navMenuOption lnkMediaFolder jp-nav-legacy';
            a.href = href;
            a.innerHTML = '<span class="material-icons navMenuOptionIcon auto_awesome" aria-hidden="true"></span><span class="navMenuOptionText">' + esc(label) + '</span>';
            home.parentNode.insertBefore(a, home.nextSibling);
        }

        // 2. New layout (12.x): "Favorites" button of the top bar, and "Favorites" entry of the drawer
        var favs = document.querySelectorAll('a[href="#/home?tab=1"]');
        for (var i = 0; i < favs.length; i++) {
            var fav = favs[i];
            if (fav.closest('.jp-nav-toolbar, .jp-nav-modern')) {
                continue;
            }
            var li = fav.closest('li');
            if (li) {
                if (!li.parentNode.querySelector('.jp-nav-modern')) {
                    var item = li.cloneNode(true);
                    item.classList.add('jp-nav-modern');
                    var link = item.querySelector('a');
                    link.setAttribute('href', href);
                    link.classList.remove('Mui-selected');
                    replaceIcon(item, 'auto_awesome');
                    replaceLabel(item, label);
                    li.parentNode.insertBefore(item, li.nextSibling);
                }
            } else if (!fav.parentNode.querySelector('.jp-nav-toolbar')) {
                var btn = fav.cloneNode(true);
                btn.classList.add('jp-nav-toolbar');
                btn.classList.remove('MuiButton-colorPrimary', 'MuiButton-textPrimary');
                btn.setAttribute('href', href);
                replaceIcon(btn, 'auto_awesome');
                replaceLabel(btn, label);
                fav.parentNode.insertBefore(btn, fav.nextSibling);
            }
        }

        // 3. Icon next to Search when no visible navigation entry exists (legacy header, small screens)
        var toolbarEntry = document.querySelector('.jp-nav-toolbar');
        var needIcon = !shown(toolbarEntry);
        var header = document.querySelector('.jp-header-btn');
        if (!needIcon && header) {
            header.remove();
            header = null;
        }
        if (needIcon && !shown(header)) {
            if (header) {
                header.remove();
            }
            var searches = document.querySelectorAll('.headerSearchButton, a[href^="#/search"]');
            var search = null;
            for (var j = 0; j < searches.length; j++) {
                if (shown(searches[j])) {
                    search = searches[j];
                }
            }
            if (search) {
                var b = document.createElement('a');
                b.className = 'headerButton headerButtonRight jp-header-btn';
                b.href = href;
                b.title = label;
                b.setAttribute('aria-label', label);
                b.innerHTML = '<span class="material-icons auto_awesome" aria-hidden="true"></span>';
                search.parentNode.insertBefore(b, search);
            }
        }

        // Active state
        var entries = document.querySelectorAll('.jp-nav-legacy, .jp-nav-modern a, .jp-nav-toolbar, .jp-header-btn');
        for (var k = 0; k < entries.length; k++) {
            entries[k].classList.toggle('jp-active', active);
            if (entries[k].classList.contains('jp-nav-legacy')) {
                entries[k].classList.toggle('navMenuOption-selected', active);
            }
        }
        var modernLink = document.querySelector('.jp-nav-modern a');
        if (modernLink) {
            modernLink.classList.toggle('Mui-selected', active);
        }
    }

    // ------------------------------------------------------------------ For You page
    var page = {
        root: null,
        type: store('type') || 'all',
        source: store('source') || 'all',
        seed: 0,
        data: null,
        loading: false,
        requestToken: 0
    };

    function ensurePage() {
        document.documentElement.classList.add('jp-route');
        var hosts = document.querySelectorAll('#fallbackPage');
        var host = hosts.length ? hosts[hosts.length - 1] : null;
        if (!host || !client()) {
            return;
        }
        if (page.root && host.contains(page.root)) {
            return;
        }
        host.classList.add('jp-host');
        page.root = document.createElement('div');
        page.root.className = 'jp-root padded-left padded-right';
        host.appendChild(page.root);
        document.title = navLabel();
        var title = document.querySelector('.skinHeader .pageTitle');
        if (title) {
            title.textContent = navLabel();
        }
        loadConfig().then(function () { renderShell(); load(false); }, function () { renderShell(); load(false); });
    }

    function renderShell() {
        var cfg = JP.config || {};
        if (!cfg.SeerrEnabled) {
            page.source = 'local';
        }
        var seg = function (group, items, current) {
            return '<div class="jp-seg" role="group" data-group="' + group + '">' + items.map(function (it) {
                return '<button type="button" data-value="' + it[0] + '" class="' + (it[0] === current ? 'jp-on' : '') + '">' + esc(it[1]) + '</button>';
            }).join('') + '</div>';
        };
        page.root.innerHTML =
            '<div class="jp-head">' +
            '<div class="jp-head-text"><h1 class="jp-title"><span class="material-icons" aria-hidden="true">auto_awesome</span>' + esc(navLabel()) + '</h1>' +
            '<div class="jp-sub">' + esc(t('subtitle')) + '</div></div>' +
            '<div class="jp-toolbar">' +
            seg('type', [['all', t('all')], ['movie', t('movies')], ['series', t('series')]], page.type) +
            (cfg.SeerrEnabled ? seg('source', [['all', t('srcAll')], ['local', t('srcLocal')], ['discover', t('srcDiscover')]], page.source) : '') +
            '<button type="button" class="jp-btn jp-reshuffle"><span class="material-icons" aria-hidden="true">shuffle</span><span>' + esc(t('reshuffle')) + '</span></button>' +
            '</div></div>' +
            '<div class="jp-hint" hidden></div>' +
            '<div class="jp-sections"></div>';

        page.root.querySelector('.jp-toolbar').addEventListener('click', function (e) {
            var b = e.target.closest('button');
            if (!b) {
                return;
            }
            if (b.classList.contains('jp-reshuffle')) {
                page.seed = Math.floor(Math.random() * 2147483646) + 1;
                b.classList.add('jp-spin');
                setTimeout(function () { b.classList.remove('jp-spin'); }, 600);
                load(false);
                return;
            }
            var group = b.parentNode.getAttribute('data-group');
            if (!group) {
                return;
            }
            page[group] = b.getAttribute('data-value');
            store(group, page[group]);
            var all = b.parentNode.querySelectorAll('button');
            for (var i = 0; i < all.length; i++) {
                all[i].classList.toggle('jp-on', all[i] === b);
            }
            load(false);
        });
    }

    function load(refresh) {
        if (!page.root) {
            return;
        }
        var token = ++page.requestToken;
        var sections = page.root.querySelector('.jp-sections');
        sections.classList.add('jp-loading');
        if (!page.data) {
            sections.innerHTML = skeleton();
        }
        api('GET', 'JellyPulse/Recommendations', {
            type: page.type, source: page.source, seed: page.seed, lang: lang(), refresh: !!refresh
        }).then(function (data) {
            if (token !== page.requestToken || !page.root) {
                return;
            }
            page.data = data;
            renderSections(data);
        }, function (e) {
            if (token !== page.requestToken || !page.root) {
                return;
            }
            sections.classList.remove('jp-loading');
            sections.innerHTML = '<div class="jp-empty">' + esc(t('error')) + ' <small>(' + esc(e.message) + ')</small> ' +
                '<button type="button" class="jp-btn jp-retry">' + esc(t('retry')) + '</button></div>';
            sections.querySelector('.jp-retry').addEventListener('click', function () { load(true); });
        });
    }

    function skeleton() {
        var cards = '';
        for (var i = 0; i < 8; i++) {
            cards += '<div class="jp-card jp-skel"><div class="jp-poster"></div><div class="jp-card-title">&nbsp;</div></div>';
        }
        return '<section class="jp-section"><h2 class="jp-section-title">' + esc(t('loading')) + '</h2><div class="jp-row">' + cards + '</div></section>';
    }

    function sectionTitle(s) {
        switch (s.Kind) {
            case 'popular': return t('popular');
            case 'because': return s.SeedSuperLike ? t('becauseLoved', s.SeedName) : t('because', s.SeedName);
            case 'becauseWatched': return t('becauseWatched', s.SeedName);
            case 'discover': return t('discover');
            case 'discoverBecause': return t('discoverBecause', s.SeedName);
            default: return t('recommended');
        }
    }

    function renderSections(data) {
        var sections = page.root.querySelector('.jp-sections');
        sections.classList.remove('jp-loading');
        var hint = page.root.querySelector('.jp-hint');
        if (data.ColdStart) {
            hint.hidden = false;
            hint.innerHTML = '<span class="material-icons" aria-hidden="true">lightbulb</span>' + esc(t('coldStart'));
        } else if (data.TopGenres && data.TopGenres.length) {
            hint.hidden = false;
            hint.innerHTML = '<span class="material-icons" aria-hidden="true">favorite</span>' + esc(t('basedOn', data.TopGenres.join(', ')));
        } else {
            hint.hidden = true;
        }

        var html = '';
        (data.Sections || []).forEach(function (s) {
            if (!s.Items || !s.Items.length) {
                return;
            }
            html += '<section class="jp-section" data-kind="' + esc(s.Kind) + '">' +
                '<h2 class="jp-section-title">' + (s.SeedId ? '<a href="' + detailsHref(s.SeedId) + '">' + esc(sectionTitle(s)) + '</a>' : esc(sectionTitle(s))) + '</h2>' +
                '<div class="jp-row-wrap"><button type="button" class="jp-scroll jp-scroll-left" aria-label="‹"><span class="material-icons">chevron_left</span></button>' +
                '<div class="jp-row">' + s.Items.map(function (item) { return cardHtml(item, data); }).join('') + '</div>' +
                '<button type="button" class="jp-scroll jp-scroll-right" aria-label="›"><span class="material-icons">chevron_right</span></button></div></section>';
        });
        sections.innerHTML = html || '<div class="jp-empty">' + esc(t('empty')) + '</div>';
    }

    function reasonText(item) {
        if (!item.Reasons || !item.Reasons.length) {
            return '';
        }
        if (item.Reasons[0].Kind === 'Seed') {
            return t('seed', item.Reasons[0].Value);
        }
        return item.Reasons.map(function (r) { return r.Value; }).join(' · ');
    }

    function statusLabel(status) {
        return { pending: t('requested'), processing: t('processing'), partial: t('partial'), available: t('available') }[status] || '';
    }

    function cardHtml(item, data) {
        var seerr = item.Source === 'seerr';
        var img = imageUrl(item, 300);
        var meta = [item.Year, item.Type === 'Series' ? t('show') : t('movie')];
        if (item.CommunityRating) {
            meta.push('★ ' + item.CommunityRating);
        }
        var attrs = seerr
            ? ' data-tmdb="' + item.TmdbId + '" data-mediatype="' + esc(item.MediaType) + '"'
            : ' data-id="' + esc(item.Id) + '"';
        var posterOpen = seerr
            ? '<div class="jp-poster" role="button" tabindex="0" data-info="1">'
            : '<a class="jp-poster" href="' + detailsHref(item.Id) + '">';
        var posterClose = seerr ? '</div>' : '</a>';
        var request = '';
        if (seerr) {
            if (item.RequestStatus && item.RequestStatus !== 'none') {
                request = '<span class="jp-status jp-status-' + esc(item.RequestStatus) + '">' + esc(statusLabel(item.RequestStatus)) + '</span>';
            } else if (data && data.CanRequest) {
                request = '<button type="button" class="jp-request"><span class="material-icons" aria-hidden="true">add</span>' + esc(t('request')) + '</button>';
            }
        }
        return '<div class="jp-card' + (seerr ? ' jp-card-seerr' : '') + '"' + attrs + ' data-name="' + esc(item.Name) + '" data-feedback="' + esc(item.Feedback || 'None') + '" title="' + esc(item.Overview || item.Name) + '">' +
            posterOpen +
            (img ? '<img loading="lazy" alt="" src="' + esc(img) + '">' : '<div class="jp-noimg">' + esc(item.Name) + '</div>') +
            (item.Match ? '<span class="jp-match" title="' + esc(t('match', item.Match)) + '">' + item.Match + '%</span>' : '') +
            (seerr ? '<span class="jp-badge">Seerr</span>' : '') +
            posterClose +
            '<div class="jp-actions">' + ratingButtonsHtml(item.Feedback || 'None') + '</div>' +
            request +
            '<div class="jp-card-title">' + esc(item.Name) + '</div>' +
            '<div class="jp-card-meta">' + esc(meta.filter(Boolean).join(' · ')) + '</div>' +
            '<div class="jp-card-reason">' + esc(reasonText(item)) + '</div>' +
            '</div>';
    }

    function cardTarget(card) {
        return card.hasAttribute('data-tmdb')
            ? { tmdbId: parseInt(card.getAttribute('data-tmdb'), 10), mediaType: card.getAttribute('data-mediatype'), name: card.getAttribute('data-name') }
            : { id: card.getAttribute('data-id') };
    }

    function findItem(card) {
        if (!page.data) {
            return null;
        }
        var id = card.getAttribute('data-id');
        var tmdb = card.getAttribute('data-tmdb');
        var found = null;
        (page.data.Sections || []).forEach(function (s) {
            (s.Items || []).forEach(function (it) {
                if ((id && it.Id === id) || (tmdb && String(it.TmdbId) === tmdb && it.Source === 'seerr')) {
                    found = it;
                }
            });
        });
        return found;
    }

    function onPageClick(e) {
        if (!page.root || !page.root.contains(e.target)) {
            return;
        }
        var scroll = e.target.closest('.jp-scroll');
        if (scroll) {
            var row = scroll.parentNode.querySelector('.jp-row');
            row.scrollBy({ left: (scroll.classList.contains('jp-scroll-left') ? -1 : 1) * row.clientWidth * 0.85, behavior: 'smooth' });
            return;
        }
        var card = e.target.closest('.jp-card');
        if (!card) {
            return;
        }
        var rate = e.target.closest('[data-rate]');
        if (rate) {
            e.preventDefault();
            e.stopPropagation();
            var current = card.getAttribute('data-feedback') || 'None';
            handleRateClick(rate, card, cardTarget(card), current).then(function (next) {
                card.setAttribute('data-feedback', next);
                // Same title may appear in several rows
                var twins = page.root.querySelectorAll(card.hasAttribute('data-id')
                    ? '.jp-card[data-id="' + card.getAttribute('data-id') + '"]'
                    : '.jp-card[data-tmdb="' + card.getAttribute('data-tmdb') + '"]');
                for (var i = 0; i < twins.length; i++) {
                    twins[i].setAttribute('data-feedback', next);
                    paintRating(twins[i], next);
                    twins[i].classList.toggle('jp-dismissed', next === 'Dislike');
                }
                var item = findItem(card);
                if (item) {
                    item.Feedback = next;
                }
            });
            return;
        }
        if (e.target.closest('.jp-request')) {
            e.preventDefault();
            requestTitle(card);
            return;
        }
        if (e.target.closest('[data-info]')) {
            showInfo(card);
        }
    }

    function requestTitle(card) {
        var btn = card.querySelector('.jp-request');
        if (!btn || btn.disabled) {
            return;
        }
        btn.disabled = true;
        var target = cardTarget(card);
        api('POST', 'JellyPulse/Request', null, { TmdbId: target.tmdbId, MediaType: target.mediaType }).then(function (res) {
            if (res && res.Success) {
                toast(t('requestOk'));
                var badge = document.createElement('span');
                badge.className = 'jp-status jp-status-pending';
                badge.textContent = t('requested');
                btn.replaceWith(badge);
                var item = findItem(card);
                if (item) {
                    item.RequestStatus = 'pending';
                }
            } else {
                btn.disabled = false;
                toast(t('requestFail', (res && (res.Message || res.StatusCode)) || '?'));
            }
        }, function (e) {
            btn.disabled = false;
            toast(t('requestFail', e.message));
        });
    }

    function showInfo(card) {
        var item = findItem(card);
        if (!item) {
            return;
        }
        var overlay = document.createElement('div');
        overlay.className = 'jp-modal';
        overlay.innerHTML = '<div class="jp-modal-box" role="dialog" aria-modal="true">' +
            '<button type="button" class="jp-modal-close" aria-label="' + esc(t('close')) + '"><span class="material-icons">close</span></button>' +
            (imageUrl(item, 300) ? '<img alt="" src="' + esc(imageUrl(item, 300)) + '">' : '') +
            '<div class="jp-modal-text"><h3>' + esc(item.Name) + (item.Year ? ' <small>(' + item.Year + ')</small>' : '') + '</h3>' +
            '<div class="jp-card-meta">' + esc([item.Type === 'Series' ? t('show') : t('movie'), item.CommunityRating ? '★ ' + item.CommunityRating : ''].filter(Boolean).join(' · ')) + '</div>' +
            '<p>' + esc(item.Overview || '') + '</p>' +
            '<div class="jp-card-reason">' + esc(reasonText(item)) + '</div>' +
            '<div class="jp-modal-actions"></div></div></div>';
        document.body.appendChild(overlay);
        var actions = overlay.querySelector('.jp-modal-actions');
        var clone = card.querySelector('.jp-request, .jp-status');
        if (clone) {
            var proxy = clone.cloneNode(true);
            if (proxy.classList.contains('jp-request')) {
                proxy.addEventListener('click', function () {
                    requestTitle(card);
                    overlay.remove();
                });
            }
            actions.appendChild(proxy);
        }
        function close() { overlay.remove(); document.removeEventListener('keydown', onKey, true); }
        function onKey(ev) { if (ev.key === 'Escape') { ev.stopPropagation(); close(); } }
        overlay.addEventListener('click', function (ev) {
            if (ev.target === overlay || ev.target.closest('.jp-modal-close')) {
                close();
            }
        });
        document.addEventListener('keydown', onKey, true);
    }

    function leavePage() {
        document.documentElement.classList.remove('jp-route');
        if (page.root && !document.body.contains(page.root)) {
            page.root = null;
            page.data = null;
        }
    }

    // ------------------------------------------------------------------ detail page buttons
    var detailState = { itemId: null, pending: null };

    function ensureDetailButtons() {
        if (JP.config && JP.config.ShowDetailButtons === false) {
            return;
        }
        var id = hashParams().get('id');
        if (!id) {
            return;
        }
        var pages = document.querySelectorAll('.itemDetailPage');
        var detail = null;
        for (var i = 0; i < pages.length; i++) {
            if (isVisible(pages[i])) {
                detail = pages[i];
            }
        }
        var bar = detail ? detail.querySelector('.mainDetailButtons') : null;
        if (!bar) {
            return;
        }
        var group = bar.querySelector('.jp-detail-group');
        if (group && group.getAttribute('data-for') === id) {
            return;
        }
        if (detailState.pending === id) {
            return;
        }
        detailState.pending = id;
        api('GET', 'JellyPulse/Feedback/' + encodeURIComponent(id)).then(function (state) {
            detailState.pending = null;
            if (hashParams().get('id') !== id) {
                return;
            }
            var existing = bar.querySelector('.jp-detail-group');
            if (existing) {
                existing.remove();
            }
            if (!state || !state.Eligible) {
                return;
            }
            var g = document.createElement('div');
            g.className = 'jp-detail-group';
            g.setAttribute('data-for', id);
            g.setAttribute('data-feedback', state.Type);
            var isShowOfEpisode = state.ItemId.replace(/-/g, '') !== id.replace(/-/g, '');
            g.title = isShowOfEpisode ? t('rateShow') : '';
            g.innerHTML = ratingButtonsHtml(state.Type, 'button-flat detailButton') +
                (state.FromFavorite ? '<span class="jp-fav-hint material-icons" title="' + esc(t('favorite')) + '">favorite</span>' : '');
            g.addEventListener('click', function (e) {
                var b = e.target.closest('[data-rate]');
                if (!b) {
                    return;
                }
                e.preventDefault();
                e.stopPropagation();
                handleRateClick(b, g, { id: state.ItemId }, g.getAttribute('data-feedback')).then(function (next) {
                    g.setAttribute('data-feedback', next);
                });
            });
            bar.appendChild(g);
        }, function () {
            detailState.pending = null;
        });
    }

    // ------------------------------------------------------------------ "..." context menu
    var lastMenuTarget = null;
    var RATEABLE = { Movie: 1, Series: 1, Season: 1, Episode: 1 };

    function rememberMenuTarget(e) {
        if (!e.target || !e.target.closest) {
            return;
        }
        var menuButton = e.target.closest('[data-action="menu"], .btnCardOptions, .btnMoreCommands, .btnMoreCommandsOverlay');
        if (e.type !== 'contextmenu' && !menuButton) {
            return;
        }
        var holder = e.target.closest('[data-id][data-type]');
        if (holder && RATEABLE[holder.getAttribute('data-type')]) {
            lastMenuTarget = { id: holder.getAttribute('data-id'), ts: Date.now() };
        } else if (menuButton && hashPath() === '/details' && hashParams().get('id')) {
            lastMenuTarget = { id: hashParams().get('id'), ts: Date.now() };
        } else {
            lastMenuTarget = null;
        }
    }

    function enhanceActionSheet(sheet) {
        sheet.setAttribute('data-jp', '1');
        if (JP.config && JP.config.ShowContextMenuEntries === false) {
            return;
        }
        var target = lastMenuTarget;
        lastMenuTarget = null;
        if (!target || Date.now() - target.ts > 3000) {
            return;
        }
        var scroller = sheet.querySelector('.actionSheetScroller');
        if (!scroller || !scroller.querySelector('.actionSheetMenuItem')) {
            return;
        }
        api('GET', 'JellyPulse/Feedback/' + encodeURIComponent(target.id)).then(function (state) {
            if (!state || !state.Eligible || !document.body.contains(sheet)) {
                return;
            }
            var rows = [
                ['SuperLike', 'whatshot', t('superlike')],
                ['Like', 'thumb_up', t('like')],
                ['Dislike', 'thumb_down', t('dislike')]
            ];
            var frag = document.createDocumentFragment();
            rows.forEach(function (r) {
                var active = state.Type === r[0];
                var b = document.createElement('button');
                b.setAttribute('is', 'emby-button');
                b.type = 'button';
                b.className = 'listItem listItem-button actionSheetMenuItem jp-sheet-item' + (active ? ' jp-active' : '');
                b.setAttribute('data-id', 'jellypulse-' + r[0].toLowerCase());
                b.innerHTML = '<span class="actionsheetMenuItemIcon listItemIcon listItemIcon-transparent material-icons ' + r[1] + '" aria-hidden="true"></span>' +
                    '<div class="listItemBody actionsheetListItemBody"><div class="listItemBodyText actionSheetItemText">' +
                    esc(active ? t('removeRating') + ' (' + r[2] + ')' : r[2]) + '</div></div>' +
                    (active ? '<span class="material-icons jp-check" aria-hidden="true">check</span>' : '');
                // Runs before the sheet's own handler, which then simply closes the menu.
                b.addEventListener('click', function () {
                    var next = active ? 'None' : r[0];
                    setFeedback({ id: state.ItemId }, next).then(function () {
                        toast(next === 'None' ? t('removeRating') : (next === 'Dislike' ? t('hidden') : t('saved')));
                        refreshDetailGroup();
                    }, function (e) { toast('JellyPulse: ' + e.message); });
                });
                frag.appendChild(b);
            });
            var divider = document.createElement('div');
            divider.className = 'actionsheetDivider jp-sheet-divider';
            frag.appendChild(divider);
            scroller.insertBefore(frag, scroller.firstChild);
        }, function () { /* not rateable */ });
    }

    function refreshDetailGroup() {
        var g = document.querySelector('.jp-detail-group');
        if (g) {
            g.remove();
        }
        if (hashPath() === '/details') {
            ensureDetailButtons();
        }
    }

    // ------------------------------------------------------------------ end of playback prompt
    var lastPath = hashPath();

    function checkPendingRating() {
        if (JP.config && JP.config.ShowEndOfPlaybackPrompt === false) {
            return;
        }
        api('GET', 'JellyPulse/PendingRating').then(function (item) {
            if (!item || store('dismissed.' + item.Id)) {
                return;
            }
            var box = document.createElement('div');
            box.className = 'jp-prompt';
            var img = imageUrl(item, 120);
            box.innerHTML = (img ? '<img alt="" src="' + esc(img) + '">' : '') +
                '<div class="jp-prompt-body"><div class="jp-prompt-title">' + esc(t('didYouLike', item.Name)) + '</div>' +
                '<div class="jp-actions jp-actions-inline">' + ratingButtonsHtml('None') + '</div></div>' +
                '<button type="button" class="jp-prompt-close" aria-label="' + esc(t('close')) + '"><span class="material-icons">close</span></button>';
            document.body.appendChild(box);
            setTimeout(function () { box.classList.add('jp-prompt-in'); }, 20);
            var timer = setTimeout(close, 20000);
            function close() {
                clearTimeout(timer);
                box.classList.remove('jp-prompt-in');
                setTimeout(function () { box.remove(); }, 300);
            }
            box.addEventListener('click', function (e) {
                var b = e.target.closest('[data-rate]');
                if (b) {
                    handleRateClick(b, box, { id: item.Id }, 'None').then(function () { setTimeout(close, 600); });
                } else if (e.target.closest('.jp-prompt-close')) {
                    store('dismissed.' + item.Id, '1');
                    close();
                }
            });
        }, function () { /* ignore */ });
    }

    // ------------------------------------------------------------------ main loop
    var scheduled = false;

    function scan() {
        scheduled = false;
        if (!client()) {
            return;
        }
        var path = hashPath();
        try {
            ensureNav();
            if (path === ROUTE) {
                ensurePage();
            } else {
                leavePage();
                if (path === '/details') {
                    ensureDetailButtons();
                }
            }
            var sheets = document.querySelectorAll('.actionSheet:not([data-jp])');
            for (var i = 0; i < sheets.length; i++) {
                enhanceActionSheet(sheets[i]);
            }
        } catch (e) {
            console.error('[JellyPulse]', e);
        }
    }

    function schedule() {
        if (!scheduled) {
            scheduled = true;
            requestAnimationFrame(scan);
        }
    }

    function onRouteChange() {
        var path = hashPath();
        document.documentElement.classList.toggle('jp-route', path === ROUTE);
        if (lastPath === '/video' && path !== '/video') {
            setTimeout(checkPendingRating, 1500);
        }
        lastPath = path;
        schedule();
    }

    var pinged = false;

    /** Broken poster (TMDb unreachable, deleted image…): show the title instead of a broken icon. */
    function onImageError(e) {
        var img = e.target;
        if (!img || img.tagName !== 'IMG' || !img.closest('.jp-poster, .jp-modal-box, .jp-prompt')) {
            return;
        }
        var poster = img.closest('.jp-poster');
        if (poster) {
            var card = poster.closest('.jp-card');
            var div = document.createElement('div');
            div.className = 'jp-noimg';
            div.textContent = card ? card.getAttribute('data-name') : '';
            img.replaceWith(div);
        } else {
            img.remove();
        }
    }

    function boot() {
        document.addEventListener('error', onImageError, true);
        document.addEventListener('click', rememberMenuTarget, true);
        document.addEventListener('contextmenu', rememberMenuTarget, true);
        document.addEventListener('click', onPageClick, false);
        window.addEventListener('hashchange', onRouteChange);
        new MutationObserver(schedule).observe(document.body, { childList: true, subtree: true });
        document.documentElement.classList.toggle('jp-route', hashPath() === ROUTE);

        // Wait for login, then load settings and report to the admin self-check.
        var wait = setInterval(function () {
            if (!client()) {
                return;
            }
            loadConfig().then(function () {
                schedule();
                if (!pinged) {
                    pinged = true;
                    api('POST', 'JellyPulse/Diagnostics/Ping', { version: JP.version }).catch(function () { });
                }
            }, function () { });
            schedule();
            if (pinged) {
                clearInterval(wait);
            }
        }, 1000);
        schedule();
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', boot);
    } else {
        boot();
    }
})();
