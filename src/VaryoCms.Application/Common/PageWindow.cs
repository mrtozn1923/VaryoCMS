namespace VaryoCms.Application.Common;

// Admin list pagers: which page numbers to render. With many pages (audit log: 50+),
// rendering every number overflows the row, so we show a window around the current page
// plus the first and last page, with gaps marked by null (rendered as "…").
//
//   Pages(page: 6, totalPages: 51) → 1, null, 4, 5, 6, 7, 8, null, 51
//   Pages(page: 1, totalPages: 5)  → 1, 2, 3, 4, 5
public static class PageWindow
{
    public static IReadOnlyList<int?> Pages(int page, int totalPages, int radius = 2)
    {
        if (totalPages <= 0) return Array.Empty<int?>();
        if (radius < 0) radius = 0;

        int current = Math.Clamp(page, 1, totalPages);
        int start = Math.Max(1, current - radius);
        int end = Math.Min(totalPages, current + radius);

        var result = new List<int?>();
        if (start > 1)
        {
            result.Add(1);
            // A gap of exactly one page is shown as the page itself, not as "…".
            if (start == 3) result.Add(2);
            else if (start > 3) result.Add(null);
        }

        for (int p = start; p <= end; p++) result.Add(p);

        if (end < totalPages)
        {
            if (end == totalPages - 2) result.Add(totalPages - 1);
            else if (end < totalPages - 2) result.Add(null);
            result.Add(totalPages);
        }

        return result;
    }
}
