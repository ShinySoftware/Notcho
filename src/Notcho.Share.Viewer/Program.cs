using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Notcho.Share.Viewer;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");

// Served by the share itself, so everything it reads is wherever the page came from (with the session's cookie).
builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });

await builder.Build().RunAsync();
