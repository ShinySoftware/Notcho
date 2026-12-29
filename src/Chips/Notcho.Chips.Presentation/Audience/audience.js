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
    const LANGUAGE_KEY = 'notcho.audience.language';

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
        tooMany: S.ErrTooMany,
        picks: S.ErrPicks,
        gone: S.BoardGone,
        answered: S.BoardAnswered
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

    // The options picked and not yet sent, for a poll that takes several; and whether this phone is changing its vote.
    let picked = [];
    let changing = false;
    // When an open poll's time is up, by this phone's clock (the server says how long is left, never when).
    let deadline = null;
    let ticker = null;

    function renderPoll(p) {
        const before = poll;
        poll = p;
        const card = $('poll');
        if (!p) {
            card.classList.add('hidden');
            stopTicking();
            return;
        }
        if (!before || before.id !== p.id || !p.open) {
            picked = [];
            changing = false;
        }
        card.classList.remove('hidden');
        $('pollQuestion').textContent = p.question;
        deadline = p.open && p.secondsLeft !== null && p.secondsLeft !== undefined ? Date.now() + p.secondsLeft * 1000 : null;

        const voted = Array.isArray(p.voted) && p.voted.length > 0;
        const choosing = p.open && (!voted || changing) && !timeUp();
        const options = $('options');
        if (choosing)
            options.replaceChildren(...p.options.map((text, i) => choice(p, text, i)));
        else if (p.counts)
            options.replaceChildren(...p.options.map((text, i) => result(p, text, i)));
        else
            options.replaceChildren(...p.options.map((text, i) => plain(p, text, i)));

        const actions = $('pollActions');
        actions.replaceChildren();
        if (choosing && p.picks > 1)
            actions.append(button(S.PollVote, () => vote(picked), picked.length === 0));
        else if (!choosing && p.open && voted && p.canChange && !timeUp())
            actions.append(button(S.PollChange, () => { changing = true; picked = p.picks > 1 ? [...p.voted] : []; renderPoll(poll); }));

        $('pollNote').textContent = note(p, voted, choosing);
        tick();
        if (deadline !== null && !ticker)
            ticker = setInterval(tick, 250);
        else if (deadline === null)
            stopTicking();
    }

    function note(p, voted, choosing) {
        if (!p.open) {
            if (p.quiz && p.correct !== null && p.correct !== undefined && voted)
                return p.voted.includes(p.correct) ? S.PollRight : S.PollWrong;
            return S.PollClosed;
        }
        if (choosing)
            return p.picks > 1 ? format(S.PollPickUpToFormat, p.picks) : '';
        if (!p.counts)
            return S.PollHidden;
        return p.canChange ? S.PollVotedChange : S.PollVoted;
    }

    function timeUp() {
        return deadline !== null && deadline - Date.now() <= 0;
    }

    function tick() {
        const clock = $('pollClock');
        if (deadline === null) {
            clock.classList.add('hidden');
            return;
        }
        const left = Math.max(0, Math.ceil((deadline - Date.now()) / 1000));
        clock.classList.remove('hidden');
        clock.classList.toggle('low', left <= 10);
        clock.textContent = left > 0 ? format(S.PollLeftFormat, `${Math.floor(left / 60)}:${String(left % 60).padStart(2, '0')}`) : S.PollTimeUp;
        // Time's up here: the choices go, though the server has the last word on what was counted.
        if (left === 0 && $('options').querySelector('button.option')) {
            stopTicking();
            renderPoll({ ...poll, secondsLeft: 0 });
        }
    }

    function stopTicking() {
        if (ticker)
            clearInterval(ticker);
        ticker = null;
        if (deadline === null)
            $('pollClock').classList.add('hidden');
    }

    function button(text, click, disabled) {
        const b = document.createElement('button');
        b.type = 'button';
        b.className = 'button';
        b.textContent = text;
        b.disabled = !!disabled;
        b.addEventListener('click', click);
        return b;
    }

    function choice(p, text, i) {
        const b = document.createElement('button');
        b.type = 'button';
        b.className = 'option' + (picked.includes(i) ? ' picked' : '');
        b.textContent = text;
        if (p.picks > 1) {
            b.setAttribute('aria-pressed', picked.includes(i) ? 'true' : 'false');
            b.addEventListener('click', () => {
                if (picked.includes(i))
                    picked = picked.filter(x => x !== i);
                else if (picked.length < p.picks)
                    picked = [...picked, i];
                renderPoll(poll);
            });
        } else {
            b.addEventListener('click', () => vote([i]));
        }
        return b;
    }

    /** An option without its count: the results are hidden until the poll closes. */
    function plain(p, text, i) {
        const row = document.createElement('div');
        row.className = 'result plain' + (mine(p, i) ? ' mine' : '');
        const label = document.createElement('span');
        label.className = 'label';
        label.textContent = text;
        row.append(label);
        return row;
    }

    function mine(p, i) {
        return Array.isArray(p.voted) && p.voted.includes(i);
    }

    function result(p, text, i) {
        const row = document.createElement('div');
        const right = p.correct !== null && p.correct !== undefined && p.correct === i;
        row.className = 'result' + (mine(p, i) ? ' mine' : '') + (right ? ' correct' : '');
        const bar = document.createElement('div');
        bar.className = 'bar';
        // A share of the phones that voted: with several picks each, the shares add up to more than all of them.
        const share = p.total > 0 ? Math.round(100 * p.counts[i] / p.total) : 0;
        bar.style.width = Math.min(100, share) + '%';
        const label = document.createElement('span');
        label.className = 'label';
        label.textContent = right ? `\u2713 ${text}` : text;
        const count = document.createElement('span');
        count.className = 'count';
        count.textContent = `${p.counts[i] === 1 ? S.OneVote : format(S.VotesFormat, p.counts[i])} · ${share}%`;
        row.append(bar, label, count);
        return row;
    }

    async function vote(options) {
        if (!poll || voting || options.length === 0)
            return;
        voting = true;
        try {
            const error = await send('/api/vote', { client, poll: poll.id, option: options[0], options });
            if (error) {
                $('pollNote').textContent = error;
                return;
            }
            // Shown at once; the server's next state brings the counts as they are.
            const before = Array.isArray(poll.voted) ? poll.voted : [];
            const counts = poll.counts ? poll.counts.map((c, i) => c - (before.includes(i) ? 1 : 0) + (options.includes(i) ? 1 : 0)) : null;
            changing = false;
            picked = [];
            renderPoll({ ...poll, voted: [...options].sort((a, b) => a - b), counts, total: poll.total + (before.length ? 0 : 1), secondsLeft: deadline === null ? null : (deadline - Date.now()) / 1000 });
        } finally {
            voting = false;
        }
    }

    // ---------------------------------------------------------------- reactions

    /** The reactions the computer takes, by their names on the wire, with their emoji and their label's string. */
    const REACTIONS = [
        ['heart', '\u2764\uFE0F', 'ReactHeart'],
        ['clap', '\u{1F44F}', 'ReactClap'],
        ['laugh', '\u{1F602}', 'ReactLaugh'],
        ['wow', '\u{1F62E}', 'ReactWow'],
        ['thumbsup', '\u{1F44D}', 'ReactThumbsUp'],
        ['party', '\u{1F389}', 'ReactParty']
    ];

    function buildReactions() {
        const row = $('reactions');
        for (const [name, glyph, label] of REACTIONS) {
            const button = document.createElement('button');
            button.type = 'button';
            button.className = 'react';
            button.textContent = glyph;
            button.setAttribute('aria-label', S[label] || name);
            button.addEventListener('click', () => react(name, button));
            row.appendChild(button);
        }
    }

    /** The buttons show while the show runs and the computer takes reactions. */
    function renderReact(on) {
        $('react').classList.toggle('hidden', !on);
    }

    async function react(name, button) {
        // Pops on each tap, even a quick second one.
        button.classList.remove('sent');
        void button.offsetWidth;
        button.classList.add('sent');
        const error = await send('/api/react', { client, reaction: name });
        // Tapping faster than the computer takes them just drops the extra ones.
        $('reactNote').textContent = error && error !== errors.tooMany ? error : '';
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

    // ---------------------------------------------------------------- the room's questions

    // Followed on their own, with a version of their own, once the state first says they're listed.
    let board = null;
    let boardVersion = 0;
    let followingBoard = false;
    // Upvotes on their way: the button shows them at once, and the list as the server last said waits for them.
    const sending = new Map();

    function renderBoard(b) {
        board = b;
        const card = $('board');
        if (!b || !b.on) {
            card.classList.add('hidden');
            return;
        }
        card.classList.remove('hidden');
        $('boardHint').textContent = b.questions.length === 0 ? S.BoardEmpty : b.open ? S.BoardHint : S.BoardClosed;
        const mine = new Set(b.upvoted);
        $('boardList').replaceChildren(...b.questions.map(q => asked(q, mine, b.open)));
    }

    function asked(q, mine, open) {
        const item = document.createElement('li');
        item.className = 'asked' + (q.answered ? ' answered' : '');
        const words = document.createElement('div');
        words.className = 'words';
        const text = document.createElement('div');
        text.className = 'text';
        text.textContent = q.text;
        words.append(text);
        if (q.name || q.answered) {
            const who = document.createElement('div');
            who.className = 'who';
            if (q.answered) {
                const done = document.createElement('span');
                done.className = 'done';
                done.textContent = '\u2713 ' + S.Answered;
                who.append(done);
            }
            if (q.name)
                who.append(document.createTextNode((q.answered ? ' \u00B7 ' : '') + q.name));
            words.append(who);
        }

        // What this phone has said, before the server says it back.
        const up = sending.has(q.id) ? sending.get(q.id) : mine.has(q.id);
        const had = mine.has(q.id);
        const votes = q.votes + (up === had ? 0 : up ? 1 : -1);
        const button = document.createElement('button');
        button.type = 'button';
        button.className = 'upvote';
        button.setAttribute('aria-pressed', up ? 'true' : 'false');
        button.setAttribute('aria-label', format(up ? S.UpvotedFormat : S.UpvoteFormat, Math.max(0, votes)));
        button.disabled = !open || q.answered;
        const arrow = document.createElement('span');
        arrow.className = 'arrow';
        arrow.textContent = '\u25B2';
        const count = document.createElement('span');
        count.textContent = String(Math.max(0, votes));
        button.append(arrow, count);
        button.addEventListener('click', () => upvote(q.id, !up));
        item.append(words, button);
        return item;
    }

    async function upvote(id, up) {
        if (sending.has(id))
            return;
        sending.set(id, up);
        renderBoard(board);
        const error = await send('/api/upvote', { client, question: id, up });
        sending.delete(id);
        $('boardNote').textContent = error || '';
        // Taken: kept as said until the list comes back with it; refused, the button goes back.
        if (!error && board) {
            const upvoted = board.upvoted.filter(x => x !== id);
            const was = board.upvoted.includes(id);
            board = {
                ...board,
                upvoted: up ? [...upvoted, id] : upvoted,
                questions: board.questions.map(q => q.id === id && was !== up ? { ...q, votes: q.votes + (up ? 1 : -1) } : q)
            };
        }
        renderBoard(board);
    }

    async function followBoard() {
        if (followingBoard)
            return;
        followingBoard = true;
        for (;;) {
            try {
                const response = await fetch(`/api/questions?since=${boardVersion}&client=${encodeURIComponent(client)}`, { cache: 'no-store' });
                if (!response.ok)
                    throw new Error(String(response.status));
                const list = await response.json();
                const changed = list.version !== boardVersion;
                boardVersion = list.version;
                renderBoard(list);
                // A whole room is answered at once: each phone asks again after a moment of its own, so they don't all
                // arrive together; an answer with nothing new waits a little longer.
                await sleep(changed ? Math.random() * 600 : 500);
            } catch {
                await sleep(3000);
            }
        }
    }

    // ---------------------------------------------------------------- live captions

    // The language this phone reads them in, by its code; empty for as spoken. Kept in the browser, as the id is.
    let language = (() => {
        try { return localStorage.getItem(LANGUAGE_KEY) || ''; } catch { return ''; }
    })();
    let captionsVersion = 0;
    let followingCaptions = false;
    let languagesLoaded = false;
    // Asks again at once when the language changes, rather than waiting out the answer on its way.
    let captionsAsk = null;

    async function loadLanguages() {
        if (languagesLoaded)
            return;
        languagesLoaded = true;
        try {
            const response = await fetch('/api/languages', { cache: 'no-cache' });
            const offered = response.ok ? (await response.json()).languages : [];
            const pick = $('captionsLanguage');
            if (!offered.length) {
                pick.classList.add('hidden');
                return;
            }
            const spoken = document.createElement('option');
            spoken.value = '';
            spoken.textContent = S.CaptionsAsSpoken;
            pick.replaceChildren(spoken, ...offered.map(l => {
                const option = document.createElement('option');
                option.value = l.code;
                option.textContent = l.name;
                return option;
            }));
            if (!offered.some(l => l.code === language))
                language = '';
            pick.value = language;
            pick.classList.remove('hidden');
        } catch {
            languagesLoaded = false;
        }
    }

    function pickLanguage() {
        language = $('captionsLanguage').value || '';
        try { localStorage.setItem(LANGUAGE_KEY, language); } catch { /* kept for this visit only */ }
        captionsVersion = 0;
        if (captionsAsk)
            captionsAsk.abort();
    }

    function renderCaptions(c) {
        const card = $('captions');
        if (!c || !c.on) {
            card.classList.add('hidden');
            $('captionsLines').replaceChildren();
            return;
        }
        card.classList.remove('hidden');
        const lines = c.lines.map((line, i) => {
            const p = document.createElement('p');
            p.textContent = line.text;
            if (i < c.lines.length - 2)
                p.className = 'older';
            return p;
        });
        if (c.partial) {
            const p = document.createElement('p');
            p.className = 'partial';
            p.textContent = c.partial;
            lines.push(p);
        } else if (c.speaking) {
            const p = document.createElement('p');
            p.className = 'waiting';
            p.textContent = '\u2026';
            lines.push(p);
        }
        $('captionsLines').replaceChildren(...lines);
        const untranslated = c.language && c.lines.some(l => !l.translated);
        $('captionsNote').textContent = c.crowded ? S.CaptionsCrowded
            : lines.length === 0 ? S.CaptionsWaiting
            : untranslated ? S.CaptionsSomeAsSpoken
            : '';
    }

    async function followCaptions() {
        if (followingCaptions)
            return;
        followingCaptions = true;
        loadLanguages();
        for (;;) {
            captionsAsk = new AbortController();
            try {
                const response = await fetch(`/api/captions?since=${captionsVersion}&lang=${encodeURIComponent(language)}`, { cache: 'no-store', signal: captionsAsk.signal });
                if (!response.ok)
                    throw new Error(String(response.status));
                const captions = await response.json();
                const changed = captions.version !== captionsVersion;
                captionsVersion = captions.version;
                renderCaptions(captions);
                if (!changed)
                    await sleep(500);
            } catch (e) {
                // A new language picked: asked again at once. Anything else: a moment, then again.
                if (!(e && e.name === 'AbortError'))
                    await sleep(3000);
            }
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
                renderReact(state.live && state.reactions);
                if (state.captions)
                    followCaptions();
                else
                    renderCaptions(null);
                if (state.questionList)
                    followBoard();
                else if (board)
                    renderBoard(null);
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
    $('captionsLanguage').addEventListener('change', pickLanguage);
    buildReactions();
    follow();
})();
