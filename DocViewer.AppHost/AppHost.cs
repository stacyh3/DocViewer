var builder = DistributedApplication.CreateBuilder(args);

// Azurite blob emulator running in a Podman/Docker container.
// The well-known dev connection string is a public emulator credential — safe to commit.
var storage = builder.AddAzureStorage("storage")
    .RunAsEmulator();

var blobs = storage.AddBlobs("blobs");

// DocViewer.Api hosts the Blazor WASM static files AND the HTTP API.
// Adding the blob reference injects the connection string via service discovery.
// WithExternalHttpEndpoints() surfaces the UI as a clickable endpoint in the dashboard.
builder.AddProject<Projects.DocViewer_Api>("docviewer-api")
    .WithExternalHttpEndpoints()
    .WithReference(blobs)
    .WaitFor(blobs);

builder.Build().Run();
