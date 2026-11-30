using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Tests.Catalog;

public sealed class UserTagTests : IDisposable
{
    private static readonly DateTimeOffset s_scannedAt = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly TemporaryFolder _folder = new();
    private readonly CatalogDatabase _catalog;
    private readonly long _soldiers;
    private readonly long _devil;
    private readonly long _cutthroats;

    public UserTagTests()
    {
        _catalog = new CatalogDatabase(_folder.Combine("catalog.db"));
        string[] titles = ["Pike goblins", "Brass Behemoth", "Cutthroats"];
        _catalog.SaveScan(_folder.Combine("library"), [.. titles.Select(title =>
        {
            var file = new LibraryFile($"cinder/{title}/body.stl", 1000, DateTime.UnixEpoch, FileKind.BinaryStl, 12, $"fp-{title}");
            return new Kit($"cinder/{title}", "cinder", title, IsLooseFile: false, new SourceInfo(), null, [new KitFile(file)]);
        })], s_scannedAt);
        IReadOnlyList<KitSummary> kits = _catalog.Search("");
        _soldiers = kits.Single(kit => kit.Title == "Pike goblins").Id;
        _devil = kits.Single(kit => kit.Title == "Brass Behemoth").Id;
        _cutthroats = kits.Single(kit => kit.Title == "Cutthroats").Id;
    }

    public void Dispose()
    {
        _catalog.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public void Tags_AreListedWithHowManyKitsHaveThem()
    {
        _catalog.AddUserTag([_soldiers, _devil], "to paint");
        _catalog.AddUserTag([_devil], "printed");

        Assert.Equal([new UserTag("printed", 1, null), new UserTag("to paint", 2, null)], _catalog.GetUserTags());
    }

    [Fact]
    public void AddAndRemove_WorkOnSeveralKits_AndFeedTheSearch()
    {
        _catalog.AddUserTag([_soldiers, _devil, _cutthroats], "to paint");

        _catalog.RemoveUserTag([_devil], "to paint");

        Assert.Equal(["Cutthroats", "Pike goblins"], _catalog.Search("paint").Select(kit => kit.Title).Order());
    }

    [Fact]
    public void Rename_ChangesEveryKit_AndMergesIntoAnExistingTag()
    {
        _catalog.AddUserTag([_soldiers, _devil], "to paint");
        _catalog.AddUserTag([_devil, _cutthroats], "unpainted");

        _catalog.RenameUserTag("to paint", "unpainted");

        Assert.Equal([new UserTag("unpainted", 3, null)], _catalog.GetUserTags());
        Assert.Equal(3, _catalog.Search("unpainted").Count);
        Assert.Empty(_catalog.Search("paint"));
    }

    [Fact]
    public void Delete_TakesTheTagOffEveryKit()
    {
        _catalog.AddUserTag([_soldiers, _devil], "to paint");
        _catalog.SetUserTagTone("to paint", "Gold");

        _catalog.DeleteUserTag("to paint");

        Assert.Empty(_catalog.GetUserTags());
        Assert.Empty(_catalog.GetTags(_soldiers));
    }

    [Fact]
    public void Tone_IsKept_AndFollowsARename()
    {
        _catalog.AddUserTag([_soldiers], "to paint");

        _catalog.SetUserTagTone("to paint", "Gold");
        _catalog.RenameUserTag("to paint", "next up");

        Assert.Equal([new UserTag("next up", 1, "Gold")], _catalog.GetUserTags());
    }
}
