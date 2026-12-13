// The audience page: follows the slide show on the presenter's computer, sends questions and votes in the poll. Every
// piece of text is written with textContent, never as HTML; the page loads nothing from anywhere but its own server.
(() => {
    'use strict';

    const S = JSON.parse(document.getElementById('strings').textContent);
    const $ = id => document.getElementById(id);
    const format = (text, ...values) => (text || '').replace(/\{(\d)\}/g, (m, i) => values[i] ?? m);
    const sleep = ms => new Promise(done => setTimeout(done, ms));
    const HEADER = 'X-Notcho-Audience';
    const CLIENT_KEY = 'notcho.audience.client';

    // This phone's own id: random, kept in the browser so a reload is still one vote.
    const client = (() => {
        let id = null;
        try { id = localStorage.getItem(CLIENT_KEY); } catch { /* private browsing: a new id each visit */ }
        if (id && /^[A-Za-z0-9_-]{16,64}$/.test(id))
            return id;
        const bytes = new Uint8Array(18);
        crypto.getRandomValues(bytes);
        id = btoa(String.fromCharCode(...bytes)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
        try { localStorage.setItem(CLIENT_KEY, id); } catch { /* kept for this visit only */ }
        return id;
    })();

    const errors = {
        off: S.AskOff,
        empty: S.ErrEmpty,
        tooLong: S.ErrTooLong,
        tooSoon: S.ErrTooSoon,
        full: S.ErrFull,
        already: S.PollAlready,
        closed: S.PollClosed,
        tooMany: S.ErrTooMany
    };

    let version = 0;
    let shownPicture = '';
    let poll = null;
    let voting = false;

    // ---------------------------------------------------------------- the slide

    function message(title, hint, tone) {
        $('slide').classList.add('hidden');
        $('screen').className = 'screen ' + (tone || '');
        $('message').classList.remove('hidden');
        $('messageTitle').textContent = title;
        $('messageHint').textContent = hint || '';
        shownPicture = '';
    }

    function showPicture(url) {
        if (url === shownPicture)
            return;
        shownPicture = url;
        // Loaded first, then swapped, so the old slide stays until the new one is ready.
        const next = new Image();
        next.onload = () => {
            if (shownPicture !== url)
                return;
            const slide = $('slide');
            slide.src = url;
            slide.classList.remove('hidden');
            $('message').classList.add('hidden');
            $('screen').className = 'screen';
        };
        next.onerror = () => { if (shownPicture === url) shownPicture = ''; };
        next.src = url;
    }

    function renderShow(s) {
        $('title').textContent = s.live && s.title ? s.title : S.PageTitle;
        if (!s.live) {
            message(S.Waiting, S.WaitingHint);
            $('progress').textContent = '';
            return;
        }
        $('progress').textContent = s.screen === 'end' ? '' : format(S.SlideOfFormat, s.position, s.count);
        if (s.screen === 'black')
            message(S.Dark, '', 'dark');
        else if (s.screen === 'white')
            message(S.Blank, '', 'light');
        else if (s.screen === 'end')
            message(S.EndOfShow, '');
        else
            showPicture(`/api/slide/${encodeURIComponent(s.deck)}/${s.slide}`);
    }

    // ---------------------------------------------------------------- the poll

    function renderPoll(p) {
        poll = p;
        const card = $('poll');
        if (!p) {
            card.classList.add('hidden');
            return;
        }
        card.classList.remove('hidden');
        $('pollQuestion').textContent = p.question;
        const results = !p.open || p.voted !== null && p.voted !== undefined;
        const options = $('options');
        options.replaceChildren(...p.options.map((text, i) => results ? result(p, text, i) : choice(text, i)));
        if (!p.open)
            $('pollNote').textContent = S.PollClosed;
        else if (results)
            $('pollNote').textContent = S.PollVoted;
        else
            $('pollNote').textContent = '';
    }

    function choice(text, i) {
        const button = document.createElement('button');
        button.type = 'button';
        button.className = 'option';
        button.textContent = text;
        button.addEventListener('click', () => vote(i));
        return button;
    }

    function result(p, text, i) {
        const row = document.createElement('div');
        row.className = 'result' + (p.voted === i ? ' mine' : '');
        const bar = document.createElement('div');
        bar.className = 'bar';
        const share = p.total > 0 ? Math.round(100 * p.counts[i] / p.total) : 0;
        bar.style.width = share + '%';
        const label = document.createElement('span');
        label.className = 'label';
        label.textContent = text;
        const count = document.createElement('span');
        count.className = 'count';
        count.textContent = `${p.counts[i] === 1 ? S.OneVote : format(S.VotesFormat, p.counts[i])} · ${share}%`;
        row.append(bar, label, count);
        return row;
    }

    async function vote(option) {
        if (!poll || voting)
            return;
        voting = true;
        try {
            const error = await send('/api/vote', { client, poll: poll.id, option });
            if (error)
                $('pollNote').textContent = error;
            else
                renderPoll({ ...poll, voted: option, counts: poll.counts.map((c, i) => i === option ? c + 1 : c), total: poll.total + 1 });
        } finally {
            voting = false;
        }
    }

    // ---------------------------------------------------------------- questions

    function renderAsk(on) {
        $('ask').classList.toggle('hidden', !on);
    }

    async function ask() {
        const text = $('askText').value.trim();
        if (!text) {
            $('askNote').textContent = S.ErrEmpty;
            return;
        }
        const button = $('askSend');
        button.disabled = true;
        try {
            const error = await send('/api/question', { client, name: $('askName').value.trim(), text });
            $('askNote').textContent = error || S.AskSent;
            if (!error)
                $('askText').value = '';
        } finally {
            button.disabled = false;
        }
    }

    /** Sends JSON with the page's header; null when it was taken, else what to say. */
    async function send(path, body) {
        try {
            const response = await fetch(path, {
                method: 'POST',
                headers: { 'Content-Type': 'application/json', [HEADER]: '1' },
                body: JSON.stringify(body),
                cache: 'no-store'
            });
            if (response.ok)
                return null;
            const reply = await response.json().catch(() => ({}));
            return errors[reply.error] || S.ErrFailed;
        } catch {
            return S.ErrFailed;
        }
    }

    // ---------------------------------------------------------------- following the show

    async function follow() {
        for (;;) {
            try {
                const response = await fetch(`/api/state?since=${version}&client=${encodeURIComponent(client)}`, { cache: 'no-store' });
                if (!response.ok)
                    throw new Error(String(response.status));
                const state = await response.json();
                $('offline').classList.add('hidden');
                const changed = state.version !== version;
                version = state.version;
                renderShow(state);
                renderPoll(state.poll);
                renderAsk(state.questions);
                // The server holds the request until something changes; an answer with nothing new waits a moment.
                if (!changed)
                    await sleep(500);
            } catch {
                $('offline').classList.remove('hidden');
                await sleep(3000);
            }
        }
    }

    $('askSend').addEventListener('click', ask);
    follow();
})();
