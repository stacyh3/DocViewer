using DocViewer.Domain;

namespace DocViewer.Tests.Domain;

public class DocumentItemTests
{
    [Fact]
    public void Constructor_SetsAllProperties()
    {
        var item = new DocumentItem("abc123", "Intro", "Col/intro.pdf", 1024);

        Assert.Equal("abc123", item.Id);
        Assert.Equal("Intro", item.Name);
        Assert.Equal("Col/intro.pdf", item.BlobPath);
        Assert.Equal(1024L, item.SizeBytes);
    }

    [Fact]
    public void ValueEquality_EqualWhenAllPropertiesMatch()
    {
        var a = new DocumentItem("id1", "Name", "path.pdf", 512);
        var b = new DocumentItem("id1", "Name", "path.pdf", 512);

        Assert.Equal(a, b);
    }

    [Fact]
    public void ValueEquality_NotEqualWhenIdDiffers()
    {
        var a = new DocumentItem("id1", "Name", "path.pdf", 512);
        var b = new DocumentItem("id2", "Name", "path.pdf", 512);

        Assert.NotEqual(a, b);
    }

    [Fact]
    public void ValueEquality_NotEqualWhenNameDiffers()
    {
        var a = new DocumentItem("id1", "Alpha", "path.pdf", 512);
        var b = new DocumentItem("id1", "Beta", "path.pdf", 512);

        Assert.NotEqual(a, b);
    }

    [Fact]
    public void ValueEquality_NotEqualWhenSizeBytesDiffers()
    {
        var a = new DocumentItem("id1", "Name", "path.pdf", 100);
        var b = new DocumentItem("id1", "Name", "path.pdf", 200);

        Assert.NotEqual(a, b);
    }

    [Fact]
    public void ToString_ContainsName()
    {
        var item = new DocumentItem("id1", "MyDoc", "col/MyDoc.pdf", 0);

        Assert.Contains("MyDoc", item.ToString());
    }
}

public class SubchapterTests
{
    [Fact]
    public void Constructor_SetsNameAndDocuments()
    {
        var doc = new DocumentItem("id1", "Doc", "Col/Ch/Sub/doc.pdf", 0);
        var sub = new Subchapter("PPE", [doc]);

        Assert.Equal("PPE", sub.Name);
        Assert.Single(sub.Documents);
        Assert.Same(doc, sub.Documents[0]);
    }

    [Fact]
    public void Documents_CanBeEmpty()
    {
        var sub = new Subchapter("Empty Sub", []);

        Assert.Empty(sub.Documents);
    }

    [Fact]
    public void ValueEquality_EqualWhenSameContent()
    {
        // Records compare reference-typed members (IReadOnlyList) by reference,
        // not element-wise, so both records must share the same Documents instance.
        var doc = new DocumentItem("id1", "Doc", "path.pdf", 0);
        IReadOnlyList<DocumentItem> docs = [doc];
        var a = new Subchapter("PPE", docs);
        var b = new Subchapter("PPE", docs);

        Assert.Equal(a, b);
    }

    [Fact]
    public void ValueEquality_NotEqualWhenNameDiffers()
    {
        var a = new Subchapter("PPE", []);
        var b = new Subchapter("Lockout-Tagout", []);

        Assert.NotEqual(a, b);
    }
}

public class ChapterTests
{
    [Fact]
    public void Constructor_WithDirectDocsAndNoSubchapters()
    {
        var doc = new DocumentItem("id1", "Doc", "Col/Ch/doc.pdf", 0);
        var chapter = new Chapter("Safety", [], [doc]);

        Assert.Equal("Safety", chapter.Name);
        Assert.Empty(chapter.Subchapters);
        Assert.Single(chapter.Documents);
    }

    [Fact]
    public void Constructor_WithSubchaptersAndNoDocs()
    {
        var doc = new DocumentItem("id1", "Doc", "Col/Ch/Sub/doc.pdf", 0);
        var sub = new Subchapter("PPE", [doc]);
        var chapter = new Chapter("Safety", [sub], []);

        Assert.Single(chapter.Subchapters);
        Assert.Empty(chapter.Documents);
        Assert.Equal("PPE", chapter.Subchapters[0].Name);
    }

