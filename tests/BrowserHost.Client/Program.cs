using BlazorECharts.Runtime;
using BrowserHost.Client.Shared;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.Services.AddECharts().AddHarnessRegistrations();
await builder.Build().RunAsync();
