using System.Text;
using Anarres.Core.Mpq;

namespace Anarres.Core.Tests;

public static class MpqTests
{
    public static void WritesAndReadsBack()
    {
        using TempFolder temp = new TempFolder();
        byte[] big = new byte[50000];
        new Random(7).NextBytes(big.AsSpan(0, 1000));
        byte[] text = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("Spell.dbc ", 2000)));
        string path = temp.File("patch-A.MPQ");
        MpqWriter.Write(path, new List<(string, byte[])>
        {
            ("DBFilesClient\\Spell.dbc", big),
            ("DBFilesClient/SpellIcon.dbc", text),
            ("Empty.txt", Array.Empty<byte>())
        });

        using MpqArchive archive = MpqArchive.Open(path);
        Assert.True(archive.Read("dbfilesclient\\spell.dbc").AsSpan().SequenceEqual(big), "names ignore case");
        Assert.True(archive.Read("DBFilesClient\\SpellIcon.dbc").AsSpan().SequenceEqual(text), "slashes become \\");
        Assert.Equal(0, archive.Read("Empty.txt").Length, "empty file");
        Assert.True(!archive.Contains("DBFilesClient\\Item.dbc"), "missing file");
        List<string> list = archive.ListFiles();
        Assert.True(list.Contains("DBFilesClient\\Spell.dbc") && list.Count == 3, "listfile");
        Assert.True(new FileInfo(path).Length < big.Length + text.Length, "files are compressed");
    }

    // The example from the format's description: 8 bytes that explode to "AIAIAIAIAIAIA"
    public static void ExplodesPkwareData()
    {
        byte[] packed = { 0x00, 0x04, 0x82, 0x24, 0x25, 0x8F, 0x80, 0x7F };
        Assert.Equal("AIAIAIAIAIAIA", Encoding.ASCII.GetString(PkwareExplode.Decompress(packed, 13)), "explode");
    }

    public static void OrdersClientArchives()
    {
        int common = ClientArchives.Priority("common", null);
        int lichKing = ClientArchives.Priority("lichking", null);
        int locale = ClientArchives.Priority("locale-enUS", "enUS");
        int patch = ClientArchives.Priority("patch", null);
        int patch3 = ClientArchives.Priority("patch-3", null);
        int patchA = ClientArchives.Priority("patch-A", null);
        int localePatch = ClientArchives.Priority("patch-enUS-3", "enUS");
        Assert.True(common < lichKing && lichKing < locale && locale < patch && patch < patch3 &&
                    patch3 < patchA && patchA < localePatch, "load order");
        Assert.Equal(-1, ClientArchives.Priority("backup", null), "other archives are not read");
    }

    // English clients read the locale folder first and Data last; other languages the other way round
    public static void OrdersByClientLanguage()
    {
        Assert.True(ClientArchives.LoadOrder("patch-enUS-3", "enUS", "enUS") <
                    ClientArchives.LoadOrder("common", null, "enUS"), "English: locale patches before Data");
        Assert.True(ClientArchives.LoadOrder("patch-3", null, "enGB") >
                    ClientArchives.LoadOrder("patch-enGB-Z", "enGB", "enGB"), "English: Data's patches win");
        Assert.True(ClientArchives.LoadOrder("patch-ruRU-2", "ruRU", "ruRU") >
                    ClientArchives.LoadOrder("patch-Z", null, "ruRU"), "Russian: the locale folder wins");
    }

    public static void ReadsNewestCopyFromClientFolder()
    {
        using TempFolder temp = new TempFolder();
        string data = temp.Path;
        Directory.CreateDirectory(Path.Combine(data, "enUS"));
        MpqWriter.Write(Path.Combine(data, "enUS", "locale-enUS.MPQ"), new List<(string, byte[])>
        {
            ("DBFilesClient\\Spell.dbc", Encoding.ASCII.GetBytes("old")),
            ("DBFilesClient\\Item.dbc", Encoding.ASCII.GetBytes("item"))
        });
        MpqWriter.Write(Path.Combine(data, "patch-A.MPQ"), new List<(string, byte[])>
        {
            ("DBFilesClient\\Spell.dbc", Encoding.ASCII.GetBytes("new"))
        });

        using ClientArchives archives = ClientArchives.Open(data, "enUS");
        Assert.Equal("new", Encoding.ASCII.GetString(archives.TryRead("DBFilesClient\\Spell.dbc")!), "patch wins");
        Assert.Equal("item", Encoding.ASCII.GetString(archives.TryRead("DBFilesClient\\Item.dbc")!), "locale file");
        Assert.Equal(2, archives.ListDbcFiles().Count, "DBC files");
    }

    public static void ChecksPatchNames()
    {
        Assert.Equal(null, PatchCheck.NameProblem("patch-Z.MPQ", "enUS", inLocaleFolder: false), "a letter");
        Assert.Equal(null, PatchCheck.NameProblem("patch-4.mpq", "enUS", inLocaleFolder: false), "a digit");
        Assert.Equal(null, PatchCheck.NameProblem("patch-enUS-B.MPQ", "enUS", inLocaleFolder: true), "locale patch");
        Assert.True(PatchCheck.NameProblem("patch-custom.MPQ", "enUS", false) != null, "more than one character");
        Assert.True(PatchCheck.NameProblem("patch-B.MPQ", "enUS", true) != null, "locale folder needs its locale");
        Assert.True(PatchCheck.NameProblem("patch-Z.zip", "enUS", false) != null, "not an MPQ");
        Assert.True(PatchCheck.NameProblem("common.MPQ", "enUS", false) != null, "one of the client's own");
        Assert.True(PatchCheck.NameProblem("a/b.MPQ", "enUS", false) != null, "not a file name");
        Assert.True(PatchCheck.NameProblem(" ", "enUS", false) != null, "empty");
    }

    public static void FindsPatchesThatHideOurs()
    {
        using TempFolder temp = new TempFolder();
        string data = temp.Path;
        Directory.CreateDirectory(Path.Combine(data, "enUS"));
        byte[] bytes = Encoding.ASCII.GetBytes("x");
        MpqWriter.Write(Path.Combine(data, "patch-3.MPQ"), new List<(string, byte[])>
        {
            ("DBFilesClient\\Spell.dbc", bytes)
        });
        MpqWriter.Write(Path.Combine(data, "patch-Z.MPQ"), new List<(string, byte[])>
        {
            ("DBFilesClient\\Spell.dbc", bytes),
            ("DBFilesClient\\Item.dbc", bytes)
        });
        MpqWriter.Write(Path.Combine(data, "enUS", "patch-enUS-2.MPQ"), new List<(string, byte[])>
        {
            ("DBFilesClient\\SpellRange.dbc", bytes)
        });
        MpqWriter.Write(Path.Combine(data, "patch-A.MPQ"), new List<(string, byte[])>
        {
            ("DBFilesClient\\Spell.dbc", bytes),
            ("Interface\\Icons\\Custom.blp", bytes)
        });
        string[] files = { "Spell.dbc", "SpellRange.dbc" };

        List<LaterCopy> later = PatchCheck.LaterCopies(data, "enUS", Path.Combine(data, "patch-A.MPQ"), files);
        Assert.Equal(1, later.Count, "only patch-Z loads later on an English client; the locale folder first");
        Assert.Equal("patch-Z.MPQ", Path.GetFileName(later[0].Archive), "the later Data patch");
        Assert.Equal("Spell.dbc", string.Join(",", later[0].Files), "only the files we write");

        List<LaterCopy> inLocale = PatchCheck.LaterCopies(data, "enUS", Path.Combine(data, "enUS",
                                                                                     "patch-enUS-Z.MPQ"), files);
        Assert.Equal(3, inLocale.Count, "on an English client every Data patch comes after the locale folder");
        Assert.True(PatchCheck.SuggestName(data, "enUS", files) == null,
                    "patch-Z holds other files and hides every earlier name, so nothing is free");
        File.Delete(Path.Combine(data, "patch-Z.MPQ"));
        Assert.Equal("patch-Z.MPQ", PatchCheck.SuggestName(data, "enUS", files)?.Name,
                     "an English client gets the latest free name in Data");

        List<string> lost = PatchCheck.LostFiles(Path.Combine(data, "patch-A.MPQ"), files);
        Assert.Equal("Interface\\Icons\\Custom.blp", string.Join(",", lost), "an icon the export won't put back");
    }
}
