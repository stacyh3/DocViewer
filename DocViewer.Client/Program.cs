using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using DocViewer.Client;
using DocViewer.Client.Services;
using MudBlazor.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// HttpClient points at the Api host so /api/* calls reach the backend.
builder.Services.AddScoped(sp => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });

// MudBlazor
builder.Services.AddMudServices();

// App-level state singletons
builder.Services.AddSingleton<OfflineStateService>();
builder.Services.AddSingleton<ViewerStateService>();
builder.Services.AddSingleton<OfflineJsInterop>();

// Typed API client (scoped — depends on HttpClient which is scoped)
builder.Services.AddScoped<DocumentApiClient>();

// Bulk offline sync (scoped — depends on the scoped DocumentApiClient)
builder.Services.AddScoped<SyncService>();

await builder.Build().RunAsync();
