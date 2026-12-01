namespace PhotoIt.Data;

public enum PageTransition
{
    None,
    Curtain,
    Circular,
    InOut,
    MultiDirectional,
    Sliding,
    BasicPage
}

public static class PageTransitions
{
    public static string Label(PageTransition transition) => transition switch
    {
        PageTransition.InOut => "In / out",
        PageTransition.MultiDirectional => "Multi-directional",
        PageTransition.BasicPage => "Basic page",
        _ => transition.ToString()
    };

    // View indices 0 and 1 are the cover and story; the guestbook follows the last page.
    public static PageTransition ForNavigation(PageTransition albumDefault, IReadOnlyList<LayoutPage> pages, int from, int to)
    {
        if (from == to)
            return PageTransition.None;
        var edgeStart = Math.Min(from, to);
        var pageIndex = edgeStart - 2;
        var transition = pageIndex >= 0 && pageIndex < pages.Count
            ? pages[pageIndex].Transition ?? albumDefault
            : albumDefault;
        return Enum.IsDefined(transition) ? transition : PageTransition.None;
    }
}
