using System.Globalization;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.JSInterop;
using Notcho.Deck.Pages.Draw;
using Notcho.Deck.Pages.Gamepad;
using Notcho.Deck.Pages.Keys;
using Notcho.Deck.Pages.Lights;
using Notcho.Deck.Pages.Microphone;
using Notcho.Deck.Pages.Music;
using Notcho.Deck.Pages.Prompter;
using Notcho.Deck.Pages.Remote;
using Notcho.Deck.Pages.Scan;
using Notcho.Deck.Pages.Sound;
using Notcho.Deck.Pages.Uptime;
using Notcho.Deck.Web;
using Shiny.Blazor.Controls.Dialogs;
using Shiny.Blazor.Controls.Splash;
using Shiny.Blazor.Controls.Toast;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");

// Served by Notcho itself, so the API is wherever the page came from.
builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
// English, French and Spanish: each Foo.resx beside a component or class becomes a FooLocalized, registered here
// (the SDK and each page register their own).
builder.Services.AddLocalization();
builder.Services.AddStronglyTypedLocalizations();
builder.Services.AddDeckSession();
// The pages, in no particular order (each says where it goes in the bar). A new page is a library under src/DeckPages
// and a line here. Retired ids stay retired: "jog" was the Jog page, now the Deck's jog dials, and isn't reused.
builder.Services.AddKeysPage();
builder.Services.AddMusicPage();
builder.Services.AddSoundPage();
builder.Services.AddLightsPage();
builder.Services.AddScanPage();
builder.Services.AddUptimePage();
builder.Services.AddRemotePage();
builder.Services.AddMicrophonePage();
builder.Services.AddDrawPage();
builder.Services.AddGamepadPage();
builder.Services.AddPrompterPage();
builder.Services.AddShinyDialogs();
builder.Services.AddShinyToast();
builder.Services.AddShinySplashScreen();

var host = builder.Build();

// The browser's language: French or Spanish when it's one of those, else English. Set before RunAsync, which
// loads the satellite assemblies for the culture it finds then, before anything renders.
var js = host.Services.GetRequiredService<IJSRuntime>();
var browser = await js.InvokeAsync<string>("notchoDeck.language");
var language = browser.StartsWith("fr", StringComparison.OrdinalIgnoreCase) ? "fr"
    : browser.StartsWith("es", StringComparison.OrdinalIgnoreCase) ? "es"
    : "en";
var culture = CultureInfo.GetCultureInfo(language);
CultureInfo.DefaultThreadCurrentCulture = culture;
CultureInfo.DefaultThreadCurrentUICulture = culture;
await js.InvokeVoidAsync("notchoDeck.setLanguage", language);

await host.RunAsync();
