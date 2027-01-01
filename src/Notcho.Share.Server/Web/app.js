"use strict";

// The shared folder's page, or the shared files' when a set of files is shared instead (each downloaded by the id
// the listing gives it, folders and "Download all" as zips), or the photo library's (its albums as folders, each
// photo and video with its thumbnail, always read only). Browsing and downloading are plain requests (downloads
// are ranged, so the browser's own download manager can resume them). Uploads go over tus in chunks, so a dropped connection,
// a pause or even a reload carries on from the last byte the computer kept: pick the same file again and
// it picks up where it left off.

(() => {
    const HEADER = { "X-Notcho-Share": "1" };
    const CHUNK = 8 * 1024 * 1024;
    const RETRY_DELAYS = [1000, 2000, 4000, 8000, 15000, 30000];
    // The page's words in the visitor's language, put in the page by the server; {0}, {1} filled in by t().
    const T = JSON.parse(document.getElementById("strings")?.textContent || "{}");
    const t = (key, ...args) => (T[key] ?? key).replace(/\{(\d+)\}/g, (_, i) => String(args[Number(i)] ?? ""));

    const $ = (id) => document.getElementById(id);
    const els = {
        share: $("share"), mode: $("mode"), crumbs: $("crumbs"), list: $("list"),
        upload: $("upload"), newFolder: $("newFolder"), leave: $("leave"), picker: $("picker"), downloadAll: $("downloadAll"),
        drop: $("drop"), uploads: $("uploads"), uploadList: $("uploadList"), uploadsTitle: $("uploadsTitle"),
        clearUploads: $("clearUploads"), toast: $("toast"),
        views: $("views"), viewList: $("viewList"), viewGrid: $("viewGrid")
    };

    const icons = {
        folder: '<svg viewBox="0 0 24 24" fill="currentColor"><path d="M3 7a2 2 0 0 1 2-2h4.2l2 2.4H19a2 2 0 0 1 2 2V17a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z"/></svg>',
        file: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8z"/><path d="M14 3v5h5"/></svg>',
        image: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="4" width="18" height="16" rx="2"/><circle cx="9" cy="10" r="1.8"/><path d="m21 16-5-5-9 9"/></svg>',
        film: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="4" width="18" height="16" rx="2"/><path d="M7 4v16M17 4v16M3 9h4M3 15h4M17 9h4M17 15h4"/></svg>',
        music: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M9 18V5l11-2v13"/><circle cx="6" cy="18" r="3"/><circle cx="17" cy="16" r="3"/></svg>',
        archive: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="4" width="18" height="5" rx="1"/><path d="M5 9v10a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V9M10 13h4"/></svg>',
        download: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><path d="M12 4v11M7 10l5 5 5-5M5 20h14"/></svg>',
        trash: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M4 7h16M10 11v6M14 11v6M6 7l1 12a2 2 0 0 0 2 2h6a2 2 0 0 0 2-2l1-12M9 7V4h6v3"/></svg>',
        upload: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><path d="M12 20V9M7 14l5-5 5 5M5 4h14"/></svg>',
        newFolder: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M3 7a2 2 0 0 1 2-2h4.2l2 2.4H19a2 2 0 0 1 2 2V17a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2zM12 11v5M9.5 13.5h5"/></svg>',
        pause: '<svg viewBox="0 0 24 24" fill="currentColor"><rect x="6" y="5" width="4" height="14" rx="1"/><rect x="14" y="5" width="4" height="14" rx="1"/></svg>',
        play: '<svg viewBox="0 0 24 24" fill="currentColor"><path d="M7 5.5v13a1 1 0 0 0 1.5.86l10.5-6.5a1 1 0 0 0 0-1.72L8.5 4.64A1 1 0 0 0 7 5.5z"/></svg>',
        close: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round"><path d="M6 6l12 12M18 6 6 18"/></svg>',
        text: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8z"/><path d="M14 3v5h5M9 13h6M9 17h6M9 9h1"/></svg>',
        sheet: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="4" y="3" width="16" height="18" rx="2"/><path d="M4 9h16M4 15h16M10 3v18"/></svg>',
        slides: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="4" width="18" height="12" rx="2"/><path d="M12 16v4M8 20h8"/></svg>',
        code: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="m8 8-4 4 4 4M16 8l4 4-4 4M13.5 5l-3 14"/></svg>',
        list: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round"><path d="M9 6h11M9 12h11M9 18h11"/><circle cx="4.5" cy="6" r="1.2" fill="currentColor" stroke="none"/><circle cx="4.5" cy="12" r="1.2" fill="currentColor" stroke="none"/><circle cx="4.5" cy="18" r="1.2" fill="currentColor" stroke="none"/></svg>',
        grid: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linejoin="round"><rect x="4" y="4" width="7" height="7" rx="1.5"/><rect x="13" y="4" width="7" height="7" rx="1.5"/><rect x="4" y="13" width="7" height="7" rx="1.5"/><rect x="13" y="13" width="7" height="7" rx="1.5"/></svg>',
        playing: '<svg viewBox="0 0 24 24" fill="currentColor"><path d="M8 5.5v13a1 1 0 0 0 1.5.86l10-6.5a1 1 0 0 0 0-1.72l-10-6.5A1 1 0 0 0 8 5.5z"/></svg>'
    };

    els.upload.innerHTML = `${icons.upload}<span>${t("Upload")}</span>`;
    els.newFolder.innerHTML = `${icons.newFolder}<span>${t("NewFolder")}</span>`;
    els.downloadAll.innerHTML = `${icons.download}<span>${t("DownloadAll")}</span>`;
    // Every shared file as one zip, written as it downloads: going to it saves it, the page stays.
    els.downloadAll.addEventListener("click", () => { location.href = "/_/zip"; });

    let listing = null;
    const uploads = [];

    // ------------------------------------------------------------------------------ helpers

    const currentPath = () => decodeURIComponent(location.hash.replace(/^#\/?/, ""));
    const join = (a, b) => (a ? `${a}/${b}` : b);

    function el(tag, className, html) {
        const node = document.createElement(tag);
        if (className) node.className = className;
        if (html !== undefined) node.innerHTML = html;
        return node;
    }

    function text(tag, className, value) {
        const node = el(tag, className);
        node.textContent = value;
        return node;
    }

    function bytes(n) {
        if (!Number.isFinite(n) || n < 0) return "";
        const units = t("Units").split(",");
        let i = 0;
        while (n >= 1000 && i < units.length - 1) { n /= 1000; i++; }
        const shown = (n >= 100 || i === 0 ? Math.round(n) : n).toLocaleString(document.documentElement.lang, { maximumFractionDigits: 1 });
        return `${shown} ${units[i]}`;
    }

    function duration(seconds) {
        if (!Number.isFinite(seconds) || seconds < 0) return "";
        if (seconds < 60) return t("SecondsLeft", Math.max(1, Math.round(seconds)));
        if (seconds < 3600) return t("MinutesLeft", Math.round(seconds / 60));
        return t("HoursLeft", Math.floor(seconds / 3600), Math.round((seconds % 3600) / 60));
    }

    function when(iso) {
        const date = new Date(iso);
        // No date at all (an album, a photo the library has none for) shows none, rather than the year 1.
        if (!Number.isFinite(date.getTime()) || date.getFullYear() < 1971) return "";
        const sameYear = date.getFullYear() === new Date().getFullYear();
        return date.toLocaleString(undefined, { month: "short", day: "numeric", year: sameYear ? undefined : "numeric", hour: "numeric", minute: "2-digit" });
    }

    // What sort of file it is, for its icon and, in the grid, the icon's colour: the server says which files open in
    // the viewer (the entry's kind), so that goes first, then the extension.
    const sorts = {
        image: ["png", "jpg", "jpeg", "gif", "webp", "heic", "heif", "avif", "svg", "bmp", "tif", "tiff", "raw", "dng", "cr2", "nef", "arw"],
        video: ["mp4", "mov", "webm", "mkv", "avi", "m4v", "wmv"],
        audio: ["mp3", "m4a", "wav", "flac", "aac", "ogg", "oga", "opus", "aiff"],
        archive: ["zip", "gz", "tgz", "tar", "7z", "rar", "bz2", "xz", "dmg", "iso", "pkg"],
        text: ["txt", "md", "rtf", "doc", "docx", "pages", "odt", "pdf", "epub"],
        sheet: ["csv", "tsv", "xls", "xlsx", "numbers", "ods"],
        slides: ["ppt", "pptx", "key", "odp"],
        code: ["json", "xml", "html", "htm", "css", "js", "ts", "cs", "py", "swift", "java", "kt", "c", "h", "cpp", "go", "rs", "sh", "yml", "yaml", "sql"]
    };
    const sortIcons = { image: "image", video: "film", audio: "music", archive: "archive", text: "text", sheet: "sheet", slides: "slides", code: "code", file: "file" };

    const extensionOf = (name) => (name.includes(".") ? name.split(".").pop().toLowerCase() : "");

    function sortOf(name, kind) {
        if (kind === "image" || kind === "video" || kind === "audio") return kind;
        const ext = extensionOf(name);
        return Object.keys(sorts).find((sort) => sorts[sort].includes(ext)) || "file";
    }

    function iconFor(name, kind) {
        return icons[sortIcons[sortOf(name, kind)]];
    }

    let toastTimer;
    function toast(message) {
        els.toast.textContent = message;
        els.toast.classList.remove("hidden");
        clearTimeout(toastTimer);
        toastTimer = setTimeout(() => els.toast.classList.add("hidden"), 3500);
    }

    async function api(url, options = {}) {
        const response = await fetch(url, { credentials: "same-origin", ...options, headers: { ...(options.headers || {}), ...HEADER } });
        if (response.status === 401) {
            location.reload();
            throw new Error("Signed out");
        }
        return response;
    }

    async function errorOf(response) {
        const body = await response.json().catch(() => ({}));
        return body.error || t("SomethingWrong", response.status);
    }

    // ------------------------------------------------------------------------------ the viewer

    // A picture, a video or a sound opens in the viewer (a Blazor app under /_/view/, fetched only then), at an
    // address naming the file: #/f/<path> in the folder, #/s/<id> in a set. Every file still downloads from its
    // row's download button; the viewer has its own for the one it shows.
    const viewable = (entry) => !entry.isFolder && !!entry.kind && !!(listing && listing.canView);
    const escapePath = (path) => path.split("/").map(encodeURIComponent).join("/");

    function viewerLink(link, href) {
        link.href = href;
        link.title = t("ViewerOpen");
        // The viewer's Back to the list is then the browser's Back, to this list as it was left.
        link.addEventListener("click", () => {
            try { sessionStorage.setItem("notcho-share-viewer-from", location.href); } catch { }
        });
    }

    // ------------------------------------------------------------------------------ the folder

    // Placeholder rows while a folder loads, like Shiny's SkeletonView: shown only once it's taken long enough to notice,
    // so a quick folder never flickers.
    const SkeletonAfterMs = 150;

    function showSkeleton() {
        const skeleton = $("skeleton");
        if (!skeleton) return;
        els.list.setAttribute("aria-busy", "true");
        els.list.replaceChildren(savedView() === "grid" ? gridSkeleton() : skeleton.content.cloneNode(true));
    }

    // The grid's placeholder tiles, for a visitor who last picked the grid.
    function gridSkeleton() {
        const grid = el("div", "grid skeleton");
        grid.setAttribute("aria-hidden", "true");
        for (let i = 0; i < 12; i++) {
            const tile = el("div", "tile");
            tile.append(el("i", "sk-pic"), el("i", `sk-bar sk-name w${1 + (i % 4)}`));
            grid.append(tile);
        }
        return grid;
    }

    // ------------------------------------------------------------------------------ list or grid

    // The visitor's pick, kept by their browser for every folder; until they pick, a folder that's mostly pictures
    // and videos (a photo album) opens as a grid and anything else as a list.
    const ViewKey = "notcho-share-view";

    function savedView() {
        try {
            const saved = localStorage.getItem(ViewKey);
            return saved === "grid" || saved === "list" ? saved : null;
        } catch {
            return null;
        }
    }

    function viewFor(entries) {
        const saved = savedView();
        if (saved) return saved;
        const files = entries.filter((e) => !e.isFolder);
        const pictures = files.filter((e) => e.thumbnail || e.kind === "image" || e.kind === "video").length;
        return pictures >= 3 && pictures >= files.length * 0.6 ? "grid" : "list";
    }

    els.viewList.innerHTML = icons.list;
    els.viewGrid.innerHTML = icons.grid;
    [[els.viewList, "list"], [els.viewGrid, "grid"]].forEach(([button, view]) => {
        button.addEventListener("click", () => {
            try { localStorage.setItem(ViewKey, view); } catch { }
            if (listing) render();
        });
    });

    function showViews(entries, view) {
        els.views.classList.toggle("hidden", entries.length === 0);
        els.viewList.setAttribute("aria-pressed", String(view === "list"));
        els.viewGrid.setAttribute("aria-pressed", String(view === "grid"));
    }

    async function load() {
        const path = currentPath();
        const slow = setTimeout(showSkeleton, SkeletonAfterMs);
        let response;
        try {
            response = await api(`/_/api/list?path=${encodeURIComponent(path)}`);
        } finally {
            clearTimeout(slow);
            els.list.removeAttribute("aria-busy");
        }
        if (!response.ok) {
            if (path) { location.hash = ""; return; }
            els.list.replaceChildren(empty(t("CantShow"), await errorOf(response)));
            return;
        }
        listing = await response.json();
        render();
    }

    function empty(title, detail) {
        const node = el("div", "empty");
        node.append(text("strong", "", title), text("span", "", detail));
        return node;
    }

    function render() {
        const { share, path, canWrite, hasCode, entries, isSet, isPhotos } = listing;
        document.title = path ? `${path.split("/").pop()} - ${share}` : share;
        els.share.textContent = share;
        els.upload.classList.toggle("hidden", !canWrite);
        els.newFolder.classList.toggle("hidden", !canWrite);
        els.leave.classList.toggle("hidden", !hasCode);
        els.downloadAll.classList.toggle("hidden", !isSet || entries.length < 2);
        els.crumbs.classList.toggle("hidden", !!isSet);
        if (isSet) {
            renderSet(entries);
            return;
        }
        els.mode.textContent = canWrite ? t("CanWrite") : t("CanRead");
        if (isPhotos && path) {
            els.mode.textContent += ` · ${entries.length === 1 ? t("OneItem") : t("ItemCount", entries.length)}`;
        }

        // Breadcrumbs: the share, then each folder down to this one.
        const crumbs = [];
        const home = text("a", "", share);
        home.href = "#/";
        crumbs.push(home);
        const parts = path ? path.split("/") : [];
        parts.forEach((part, i) => {
            crumbs.push(text("span", "sep", "/"));
            if (i === parts.length - 1) {
                crumbs.push(text("span", "here", part));
            } else {
                const link = text("a", "", part);
                link.href = "#/" + parts.slice(0, i + 1).map(encodeURIComponent).join("/");
                crumbs.push(link);
            }
        });
        els.crumbs.replaceChildren(...crumbs);

        frames.reset();
        const view = viewFor(entries);
        showViews(entries, view);
        if (entries.length === 0) {
            const detail = isPhotos ? (path ? t("EmptyAlbum") : t("NoAlbums")) : canWrite ? t("DropOrUpload") : t("EmptyFolder");
            els.list.replaceChildren(empty(t("NothingYet"), detail));
            return;
        }
        if (view === "grid") {
            const grid = el("div", "grid");
            grid.append(...entries.map((entry) => tile(entry, path, canWrite)));
            els.list.replaceChildren(grid);
            return;
        }

        const head = el("div", "row head");
        head.append(el("span"), text("span", "", t("Name")), text("span", "size", t("Size")), text("span", "date", isPhotos ? t("Taken") : t("Modified")), el("span"));
        const rows = entries.map((entry) => row(entry, path, canWrite));
        els.list.replaceChildren(head, ...rows);
    }

    // A set of files: no folders to go into, so no crumbs; each file by its id, a folder in it as a zip.
    function renderSet(entries) {
        const count = entries.length === 1 ? t("OneFile") : t("FileCount", entries.length);
        els.mode.textContent = `${t("CanRead")} · ${count}`;
        frames.reset();
        const view = viewFor(entries);
        showViews(entries, view);
        if (entries.length === 0) {
            els.list.replaceChildren(empty(t("NothingShared"), t("NothingSharedDetail")));
            return;
        }
        if (view === "grid") {
            const grid = el("div", "grid");
            grid.append(...entries.map(setTile));
            els.list.replaceChildren(grid);
            return;
        }
        const head = el("div", "row head");
        head.append(el("span"), text("span", "", t("Name")), text("span", "size", t("Size")), text("span", "date", t("Modified")), el("span"));
        els.list.replaceChildren(head, ...entries.map(setRow));
    }

    function setRow(entry) {
        const href = `/_/get?id=${encodeURIComponent(entry.id)}`;
        const saveAs = entry.isFolder ? `${entry.name}.zip` : entry.name;
        const node = el("div", "row item");
        const icon = entry.isFolder ? icons.archive : iconFor(entry.name, entry.kind);
        node.append(entry.thumbnail ? thumbnail(setThumb(entry, 96), icon) : el("span", `icon ${entry.isFolder ? "folder" : "file"}`, icon));
        const name = el("span", "name");
        const link = text("a", "", entry.isFolder ? saveAs : entry.name);
        if (viewable(entry)) {
            viewerLink(link, `/_/view/#/s/${encodeURIComponent(entry.id)}`);
        } else {
            link.href = href;
            link.setAttribute("download", saveAs);
        }
        name.append(link);
        node.append(name);
        node.append(text("span", "size", entry.isFolder ? "" : bytes(entry.size)));
        node.append(text("span", "date", when(entry.modified)));
        const tools = el("span", "tools");
        const download = el("a", "tool", icons.download);
        download.href = href;
        download.setAttribute("download", saveAs);
        download.title = entry.isFolder ? t("DownloadZip") : t("Download");
        tools.append(download);
        node.append(tools);
        return node;
    }

    function row(entry, path, canWrite) {
        const full = join(path, entry.name);
        const node = el("div", "row item");
        const icon = entry.isFolder ? icons.folder : iconFor(entry.name, entry.kind);
        node.append(entry.thumbnail ? thumbnail(folderThumb(full, 96), icon) : el("span", `icon ${entry.isFolder ? "folder" : "file"}`, icon));

        const name = el("span", "name");
        const link = text("a", "", entry.name);
        const href = `/_/dl?path=${encodeURIComponent(full)}`;
        if (entry.isFolder) {
            link.href = "#/" + escapePath(full);
        } else if (viewable(entry)) {
            viewerLink(link, "/_/view/#/f/" + escapePath(full));
        } else {
            link.href = href;
            link.setAttribute("download", entry.name);
        }
        name.append(link);
        node.append(name);
        node.append(text("span", "size", entry.isFolder ? count(entry.count) : bytes(entry.size)));
        node.append(text("span", "date", when(entry.modified)));

        const tools = el("span", "tools");
        if (!entry.isFolder) {
            const download = el("a", "tool", icons.download);
            download.href = href;
            download.setAttribute("download", entry.name);
            download.title = t("Download");
            tools.append(download);
        }
        // A photo sent as a JPEG can be had as it was taken, too.
        if (entry.original) {
            const original = el("a", "tool", icons.file);
            original.href = `${href}&original=1`;
            original.setAttribute("download", entry.original);
            original.title = t("DownloadOriginal");
            tools.append(original);
        }
        if (canWrite) {
            const remove = el("button", "tool danger", icons.trash);
            remove.type = "button";
            remove.title = t("Delete");
            remove.addEventListener("click", () => removeEntry(entry, full));
            tools.append(remove);
        }
        node.append(tools);
        return node;
    }

    // An album's count of photos and videos, where a folder's size would be; nothing for any other folder.
    function count(n) {
        if (typeof n !== "number") return "";
        return n === 1 ? t("OneItem") : t("ItemCount", n.toLocaleString(document.documentElement.lang));
    }

    // Where a file's thumbnail is: by its path in the folder or the library, by its id in a set.
    const folderThumb = (full, size) => `/_/thumb?path=${encodeURIComponent(full)}&size=${size}`;
    const setThumb = (entry, size) => `/_/thumb?id=${encodeURIComponent(entry.id)}&size=${size}`;

    // A picture's or a video's own picture, fetched only as its row scrolls into view; the kind's icon if it can't be made.
    function thumbnail(url, icon) {
        const node = el("span", "icon thumb");
        node.append(picture(url, () => node.replaceWith(el("span", "icon file", icon))));
        return node;
    }

    function picture(url, failed) {
        const image = document.createElement("img");
        image.loading = "lazy";
        image.decoding = "async";
        image.alt = "";
        image.addEventListener("error", failed, { once: true });
        image.src = url;
        return image;
    }

    // ------------------------------------------------------------------------------ the grid

    const GridThumb = 360;

    // A tile for the folder's or the library's file or folder: its picture (or a video's first frame, or the kind's
    // icon), its name and its size, opening as its row's name does; the row's buttons over its corner.
    function tile(entry, path, canWrite) {
        const full = join(path, entry.name);
        const href = `/_/dl?path=${encodeURIComponent(full)}`;
        const link = el("a", "tile-open");
        if (entry.isFolder) {
            link.href = "#/" + escapePath(full);
        } else if (viewable(entry)) {
            viewerLink(link, "/_/view/#/f/" + escapePath(full));
        } else {
            link.href = href;
            link.setAttribute("download", entry.name);
        }
        const pic = entry.isFolder
            ? folderPic()
            : filePic(entry, entry.thumbnail ? folderThumb(full, GridThumb) : null, `${href}&preview=1`);
        const meta = entry.isFolder ? count(entry.count) : bytes(entry.size);

        const tools = [];
        if (!entry.isFolder) tools.push(downloadTool(href, entry.name, t("Download")));
        if (entry.original) tools.push(downloadTool(`${href}&original=1`, entry.original, t("DownloadOriginal"), icons.file));
        if (canWrite) {
            const remove = el("button", "tool danger", icons.trash);
            remove.type = "button";
            remove.title = t("Delete");
            remove.addEventListener("click", () => removeEntry(entry, full));
            tools.push(remove);
        }
        return tileNode(entry, link, pic, meta, tools);
    }

    // A tile for a set's file (by its id) or folder (a zip of it).
    function setTile(entry) {
        const href = `/_/get?id=${encodeURIComponent(entry.id)}`;
        const saveAs = entry.isFolder ? `${entry.name}.zip` : entry.name;
        const link = el("a", "tile-open");
        if (viewable(entry)) {
            viewerLink(link, `/_/view/#/s/${encodeURIComponent(entry.id)}`);
        } else {
            link.href = href;
            link.setAttribute("download", saveAs);
        }
        const pic = entry.isFolder
            ? sortPic("archive", icons.archive, "zip")
            : filePic(entry, entry.thumbnail ? setThumb(entry, GridThumb) : null, `${href}&preview=1`);
        const tools = [downloadTool(href, saveAs, entry.isFolder ? t("DownloadZip") : t("Download"))];
        return tileNode({ ...entry, name: saveAs }, link, pic, entry.isFolder ? "" : bytes(entry.size), tools);
    }

    function tileNode(entry, link, pic, meta, tools) {
        const node = el("div", "tile");
        const shown = when(entry.modified);
        link.append(pic, text("span", "tile-name", entry.name), text("span", "tile-meta", meta || "\u00a0"));
        link.title = shown ? `${entry.name}\n${shown}` : entry.name;
        node.append(link);
        if (tools.length) {
            const bar = el("span", "tile-tools");
            bar.append(...tools);
            node.append(bar);
        }
        return node;
    }

    function downloadTool(href, saveAs, title, icon = icons.download) {
        const download = el("a", "tool", icon);
        download.href = href;
        download.setAttribute("download", saveAs);
        download.title = title;
        return download;
    }

    const folderPic = () => el("span", "tile-pic folder", icons.folder);

    // The kind's icon, tinted by its sort, with the extension under it so a PDF isn't mistaken for a Word file.
    function sortPic(sort, icon, ext) {
        const node = el("span", `tile-pic sort-${sort}`, icon);
        if (ext) node.append(text("span", "tile-ext", ext.slice(0, 5)));
        return node;
    }

    function filePic(entry, thumbUrl, previewUrl) {
        const sort = sortOf(entry.name, entry.kind);
        const icon = () => sortPic(sort, icons[sortIcons[sort]], extensionOf(entry.name));
        if (thumbUrl) {
            const node = el("span", "tile-pic photo");
            node.append(picture(thumbUrl, () => node.replaceWith(icon())));
            if (entry.kind === "video") node.append(el("span", "tile-play", icons.playing));
            return node;
        }
        // A video the browser can play, and the computer made no picture of: its first frame, read by the browser.
        if (entry.kind === "video" && listing && listing.canView) {
            const node = icon();
            node.append(el("span", "tile-play", icons.playing));
            frames.watch(node, previewUrl);
            return node;
        }
        return icon();
    }

    // Videos' first frames, a couple at a time as their tiles come into view: each is drawn into a canvas and the
    // video let go of, so a grid of films never holds the browser's few connections to the computer open.
    const frames = (() => {
        const Together = 2;
        const GiveUpMs = 10000;
        const waiting = [];
        let running = 0;
        let generation = 0;
        const seen = "IntersectionObserver" in window
            ? new IntersectionObserver((changes) => changes.filter((c) => c.isIntersecting).forEach((c) => {
                seen.unobserve(c.target);
                waiting.push(c.target);
                next();
            }), { rootMargin: "300px" })
            : null;

        function next() {
            while (running < Together && waiting.length) {
                const node = waiting.shift();
                if (node.isConnected) read(node, generation);
            }
        }

        function read(node, asked) {
            running++;
            const video = document.createElement("video");
            video.muted = true;
            video.playsInline = true;
            video.preload = "metadata";
            let over = false;
            const finish = () => {
                if (over) return;
                over = true;
                clearTimeout(timer);
                video.removeAttribute("src");
                video.load();
                if (asked === generation) running--;
                next();
            };
            const timer = setTimeout(finish, GiveUpMs);
            video.addEventListener("loadedmetadata", () => {
                video.currentTime = Math.min(1, (video.duration || 0) / 3);
            }, { once: true });
            video.addEventListener("seeked", () => {
                if (node.isConnected && video.videoWidth > 0) {
                    const scale = Math.min(1, GridThumb / Math.min(video.videoWidth, video.videoHeight));
                    const canvas = document.createElement("canvas");
                    canvas.width = Math.round(video.videoWidth * scale);
                    canvas.height = Math.round(video.videoHeight * scale);
                    try {
                        canvas.getContext("2d").drawImage(video, 0, 0, canvas.width, canvas.height);
                        node.replaceChildren(canvas, el("span", "tile-play", icons.playing));
                        node.className = "tile-pic photo";
                    } catch { }
                }
                finish();
            }, { once: true });
            video.addEventListener("error", finish, { once: true });
            video.src = node.dataset.frame;
        }

        return {
            watch(node, url) {
                if (!seen) return;
                node.dataset.frame = url;
                seen.observe(node);
            },
            // A new folder shown: what was waiting for the last one is dropped, and what's still reading ends on its own.
            reset() {
                generation++;
                running = 0;
                waiting.length = 0;
                seen?.disconnect();
            }
        };
    })();

    async function removeEntry(entry, full) {
        if (!confirm(entry.isFolder ? t("DeleteFolder", entry.name) : t("DeleteFile", entry.name))) return;
        const response = await api("/_/api/delete", { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ path: full }) });
        if (!response.ok) { toast(await errorOf(response)); return; }
        toast(t("Deleted", entry.name));
        load();
    }

    els.newFolder.addEventListener("click", async () => {
        const name = prompt(t("NameNewFolder"));
        if (!name || !name.trim()) return;
        const response = await api("/_/api/folder", { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ path: currentPath(), name: name.trim() }) });
        if (!response.ok) { toast(await errorOf(response)); return; }
        load();
    });

    els.leave.addEventListener("click", async () => {
        await fetch("/_/leave", { method: "POST", headers: HEADER, credentials: "same-origin" });
        location.reload();
    });

    window.addEventListener("hashchange", load);

    // The page's own placeholder rows, for a visitor who last picked the grid: its tiles instead, before the folder comes.
    if (savedView() === "grid" && els.list.querySelector(".skeleton")) showSkeleton();

    // ------------------------------------------------------------------------------ uploads over tus

    els.upload.addEventListener("click", () => els.picker.click());
    els.picker.addEventListener("change", () => {
        addFiles([...els.picker.files]);
        els.picker.value = "";
    });

    // Dropping files anywhere on the page, while writing is allowed.
    let dragDepth = 0;
    const canDrop = (e) => listing && listing.canWrite && [...(e.dataTransfer?.types || [])].includes("Files");
    window.addEventListener("dragenter", (e) => { if (!canDrop(e)) return; e.preventDefault(); dragDepth++; els.drop.classList.remove("hidden"); });
    window.addEventListener("dragover", (e) => { if (canDrop(e)) e.preventDefault(); });
    window.addEventListener("dragleave", () => { dragDepth = Math.max(0, dragDepth - 1); if (dragDepth === 0) els.drop.classList.add("hidden"); });
    window.addEventListener("drop", (e) => {
        if (!canDrop(e)) return;
        e.preventDefault();
        dragDepth = 0;
        els.drop.classList.add("hidden");
        addFiles([...e.dataTransfer.files]);
    });

    els.clearUploads.addEventListener("click", () => {
        for (let i = uploads.length - 1; i >= 0; i--) {
            if (uploads[i].state === "done" || uploads[i].state === "failed" || uploads[i].state === "cancelled") {
                uploads[i].node.remove();
                uploads.splice(i, 1);
            }
        }
        refreshUploads();
    });

    function addFiles(files) {
        const dir = currentPath();
        files.filter((f) => f.size >= 0).forEach((file) => {
            const upload = {
                file, dir, url: null, offset: 0, state: "queued", error: "",
                speed: 0, lastBytes: 0, lastTime: 0, attempt: 0, xhr: null, paused: false
            };
            upload.node = uploadNode(upload);
            uploads.push(upload);
            els.uploadList.prepend(upload.node);
            refreshUploads();
            run(upload);
        });
    }

    function uploadNode(upload) {
        const node = el("div", "upload");
        const line = el("div", "line");
        const name = text("span", "file", upload.file.name);
        const pause = el("button", "tool", icons.pause);
        pause.type = "button";
        pause.title = t("Pause");
        pause.addEventListener("click", () => togglePause(upload));
        const cancel = el("button", "tool danger", icons.close);
        cancel.type = "button";
        cancel.title = t("Cancel");
        cancel.addEventListener("click", () => cancelUpload(upload));
        line.append(name, pause, cancel);
        const bar = el("div", "bar");
        const fill = el("span");
        bar.append(fill);
        const stats = el("div", "stats");
        const left = text("span", "", t("Waiting"));
        const right = text("span", "", "");
        stats.append(left, right);
        node.append(line, bar, stats);
        upload.ui = { pause, cancel, fill, left, right };
        return node;
    }

    function refreshUploads() {
        els.uploads.classList.toggle("hidden", uploads.length === 0);
        const going = uploads.filter((u) => u.state === "uploading" || u.state === "queued" || u.state === "waiting").length;
        els.uploadsTitle.textContent = going ? t("UploadingCount", going, uploads.length) : t("Uploads");
    }

    function draw(upload) {
        const { file, offset, state, speed } = upload;
        const fraction = file.size ? offset / file.size : state === "done" ? 1 : 0;
        upload.ui.fill.style.width = `${(fraction * 100).toFixed(1)}%`;
        upload.node.className = `upload ${state}`;
        upload.ui.pause.innerHTML = upload.paused ? icons.play : icons.pause;
        upload.ui.pause.title = upload.paused ? t("Resume") : t("Pause");
        const finished = state === "done" || state === "failed" || state === "cancelled";
        upload.ui.pause.classList.toggle("hidden", finished);
        upload.ui.cancel.classList.toggle("hidden", finished);

        const progress = t("Progress", bytes(offset), bytes(file.size));
        switch (state) {
            case "uploading":
                upload.ui.left.textContent = t("Speed", progress, bytes(speed));
                upload.ui.right.textContent = speed > 0 ? duration((file.size - offset) / speed) : "";
                break;
            case "waiting":
                upload.ui.left.textContent = t("Retrying", progress);
                upload.ui.right.textContent = "";
                break;
            case "paused":
                upload.ui.left.textContent = t("Paused", progress);
                upload.ui.right.textContent = "";
                break;
            case "done":
                upload.ui.left.textContent = t("Uploaded", bytes(file.size));
                upload.ui.right.textContent = "";
                break;
            case "failed":
                upload.ui.left.textContent = upload.error || t("CouldntUpload");
                upload.ui.right.textContent = "";
                break;
            case "cancelled":
                upload.ui.left.textContent = t("Cancelled");
                upload.ui.right.textContent = "";
                break;
            default:
                upload.ui.left.textContent = offset > 0 ? t("ResumingAt", bytes(offset)) : t("Starting");
                upload.ui.right.textContent = "";
        }
        refreshUploads();
    }

    // The same file going to the same folder resumes the upload the computer already has, after a reload too.
    const fingerprint = (upload) => `notcho-share:${upload.dir}:${upload.file.name}:${upload.file.size}:${upload.file.lastModified}`;

    function encodeMetadata(pairs) {
        return Object.entries(pairs).map(([key, value]) => {
            const utf8 = new TextEncoder().encode(value);
            let binary = "";
            utf8.forEach((b) => { binary += String.fromCharCode(b); });
            return `${key} ${btoa(binary)}`;
        }).join(",");
    }

    async function run(upload) {
        upload.state = "queued";
        draw(upload);
        try {
            await locate(upload);
            // An empty file is whole as soon as it's created: there's nothing to send.
            while (upload.offset < upload.file.size) {
                if (upload.paused || upload.state === "cancelled") return;
                upload.state = "uploading";
                draw(upload);
                await sendChunk(upload);
                upload.attempt = 0;
            }
            localStorage.removeItem(fingerprint(upload));
            upload.state = "done";
            draw(upload);
            if (upload.dir === currentPath()) load();
        } catch (error) {
            if (upload.paused || upload.state === "cancelled") return;
            if (error.fatal) {
                upload.state = "failed";
                upload.error = error.message;
                localStorage.removeItem(fingerprint(upload));
                draw(upload);
                return;
            }
            // A dropped connection: wait, ask the computer how much it has, carry on from there.
            upload.state = "waiting";
            draw(upload);
            const delay = RETRY_DELAYS[Math.min(upload.attempt, RETRY_DELAYS.length - 1)];
            upload.attempt++;
            setTimeout(() => { if (!upload.paused && upload.state !== "cancelled") run(upload); }, delay);
        }
    }

    function fatal(message) {
        const error = new Error(message);
        error.fatal = true;
        return error;
    }

    /** Finds out where to send bytes: the upload already started (kept from before), or a new one. */
    async function locate(upload) {
        const remembered = upload.url || localStorage.getItem(fingerprint(upload));
        if (remembered) {
            const head = await fetch(remembered, { method: "HEAD", headers: { "Tus-Resumable": "1.0.0", ...HEADER }, credentials: "same-origin", cache: "no-store" });
            if (head.ok) {
                upload.url = remembered;
                upload.offset = Number(head.headers.get("Upload-Offset") || 0);
                return;
            }
            if (head.status === 401) { location.reload(); throw fatal("Signed out"); }
            if (head.status >= 500) throw new Error(t("NoAnswer"));
            localStorage.removeItem(fingerprint(upload));
        }

        const create = await fetch("/_/tus", {
            method: "POST",
            credentials: "same-origin",
            headers: {
                ...HEADER,
                "Tus-Resumable": "1.0.0",
                "Upload-Length": String(upload.file.size),
                "Upload-Metadata": encodeMetadata({ filename: upload.file.name, dir: upload.dir })
            }
        });
        if (create.status === 401) { location.reload(); throw fatal("Signed out"); }
        if (create.status >= 400 && create.status < 500) throw fatal(await errorOf(create));
        if (!create.ok) throw new Error(t("NoAnswer"));
        upload.url = new URL(create.headers.get("Location"), location.href).href;
        upload.offset = 0;
        localStorage.setItem(fingerprint(upload), upload.url);
    }

    /** One chunk, with progress as it goes. XMLHttpRequest rather than fetch: fetch can't report upload progress. */
    function sendChunk(upload) {
        return new Promise((resolve, reject) => {
            const start = upload.offset;
            const end = Math.min(start + CHUNK, upload.file.size);
            const xhr = new XMLHttpRequest();
            upload.xhr = xhr;
            xhr.open("PATCH", upload.url);
            xhr.withCredentials = true;
            xhr.setRequestHeader("Tus-Resumable", "1.0.0");
            xhr.setRequestHeader("Upload-Offset", String(start));
            xhr.setRequestHeader("Content-Type", "application/offset+octet-stream");
            xhr.setRequestHeader("X-Notcho-Share", "1");
            upload.lastTime = performance.now();
            upload.lastBytes = start;
            xhr.upload.onprogress = (e) => {
                const now = performance.now();
                const sent = start + e.loaded;
                const seconds = (now - upload.lastTime) / 1000;
                if (seconds >= 0.5) {
                    const instant = (sent - upload.lastBytes) / seconds;
                    upload.speed = upload.speed ? upload.speed + 0.35 * (instant - upload.speed) : instant;
                    upload.lastTime = now;
                    upload.lastBytes = sent;
                }
                upload.offset = sent;
                draw(upload);
            };
            xhr.onload = () => {
                upload.xhr = null;
                if (xhr.status === 204) {
                    upload.offset = Number(xhr.getResponseHeader("Upload-Offset") || end);
                    draw(upload);
                    resolve();
                } else if (xhr.status === 409 || xhr.status === 423) {
                    // Out of step (another tab, or a half-kept chunk): ask again where it is.
                    upload.url && localStorage.setItem(fingerprint(upload), upload.url);
                    reject(new Error("Out of step"));
                } else if (xhr.status === 401) {
                    location.reload();
                    reject(fatal("Signed out"));
                } else if (xhr.status === 403 || xhr.status === 404 || xhr.status === 410 || xhr.status === 413) {
                    let message = t("Refused");
                    try { message = JSON.parse(xhr.responseText).error || message; } catch { }
                    reject(fatal(message));
                } else {
                    reject(new Error(`Status ${xhr.status}`));
                }
            };
            xhr.onerror = () => { upload.xhr = null; reject(new Error("Network")); };
            xhr.onabort = () => { upload.xhr = null; reject(new Error("Stopped")); };
            xhr.send(upload.file.slice(start, end));
        });
    }

    function togglePause(upload) {
        upload.paused = !upload.paused;
        if (upload.paused) {
            upload.state = "paused";
            upload.xhr && upload.xhr.abort();
            draw(upload);
        } else {
            upload.attempt = 0;
            run(upload);
        }
    }

    async function cancelUpload(upload) {
        upload.state = "cancelled";
        upload.xhr && upload.xhr.abort();
        localStorage.removeItem(fingerprint(upload));
        draw(upload);
        if (upload.url) {
            await fetch(upload.url, { method: "DELETE", headers: { "Tus-Resumable": "1.0.0", ...HEADER }, credentials: "same-origin" }).catch(() => { });
        }
    }

    window.addEventListener("beforeunload", (e) => {
        if (uploads.some((u) => u.state === "uploading" || u.state === "waiting")) {
            e.preventDefault();
            e.returnValue = "";
        }
    });

    load();
})();
