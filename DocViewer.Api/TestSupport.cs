// Grants DocViewer.Tests access to internal types (BlobDocumentCatalog)
// so integration tests can instantiate it directly against a real Azurite container.
// Decision recorded in .squad/decisions/inbox/apoc-tests.md.
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("DocViewer.Tests")]
