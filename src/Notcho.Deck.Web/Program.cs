using System.Globalization;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.JSInterop;
using Notcho.Deck.Web;
using Notcho.Deck.Web.Services;
using Shiny.Blazor.Controls.Dialogs;
using Shiny.Blazor.Controls.Splash;
using Shiny.Blazor.Controls.Toast;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");

// Served by Notcho itself, so the API is wherever the page came from.
builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
builder.Services.AddScoped<DeckClient>();
// English, French and Spanish: each Foo.resx beside a component or class becomes a FooLocalized, registered here.
builder.Services.AddLocalization();
builder.Services.AddStronglyTypedLocalizations();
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
