namespace NovaExplorer.Core.Models;

public sealed record Bookmark(long Id, string Title, string Url, DateTime CreatedUtc);

public sealed record HistoryEntry(long Id, string Title, string Url, DateTime VisitedUtc);

public sealed record SpeedDialItem(long Id, string Title, string Url, int Position);
