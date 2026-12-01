using Content.Client._WG.CharacterStudio;
using Content.Shared._WG.BodyRig;
using NUnit.Framework;

namespace Content.Tests._WG.CharacterStudio;

/// <summary>What the studio's undo steps keep.</summary>
[TestFixture]
[TestOf(typeof(StudioDocument))]
public sealed class StudioDocumentTest
{
    /// <summary>Renaming a body is no step, so undoing an edit of it keeps the name; another body's steps keep theirs.</summary>
    [Test]
    public void UndoKeepsTheName()
    {
        var doc = new StudioDocument();
        doc.NewBody(new BodyRigData(), "First");
        doc.NewBody(new BodyRigData(), "Second");
        doc.EditBody(body => body.FrameX++);
        doc.BodyName = "Renamed";

        doc.Undo();
        Assert.That(doc.BodyName, Is.EqualTo("Renamed"));
        doc.Undo();
        Assert.That(doc.BodyName, Is.EqualTo("First"));
        doc.Redo();
        doc.Redo();
        Assert.That(doc.BodyName, Is.EqualTo("Renamed"));
    }
}
