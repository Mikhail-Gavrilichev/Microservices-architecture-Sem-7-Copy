using GameFormsService.Services;
using Xunit;

namespace GameFormsService.Tests;

public class PrintCacheTests
{
    private sealed record Entry(int Id);

    [Fact]
    public void Cache_EvictsLeastRecentlyUsedEntry_WhenCapacityIsExceeded()
    {
        var cache = new BoundedPrintCache<Entry>(2);
        cache.Set(1, new Entry(1));
        cache.Set(2, new Entry(2));
        Assert.True(cache.TryGet(1, out var first));
        Assert.Equal(1, first!.Id);           // 1 становится свежее 2
        cache.Set(3, new Entry(3));           // должна вытесниться 2

        Assert.False(cache.TryGet(2, out _));
        Assert.True(cache.TryGet(1, out _));
        Assert.True(cache.TryGet(3, out _));
        Assert.Equal(2, cache.Count);
    }
}
