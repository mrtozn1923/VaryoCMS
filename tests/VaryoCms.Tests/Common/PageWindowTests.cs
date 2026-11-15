using VaryoCms.Application.Common;

namespace VaryoCms.Tests.Common;

public class PageWindowTests
{
    [Fact]
    public void Few_pages_are_all_listed()
    {
        Assert.Equal(new int?[] { 1, 2, 3, 4, 5 }, PageWindow.Pages(1, 5));
        Assert.Equal(new int?[] { 1, 2, 3, 4, 5 }, PageWindow.Pages(3, 5));
    }

    [Fact]
    public void Many_pages_show_window_with_first_last_and_gaps()
    {
        Assert.Equal(new int?[] { 1, null, 4, 5, 6, 7, 8, null, 51 }, PageWindow.Pages(6, 51));
    }

    [Fact]
    public void First_page_shows_leading_window_and_last()
    {
        Assert.Equal(new int?[] { 1, 2, 3, null, 51 }, PageWindow.Pages(1, 51));
    }

    [Fact]
    public void Last_page_shows_first_and_trailing_window()
    {
        Assert.Equal(new int?[] { 1, null, 49, 50, 51 }, PageWindow.Pages(51, 51));
    }

    [Fact]
    public void A_single_missing_page_is_shown_instead_of_a_gap()
    {
        // window 3..7 → page 2 would be the only hidden one on the left
        Assert.Equal(new int?[] { 1, 2, 3, 4, 5, 6, 7, null, 20 }, PageWindow.Pages(5, 20));
        // window 14..18 → page 19 would be the only hidden one on the right
        Assert.Equal(new int?[] { 1, null, 14, 15, 16, 17, 18, 19, 20 }, PageWindow.Pages(16, 20));
    }

    [Fact]
    public void Out_of_range_page_is_clamped()
    {
        Assert.Equal(new int?[] { 1, 2, 3, null, 51 }, PageWindow.Pages(0, 51));
        Assert.Equal(new int?[] { 1, null, 49, 50, 51 }, PageWindow.Pages(99, 51));
    }

    [Fact]
    public void Zero_pages_returns_empty()
    {
        Assert.Empty(PageWindow.Pages(1, 0));
    }

    [Fact]
    public void Single_page_returns_one()
    {
        Assert.Equal(new int?[] { 1 }, PageWindow.Pages(1, 1));
    }
}
