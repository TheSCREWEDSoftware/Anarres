namespace Anarres.Core.Localization;

// Items joined the way the language lists them: "a, b" or "a、b"
public static class Words
{
    public static string List(IEnumerable<string> items)
    {
        return string.Join(Tr.T("COMMON.SEPARATOR"), items);
    }

    public static string List(params string[] items)
    {
        return List((IEnumerable<string>)items);
    }
}
