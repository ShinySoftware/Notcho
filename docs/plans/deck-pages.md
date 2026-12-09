# Plan: Deck pages (pluggable phone pages)

Make every page of the Deck's phone app work like a chip's tab. Each feature brings its phone page and its part of the
server, and the feature's chip registers them. `App.razor` and `DeckServer` stop naming Deck, Remote and Gamepad, and
ask what pages there are instead. The order this lands in, with the Teleprompter and the Presenter, is in
[the Deck roadmap](deck-roadmap.md).

This plan covers:

1. **The phone side.** How pages are compiled into the Blazor WebAssembly app, registered, and shown or hidden.
2. **The server side.** A page's server part as a module the owning chip registers, with auth, lifecycle and HTTPS
   kept in one place.
3. **Moving over.** The three pages there today, then the **Prompter** page: the teleprompter first, then the
   presenter as its second mode.

Out of scope: pages that reach the phone at runtime as code (like [WASM plugins](wasm-plugins.md), that would need an
interpreter in the phone app); pages from chips outside this repo; how any page looks; the show itself
([presenter notes](presenter-notes.md)).

## What we know today

- **The phone app is closed.** `App.razor` has `enum Page { Deck, Remote, Gamepad }`, three hard-coded tab buttons and
  an `if` per page. It saves the page under `notcho.deck.page` as the enum's name. `index.html` loads `deck.js`,
  `remote.js` and `gamepad.js` with script tags, because the content security policy allows no inline script. Each
  component has its resx (en/es/fr) through `Shiny.Extensions.Localization.Generator`.
- **The server is closed too.** `DeckServerOptions` has one property per feature (`Input`, `Gamepads`). `ApiAsync`
  routes `/api/input` and `/api/gamepad` by name. `Revoke` walks one dictionary per feature, and
  `StartAsync`/`StopAsync` subscribe to each feature's events. Each socket repeats the same checks by hand: it must be
  a WebSocket upgrade, `InputOrigin.IsSameOrigin`, the token as the first frame (`ReadInputAuthAsync`, 10 s), and a
  frame size limit. HTTP calls use `Authorization: Bearer <token>`.
- **An unmerged teleprompter draft follows the same closed pattern.** In the working tree: `TeleprompterWire.cs`
  (contracts), `IDeckTeleprompter`, `DeckServer.Teleprompter.cs` (the socket, with a two-slot outbox and the position
  coalesced to one frame per 66 ms), `DeckServerOptions.Teleprompter` and a route in `ApiAsync`. Separately, in the
  Prompter chip, `TeleprompterService.ScriptHeight` / `Measured` so the place can travel as progress (0 to 1) rather
  than points. The Prompter chip doesn't reference `Notcho.Deck.Server`, so the draft has no owner on the chip side.
  What happens to it is decided below.
- **The Deck chip owns the server.** `DeckRemote` builds `DeckServer` and passes in `DeckInput` and `DeckGamepads`,
  which also live in the Deck chip.
- **The phone app is built into the server.** `Notcho.Deck.Server.csproj`'s `PublishDeckWeb` target publishes
  `Notcho.Deck.Web` (configuration `DeckWeb`, trimmed, no WASM AOT or native relink), zips it and embeds it as
  `Notcho.Deck.zip` (about 8 MB with the .gz copies). It reruns only when `DeckWebInputs` change, and those are
  globbed from `Notcho.Deck.Web` and `Notcho.Deck.Contracts` alone. `SkipDeckWeb=true` skips it.
- **The phone app always comes from the computer it talks to.** Its files are `no-cache` with ETags, so the phone
  never runs pages built for a different server. Routes and wire formats can change freely between releases, with
  no compatibility to keep.
