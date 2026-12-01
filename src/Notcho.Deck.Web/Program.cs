using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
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
builder.Services.AddShinyDialogs();
builder.Services.AddShinyToast();
builder.Services.AddShinySplashScreen();

await builder.Build().RunAsync();