    [Fact]
    public void Constructor_WithBothSubchaptersAndDirectDocs()
    {
        var directDoc = new DocumentItem("id1", "Direct", "Col/Ch/direct.pdf", 0);
        var subDoc = new DocumentItem("id2", "SubDoc", "Col/Ch/Sub/sub.pdf", 0);
        var sub = new Subchapter("Sub1", [subDoc]);
        var chapter = new Chapter("Ch", [sub], [directDoc]);

        Assert.Single(chapter.Subchapters);
        Assert.Single(chapter.Documents);
    }

    [Fact]
    public void Subchapters_CanBeEmpty()
    {
        var chapter = new Chapter("Ch", [], []);

        Assert.Empty(chapter.Subchapters);
        Assert.Empty(chapter.Documents);
    }

    [Fact]
    public void ValueEquality_EqualWhenSameContent()
    {
        var a = new Chapter("Safety", [], []);
        var b = new Chapter("Safety", [], []);

        Assert.Equal(a, b);
    }
}

public class CollectionTests
{
    [Fact]
    public void WithDirectDocsOnly_ZeroChapters()
    {
        // Shape: 2-segment blob paths — documents sit directly under the collection
        var doc = new DocumentItem("id1", "Emergency Contacts", "Quick References/emergency-contacts.pdf", 100);
        var collection = new Collection("Quick References", [], [doc]);

        Assert.Equal("Quick References", collection.Name);
        Assert.Empty(collection.Chapters);
        Assert.Single(collection.Documents);
    }

    [Fact]
    public void WithChaptersOnly_ZeroDirectDocs()
    {
        // Shape: 3-segment blob paths — documents under chapters, no subchapters
        var doc = new DocumentItem("id1", "Waterfowl", "Field Guides/Birds/waterfowl.pdf", 200);
        var chapter = new Chapter("Birds", [], [doc]);
        var collection = new Collection("Field Guides", [chapter], []);

        Assert.Single(collection.Chapters);
        Assert.Empty(collection.Documents);
        Assert.Empty(collection.Chapters[0].Subchapters);
    }

    [Fact]
    public void FullThreeLevelHierarchy()
    {
        // Shape: 4-segment blob paths — full collection → chapter → subchapter → document
        var doc = new DocumentItem("id1", "PPE Selection Guide", "Eng/Safety/PPE/ppe.pdf", 1000);
        var sub = new Subchapter("PPE", [doc]);
        var chapter = new Chapter("Safety", [sub], []);
        var collection = new Collection("Engineering Handbook", [chapter], []);

        Assert.Equal("Engineering Handbook", collection.Name);
        Assert.Single(collection.Chapters);
        Assert.Equal("Safety", collection.Chapters[0].Name);
        Assert.Single(collection.Chapters[0].Subchapters);
        Assert.Equal("PPE", collection.Chapters[0].Subchapters[0].Name);
        Assert.Single(collection.Chapters[0].Subchapters[0].Documents);
        Assert.Equal("PPE Selection Guide", collection.Chapters[0].Subchapters[0].Documents[0].Name);
    }

    [Fact]
    public void MixedShape_ChapterDocsAndDirectDocs()
    {
        // Shape: Legal & Compliance — has direct docs AND a chapter with docs, no subchapters
        var directDoc = new DocumentItem("id1", "GDPR Overview", "Legal & Compliance/gdpr-overview.pdf", 500);
        var chapterDoc = new DocumentItem("id2", "Data Retention Policy", "Legal & Compliance/Privacy/data-retention-policy.pdf", 600);
        var chapter = new Chapter("Privacy", [], [chapterDoc]);
        var collection = new Collection("Legal & Compliance", [chapter], [directDoc]);

        Assert.Single(collection.Documents);
        Assert.Single(collection.Chapters);
        Assert.Single(collection.Chapters[0].Documents);
        Assert.Empty(collection.Chapters[0].Subchapters);
    }

    [Fact]
    public void ValueEquality_EqualWhenSameContent()
    {
        var a = new Collection("Col", [], []);
        var b = new Collection("Col", [], []);

        Assert.Equal(a, b);
    }

    [Fact]
    public void ValueEquality_NotEqualWhenNameDiffers()
    {
        var a = new Collection("Alpha", [], []);
        var b = new Collection("Beta", [], []);

        Assert.NotEqual(a, b);
    }

    [Fact]
    public void EmptyCollection_IsValid()
    {
        // A collection with no chapters and no direct documents is representable
        var collection = new Collection("Empty", [], []);

        Assert.Equal("Empty", collection.Name);
        Assert.Empty(collection.Chapters);
        Assert.Empty(collection.Documents);
    }
}