- **Chips already have the pattern.** `ChipBuilder` collects a chip's types. `ChipRegistry` resolves only those of
  running chips (`Items()`, `PresentationSteps()`...), and `IChipHost` hands some of them to other chips (the
  Presentation chip gets every chip's steps). `Notcho.Sdk` already references `Notcho.Deck.Contracts`.
- **UniversalHubs is the hub modules' transport (phase 4, done).** Shiny.UniversalHubs.Http was blocked at 3.1.0
  (`HttpHostTransport.Accept(HttpContext)` internal, the transport only routing an `HttpServer` of its own in DI, the
  client untested in Blazor WebAssembly). The next release adds what the roadmap's appendix asked for:
  `HttpTransportOptions.ExternalServer`, the public `HttpHostTransport.AcceptAsync`, `HostProperties`,
  `IHubContext.Disconnect(predicate)` and a browser-safe client by address. Notcho builds against a local checkout
  until it's published.
- **Tests run the real server.** `Notcho.Deck.Tests` starts a `DeckServer` on loopback with `FakeHost`,
  `MemoryDeviceStore`, `FakeInput` and `FakeGamepads`, pairs over HTTP, and opens the sockets.

## Decisions

| Decision | Choice | Why |
|---|---|---|
| Name | **Deck page**: a phone page plus, usually, one or more server **modules** | It's what the phone app calls the tabs already. |
| How pages reach the phone | **Composed when the app is built.** Each page is a Razor class library that the phone app references and registers. The computer says which pages are on **when the app runs** | WebAssembly can't load code it wasn't built with. Lazy-loaded assemblies are still fixed when the app is built, so they only help the download size (see below). |
| Phone SDK | `Notcho.Deck.Web.Sdk` (Razor class library): page registration, the session (pairing, the event stream, the pages that are on), the shared socket, the bar, the look (`app.css` variables), the pattern for strings | Pages share one connection and one look, and never reference each other. |
| Page projects | One Razor class library per page under `src/DeckPages/` (`Notcho.Deck.Pages.Keys`, `.Remote`, `.Gamepad`, `.Prompter`), sharing a `Directory.Build.props` the way `src/Chips` does | The chip projects are MAUI projects. A WASM app can't reference them, and a nested project would inherit `src/Chips/Directory.Build.props`. |
| Phone composition root | `Notcho.Deck.Web/Program.cs` calls `AddKeysPage()`, `AddRemotePage()`... one line per page, like `AddNotchoDefaultChips` | One list, read by nothing but the registry. |
| Server module contract | `Notcho.Deck.Modules` (new, plain net11.0, references only Contracts and Shiny.UniversalHubs' core): `IDeckPageModule`, `IDeckSocketModule`, `IDeckHubModule`, `DeckHub`, `IDeckPeer`, `IDeckFiles`, `IDeckUploads`, `DeckPageInfo`. `Notcho.Sdk` references it | `ChipBuilder` can then take modules without the SDK pulling in Shiny.Net.HttpServer or the server's insides (pairing store, certificate). A module never sees an `HttpContext`, so it can't skip a check. |
| Registration | `chip.DeckPage<TModule>()` in `ChipBuilder`, beside `chip.Tab<…>()`. `IChipHost.DeckPages` gives the running chips' modules to the Deck chip, and `DeckRemote` passes them in `DeckServerOptions.Pages` | The same path presentation steps take. A chip that fails takes its module with it. |
| Who owns a module | **The chip that has the data.** Deck chip: `remote` (input) and `gamepad`. Prompter chip: `teleprompter`. Presentation chip: `presenter` (it runs the show) | Any chip can add a module, so the Prompter and Presentation chips never reference each other or the Deck chip. |
| Who owns a page library | The feature it's named for. `Notcho.Deck.Pages.Prompter` is one page with two modes: Script (over `teleprompter`) and Slides (over `presenter`). Its Slides files are edited with the Presentation work | The user's answer: the Presenter is merged with the Teleprompter on the phone. One page, two modules, no chip owns the page. |
| Contracts | **Keep the one `Notcho.Deck.Contracts`**, with one file, one namespace and one `JsonSerializerContext` per module (`InputJson`, `GamepadJson`, `TeleprompterJson`, `PresenterJson`). Only the module's owner edits its file | Both sides need it, it's trimmable, and the trimmer drops unused contexts from the phone app. A contracts project per page would mean three projects per page with nothing gained, because both sides ship together. |
| Transport | **Socket modules** (`IDeckSocketModule`, at `/api/p/{id}`: Remote and Gamepad, tuned for latency) and **hub modules** (`IDeckHubModule`, Shiny.UniversalHubs over HTTP only, mounted on the Deck's own `HttpServer`: the Prompter's `teleprompter` and `presenter`). Both kinds sit behind the same auth and lifecycle, so a module moves without touching the page's neighbours | The Prompter's two modules moved first (phase 4), and proved it. |
| Pictures and files | A module may also implement `IDeckFiles`: `GET /api/p/{id}/f/{name}` with the Bearer token, checked by the server, answered with bytes and a content type. The page fetches and shows them as object URLs | Thumbnails for Slides mode, without base64 in socket or hub frames. Kept plain HTTP after the hub move: the browser caches them, and the hub stays small. |
| Uploads | Built (step 8): a module may implement `IDeckUploads`: a tus (resumable) endpoint at `/api/p/{id}/u` on Shiny.Net.HttpServer.Tus (as Share uses), with the Bearer token checked by the server on every request, the module's size limit enforced from `Upload-Length` and while streaming, and the file written only into the module's own folder under Notcho's app data (the presenter's is `<app data>/Notcho/Presenter/Uploads`), under a name the server makes (a GUID, with the phone's extension only when it's plain). Finished, the module gets the device id, the tus id, the phone's file name (as text only) and the path, and owns the file from then | The Presenter's deck upload. A phone that locks mid-upload resumes; the module can't choose where a file lands. Stays HTTP after the hub move. |
| Visibility | A page is **shown** or **hidden** by the computer: hidden when none of its modules is shown. A module is hidden when its chip isn't running, its `IsShown` says the system can't do it, or the user hid it from phones. A feature that's merely switched off (Gamepad's controllers switch, Remote's permission) keeps its page shown, with its explanation (`denied`, `needsPermission`) | Recommended (confirm): shown with the explanation, because hiding it would make the feature impossible to find from the phone. |
| Tab bar | Pages that are shown, ordered by their `Order`. Up to three as tabs, the rest under a "More" button. No bar when only one page is shown | Fits a phone held upright. Pages that are off don't take room. |
| Last page and deep links | `?page=<id>`, then the saved id, then the first page shown. Ids are lowercase (`deck`, `remote`, `gamepad`, `prompter`) and compared ignoring case, so today's saved `Deck`/`Remote`/`Gamepad` still work. A page may read more of the query (`?page=prompter&mode=slides`) | The QR from the notch can open a page directly. A reload keeps where you were. |
| Page script | JS isolation: each page's `.js` is an ES module in its library's `wwwroot`, imported on first show through `IJSObjectReference`. No script tags | It meets the CSP (`script-src 'self'`), `index.html` stops naming pages, and a page's script only loads when it's first shown. |
| Page styles | CSS isolation in each library. `Notcho.Deck.Web.styles.css` already bundles the libraries' styles | No edits to `index.html`. |
| Download size | No lazy loading at first. Measure each page's share once moved, and lazy-load (`BlazorWebAssemblyLazyLoad` + `LazyAssemblyLoader`) only a page that pulls in something large | Page assemblies are tens of KB. The runtime and Shiny.Blazor.Controls make up most of the download, and every page uses them. |
| Remote and Gamepad | Stay modules of the Deck chip | Recommended (confirm): their settings are `DeckSettings`' and they need the Deck's input permissions. Splitting later is moving a module. |
| Hide switches | Settings ▸ Deck ▸ Phone pages, one switch per module, in phase 1 | Recommended (confirm): it's small, and it exercises the "module hidden" path the tests need anyway. |
| The teleprompter draft | Keep the scroll-progress change (`ScriptHeight`, `Measured`, the reset on script, size or width change) and `TeleprompterWire.cs` minus its own auth (`Auth`, `Token`, `TeleprompterRoutes`). Rewrite `DeckServer.Teleprompter.cs` as `TeleprompterModule` in the Prompter chip, keeping its two-slot outbox and 66 ms coalescing. Drop `IDeckTeleprompter`, `DeckServerOptions.Teleprompter` and the `DeckServer.cs` edits | The draft's protocol and coalescing are right; only its plumbing is the pattern phase 1 removes. |

## The phone side

```csharp
// Notcho.Deck.Pages.Prompter
public static IServiceCollection AddPrompterPage(this IServiceCollection services)
{
    services.AddStronglyTypedLocalizations();      // this library's own, generated internal
    return services.AddDeckPage<PrompterPage>(p =>
    {
        p.Id = "prompter";                         // on the wire, in localStorage and in ?page=: never renamed
        p.Icon = "text";                           // a Shiny MotionIcons name
        p.Order = 40;
        p.Title = sp => sp.GetRequiredService<PrompterPageLocalized>().Tab;
        p.Modules = ["teleprompter", "presenter"]; // shown when any of these is (Keys: none, always shown)
        p.KeepAwake = true;
    });
}
```

- **`DeckSession`** (in the SDK) takes over what `App.razor` does today: pairing, `RunAsync`'s fetch-and-listen loop
  with backoff, waking up when the page becomes visible, and going back to pairing when the phone is revoked. It also
  holds the page list from `GET /api/pages` and the `pages` event. `App.razor` keeps the pairing screen, the bar and a
  `DynamicComponent` for the current page.
- **Pages get a `DeckPageContext`** as a cascading value: connected or not, the computer's name, the device id, which
  of its modules are shown, the SSE events for that page, and an authorised `HttpClient` for `IDeckFiles`. Keys uses
  this for `state`, `dial` and `layout`. A page that wants something in the bar (Keys' folder back button and folder
  name) puts it there with `SectionContent` into the bar's `SectionOutlet`.
- **`deck-socket.js`** (SDK, ES module) is the one socket client. It builds the URL, sends the token frame, handles
  "refused but kept open", reconnects, reads close code 4404 as "gone", and closes when the page is hidden or disposed.
  It replaces the copies in `remote.js` and `gamepad.js`. Pages build their frames on top of it. A page with two
  modules opens two sockets.
- **A page that disappears while it's showing** (its chip was turned off, or the user hid it) falls back to the first
  page with a toast. The saved id is kept, so the page opens again once it's back.
- **Trimming**: `AddDeckPage<[DynamicallyAccessedMembers(All)] T>` keeps the component, as `DynamicComponent`
  requires. Every page library sets `IsTrimmable`. No WASM AOT, for the reasons the csproj already gives.
- **Strings**: each library has its own resx (en/es/fr), with `GenerateLocalizersInternal` and
  `EmbeddedResourceUseDependentUponConvention=false` in the shared props. The phone app sets the culture before
  `RunAsync`, so the satellite assemblies load for every library.

## The server side

```csharp
// Notcho.Deck.Modules
public interface IDeckPageModule
{
    string Id { get; }                              // the module id: also the route /api/p/{id}
    bool IsShown { get; }                           // whether the system can do it at all; the user's hide switch is the Deck's
    event EventHandler? Changed;                    // IsShown changed; any thread
    DeckSocketOptions Socket { get; }               // max frame, keep-alive, deflate
    Task RunAsync(IDeckPeer peer, CancellationToken closed);   // one authenticated phone, from accept to close
}

public interface IDeckPeer
{
    string DeviceId { get; }
    string DeviceName { get; }
    ValueTask SendAsync<T>(T frame, JsonTypeInfo<T> type);   // through the server's bounded outbox; drops oldest
    IAsyncEnumerable<T> ReceiveAsync<T>(JsonTypeInfo<T> type);   // frames that don't parse are skipped
}

public interface IDeckFiles                         // optional, on a module
{
    ValueTask<DeckFile?> GetAsync(string deviceId, string name, CancellationToken ct);   // null: 404
}

public interface IDeckUploads                       // optional, on a module
{
    long MaxUploadBytes { get; }
    string UploadFolder { get; }                    // the module's own folder under Notcho's app data; partials in its .partial
    bool AcceptsUploads(string deviceId);           // checked when an upload is created; false: 403
    Task UploadedAsync(DeckUpload upload, CancellationToken ct);   // device id, tus id, phone's name, path; the module owns it now
}
```

- **`DeckServer` owns everything around the module.** On `/api/p/{id}` it checks the upgrade, the Origin and the token
  frame (today's `ReadInputAuthAsync`, now in one place), applies the module's frame limit, and creates the outbox and
  the pump. Only then does it call `RunAsync`. It keeps one table of peers by device. `Revoke` cancels a device's
  peers in every module, `StopAsync` cancels them all, and a module that becomes hidden has its peers closed (close
  code 4404). However a socket ends, `closed` fires, and the module lets go (Gamepad unplugs, Remote releases keys) in
  a `finally`, as today. A module that coalesces (the teleprompter's place) keeps its own latest-value slots and
  sends from them, so a slow phone skips to now.
- **`IDeckFiles`**: `GET /api/p/{id}/f/{name}` checks the Bearer token like `/api/deck`, refuses names with `/` or
  `..`, caps the size, and sends `Cache-Control: private, max-age=300`.
- **`IDeckUploads`** (built, `DeckServer.Uploads.cs`): the tus endpoint checks the Bearer token on every request
  (create, `PATCH`, `HEAD`, `DELETE`), refuses an `Upload-Length` over the module's limit and stops reading at it, keeps
  one upload's partial file tied to the device that made it (another phone's asks are answered 404), deletes partials an
  hour after their last byte, and deletes a device's on revoke. A hidden module's endpoint answers 404. The phone SDK's
  `deck-upload.js` is a small tus client (create, `PATCH` in 4 MB chunks, `HEAD` to resume after a wake), and
  `deck-files.js` fetches a module's files with the token as object URLs, cached for the session.
- **HTTPS** belongs to the server alone. Modules get the redirect from plain HTTP, the certificate and the CSP without
  knowing they exist.
- **`GET /api/pages`** and the SSE event `pages` give `[{ id, shown }]` for every module, plus `deck`, which is always
  shown. Each module is shown when its chip is running, it says `IsShown`, and it isn't in the Deck's new
  `HiddenPhonePages` set (by module id, like `HiddenTabs`).
- **Input and Gamepad become modules in the Deck chip.** `InputModule` (id `remote`) and `GamepadModule` take the
  code that is in `DeckServer.cs` (`ApplyInput`, `ReleaseInput`, `UpdateInputAccess`, `InputConnection`) and
  `DeckServer.Gamepad.cs`, and run over `IDeckInput` and `IDeckGamepads`. Those interfaces move into the chip as
  internal seams so the modules can be tested with fakes. `DeckServerOptions.Input` and `.Gamepads` go away.
  `DeckRemote` still exposes `Input` and `Gamepads` for the notch (who's driving, who's which player) by asking its
  own modules.
- **Keys stay part of the server** for now: pairing, devices, `/api/deck`, press, dial, images and the SSE stream are
  what every page relies on.
- **UniversalHubs (built, phase 4).** A second module kind, `IDeckHubModule`, names its hub with `DeckHub.For<THub>()`
  (and what the hub needs from DI, the module itself). The server builds a hub host of its own when it starts with hub
  modules (`AddUniversalServer` with `Http(o => o.ExternalServer = true)`: no server, route or mDNS of the transport's),
  and on `/api/p/{id}` checks the upgrade and the Origin, then hands it to `HttpHostTransport.AcceptAsync`. The token
  comes in the hub handshake's properties (`DeckHubs.Token`), since a browser can't set headers on a WebSocket; the
  server's `ValidateClient` refuses an unknown token (`deck:unpaired`) or a hidden page (`deck:gone`) before the hub
  runs, and its `GetUserId` makes the device the connection's user, so a hub never trusts the phone for who it is.
  `Revoke` disconnects that device's connections (`Disconnect(c => c.UserId == id)`, held ones too), hidden disconnects
  every connection of the module with `deck:gone`, and stop stops the hub host. A phone revoked or hidden between its
  handshake and being counted is closed when the hub reports it connected. `IDeckFiles` and `IDeckUploads` stay HTTP.
  On the phone, `DeckHubLink<T>` in the SDK connects by address with the token, joins, resumes a short drop, retries a
  long one (and at once on wake), and stops on `deck:unpaired` (for good) or `deck:gone` (until the phone wakes).

## Which project owns what

```
Notcho.Deck.Contracts      <- Modules, Server, Web.Sdk, page libraries, Sdk
Notcho.Deck.Modules        <- Notcho.Sdk (ChipBuilder.DeckPage), Notcho.Deck.Server
Notcho.Deck.Server         <- Notcho.Chips.Deck (builds it), Share (addresses, as today)
Notcho.Chips.Prompter      -> Notcho.Sdk only: TeleprompterModule
Notcho.Chips.Presentation  -> Notcho.Sdk only: PresenterModule
Notcho.Deck.Web.Sdk        <- every page library
Notcho.Deck.Pages.*        <- Notcho.Deck.Web (its composition root)
Notcho.Deck.Web            -- published and embedded by Notcho.Deck.Server, as today
```

- `DeckWebInputs` must cover the SDK and `src/DeckPages/**`, or a page change won't rebuild the zip. Glob the folders,
  not each project.
- No chip references a page library, and no page library references a chip. They share only the contract file and the
  module id.

## Tests

- **Server, with a fake module**: `FakeModule` in `Notcho.Deck.Tests`. Checks: the token frame is required, the Origin
  is checked, a frame over the limit closes the socket, revoke closes the device's peers in every module, stop closes
  all of them, hiding a module closes its peers with 4404, `/api/pages` and the `pages` event follow the module,
  `IDeckFiles` refuses a missing or wrong token and a bad name, and `IDeckUploads` refuses a missing token, another
  device's upload, an over-limit `Upload-Length` or body, and `AcceptsUploads` false, resumes after a dropped
  connection, writes only in its folder, and expires partials (`FakeTimeProvider`).
- **Modules**: Input and Gamepad keep their scenarios; Teleprompter and Presenter get theirs. They run against an
  in-memory `IDeckPeer` for protocol checks (and `FakeTimeProvider` for coalescing), and through the real server for
  one connect-and-revoke path each. `Notcho.Deck.Tests` references the Deck, Prompter and Presentation chips.
- **Strings**: the localization test covers each page library's resx in all three languages, as it does each chip's.
- **Phone**: a test that the registry orders pages and falls back correctly (`?page=`, saved id, hidden page, a page
  with two modules shown when either is), with no browser.
- **By hand, every phase**: the published (trimmed) phone app on an iPhone in Safari and an Android phone in Chrome,
  including an update while the page is open.

## Phases

### Phase 0: phone SDK and the three pages moved as they are

1. `Notcho.Deck.Web.Sdk` with `AddDeckPage`, `DeckSession` (taken out of `App.razor`), `DeckPageContext`, the bar
   with More, `?page=`, the saved page (old enum names still read), and `deck-socket.js`.
2. `Notcho.Deck.Pages.Keys`, `.Remote`, `.Gamepad`: the components, their resx and their JS (as ES modules) moved
   across. `index.html` loses the page script tags. `Program.cs` adds the three pages.
3. `DeckWebInputs` globbed over the new folders.
4. Server unchanged. Every page counts as shown until `/api/pages` exists (a missing endpoint means all shown).

Done when the phone app looks and behaves exactly as before, and adding a page means adding a library and a line.

### Phase 1: server modules

1. `Notcho.Deck.Modules`, `ChipBuilder.DeckPage<T>()`, `IChipHost.DeckPages`, `DeckServerOptions.Pages`.
2. `DeckServer`: the generic `/api/p/{id}` route, the peer table, revoke/stop/hidden closing, `IDeckFiles`,
   `/api/pages`, the `pages` event.
3. `InputModule` and `GamepadModule` in the Deck chip. The per-feature code and options removed from `DeckServer`.
   The pages' socket URL becomes `/api/p/remote` and `/api/p/gamepad`.
4. Settings ▸ Deck ▸ Phone pages (the hide switches).
5. Tests as above.

### Phase 2: the Prompter page, Script mode

1. The draft as decided above: the scroll-progress change kept, `TeleprompterModule` in the Prompter chip registered
   with `chip.DeckPage<TeleprompterModule>()`, adapting `TeleprompterService` directly.
2. `Notcho.Deck.Pages.Prompter` with Script mode only, on `TeleprompterWire.cs`.
3. The Prompter tab's "Open on phone" QR uses `?page=prompter`.

### Phase 3: Slides mode (built, roadmap steps 7 and 8)

1. `PresenterModule` (id `presenter`) in the Presentation chip, over `PresenterShowService` through the `IDeckPresenter`
   seam, with `IDeckFiles` for thumbnails and `IDeckUploads` for decks. Wire (`PresenterWire.cs`, `PresenterJson`) in
   [presenter notes](presenter-notes.md).
2. Slides mode in the Prompter page (`SlidesMode`, with `PresenterLink` holding the presenter socket whichever mode
   shows, so the page can turn to Slides when a show starts), and the mode switch (`ModeChooser`).
3. `IDeckUploads`, `deck-upload.js` and `deck-files.js`; the Decks sheet (recents, upload, close) and full screen and
   display from the phone.

### Phase 4: hubs (built, roadmap step 10)

`IDeckHubModule` (beside `IDeckSocketModule`), then `teleprompter` and `presenter` moved to hubs: `ITeleprompterHub` and
`IPresenterHub` in Contracts with their generated proxies, the modules' latest-value slots pushed through `IHubContext`,
Script and Slides modes on the generated clients through `DeckHubLink<T>`, and the prompter socket script gone (the page
scripts keep the scrolling, the wake lock, pictures and uploads). Built against a local `shinyorg/hubs` checkout; it
ships with the UniversalHubs release that has `AcceptAsync`.

### Later

Keys as a module; Remote and Gamepad on hubs; lazy-loading a large page if the numbers say so.

## Risks

- **The draft merging first.** If the teleprompter draft lands as written, phase 1 has three features to unpick, not
  two. Don't merge `DeckServer.Teleprompter.cs`; land the scroll-progress change on its own if wanted sooner.
- **A stale zip.** If `DeckWebInputs` misses a project, the phone runs old pages against a new server. Glob the
  folders, and add a build check that every `ProjectReference` of `Notcho.Deck.Web` is under a globbed folder.
- **Trimming.** A component reached only through `DynamicComponent`, or a JSON context reached only through a
  module, could be trimmed away. The attributes above cover it. Run the published phone app once per phase.
- **Mobile Safari and ES modules.** Imports from a server with no fingerprints and `no-cache` should revalidate.
  Check on a real iPhone after an update, since Safari has been the one to hold stale files.
- **Auth in one place is a single point of failure.** That is the goal, but a bug there opens every page. The fake
  module tests have to cover it fully before Input and Gamepad move.
- **UniversalHubs in the browser.** Settled: the HTTP client runs in Blazor WebAssembly by address, trimmed with no
  warnings, proven in headless Edge against the real Deck server. What's left is publishing that release before Notcho's.

## Decisions for the user

Each is built into the plan as written; confirm or change.

1. **Remote and Gamepad**: stay in the Deck chip. Recommended (confirm): their settings and permissions are the
   Deck's; splitting later is moving a module.
2. **A page whose feature is switched off**: shown with its explanation. Recommended (confirm): hidden would make it
   impossible to find from the phone.
3. **Hide switches per page**: in phase 1. Recommended (confirm): small, and tests the hidden path anyway.
4. **Who owns the Prompter page's modules**: Prompter chip `teleprompter`, Presentation chip `presenter`, one page
   library. Recommended (confirm): each module sits with its data, and no chip references another.
