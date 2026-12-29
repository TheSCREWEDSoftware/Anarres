using Anarres.Core.Spells;

namespace Anarres.Core.Tests;

public static class LogBookTests
{
    public static void GoesBackAndForwardLikeABrowser()
    {
        SpellLogBook book = new SpellLogBook();
        foreach (uint id in new uint[] { 1, 2, 3 })
            book.Visit(id);
        Assert.Equal(2u, book.Back(_ => true), "back to 2");
        Assert.Equal(1u, book.Back(_ => true), "back to 1");
        Assert.True(!book.CanGoBack && book.CanGoForward, "nothing before 1, 2 and 3 ahead");
        Assert.Equal(2u, book.Forward(_ => true), "forward to 2");
        book.Visit(7);
        Assert.True(!book.CanGoForward, "opening another spell drops the way forward");
        Assert.Equal(2u, book.Back(_ => true), "back from 7 to 2");
        Assert.Equal("2,7,1,3", string.Join(",", book.Recent), "recent, newest first, each once");
    }

    public static void PassesOverDeletedSpellsAndKeepsPins()
    {
        SpellLogBook book = new SpellLogBook(new uint[] { 5, 5, 4 }, new uint[] { 9 });
        Assert.Equal("5,4", string.Join(",", book.Recent), "a saved list loses repeats");
        foreach (uint id in new uint[] { 1, 2, 3 })
            book.Visit(id);
        Assert.Equal(1u, book.Back(id => id != 2), "a deleted spell is passed over");
        Assert.True(book.TogglePin(1) && book.IsPinned(1), "pinned");
        Assert.True(!book.TogglePin(9) && !book.IsPinned(9), "unpinned");
        book.ClearRecent();
        Assert.True(book.Recent.Count == 0 && book.Pinned.Single() == 1, "clearing the recent list keeps pins");
        for (uint id = 100; id < 100 + SpellLogBook.MAX_RECENT + 5; ++id)
            book.Visit(id);
        Assert.Equal(SpellLogBook.MAX_RECENT, book.Recent.Count, "the recent list is capped");
    }
}
