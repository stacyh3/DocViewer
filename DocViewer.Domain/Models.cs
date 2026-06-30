namespace DocViewer.Domain;

/// <summary>A leaf document stored in Azure Blob Storage.</summary>
public record DocumentItem(
    string Id,          // base64url of BlobPath — safe for use as a URL segment
    string Name,        // display name (filename without extension)
    [property: System.Text.Json.Serialization.JsonIgnore]
    string BlobPath,    // container-relative path, e.g. "Engineering/Safety/Ch1/intro.pdf"
    long SizeBytes);

/// <summary>Optional third level: a subchapter within a chapter.</summary>
public record Subchapter(
    string Name,
    IReadOnlyList<DocumentItem> Documents);

/// <summary>Optional second level: a chapter within a collection.</summary>
public record Chapter(
    string Name,
    IReadOnlyList<Subchapter> Subchapters,
    IReadOnlyList<DocumentItem> Documents);   // docs living directly under the chapter

/// <summary>Top-level grouping. May hold chapters, direct documents, or both.</summary>
public record Collection(
    string Name,
    IReadOnlyList<Chapter> Chapters,
    IReadOnlyList<DocumentItem> Documents);   // docs living directly under the collection
