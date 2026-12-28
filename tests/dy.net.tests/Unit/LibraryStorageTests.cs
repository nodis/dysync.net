using dy.net.model.dto;
using dy.net.model.entity;
using dy.net.utils;
using Xunit;

namespace dy.net.tests.Unit;

public class LibraryStorageTests
{
    private static LibrarySetting Setting(bool enabled = true, string layout = "author", string priority = "root")
    {
        return new LibrarySetting
        {
            Id = "default",
            UnifiedRootEnabled = enabled,
            UnifiedRootPath = "/app/all",
            Layout = layout,
            SavePathPriority = priority
        };
    }

    [Fact]
    public void ResolveUnifiedBase_DisabledReturnsNull()
    {
        var result = LibraryStorage.ResolveUnifiedBase(Setting(false), VideoTypeEnum.dy_collects, new DateTime(2025, 3, 5), "张三", false);
        Assert.Null(result);
    }

    [Fact]
    public void ResolveUnifiedBase_NotApplicableTypeReturnsNull()
    {
        Assert.Null(LibraryStorage.ResolveUnifiedBase(Setting(), VideoTypeEnum.dy_mix, new DateTime(2025, 3, 5), "张三", false));
        Assert.Null(LibraryStorage.ResolveUnifiedBase(Setting(), VideoTypeEnum.dy_series, new DateTime(2025, 3, 5), "张三", false));
    }

    [Fact]
    public void ResolveUnifiedBase_AuthorLayoutIncludesAuthorFolder()
    {
        var result = LibraryStorage.ResolveUnifiedBase(Setting(), VideoTypeEnum.dy_collects, new DateTime(2025, 3, 5), "张三", false);
        Assert.Equal(Path.Combine("/app/all", "张三"), result);
    }

    [Fact]
    public void ResolveUnifiedBase_MonthAndFlatLayouts()
    {
        var month = LibraryStorage.ResolveUnifiedBase(Setting(layout: "month"), VideoTypeEnum.dy_favorite, new DateTime(2025, 3, 5), "张三", false);
        Assert.Equal(Path.Combine("/app/all", "2025-03"), month);
        var flat = LibraryStorage.ResolveUnifiedBase(Setting(layout: "flat"), VideoTypeEnum.dy_follows, new DateTime(2025, 3, 5), "张三", false);
        Assert.Equal("/app/all", flat);
    }

    [Fact]
    public void ResolveUnifiedBase_CustomPriorityKeepsCustomAuthorOnOldRoot()
    {
        Assert.Null(LibraryStorage.ResolveUnifiedBase(Setting(priority: "custom"), VideoTypeEnum.dy_collects, new DateTime(2025, 3, 5), "自定义夹", true));
        Assert.NotNull(LibraryStorage.ResolveUnifiedBase(Setting(priority: "root"), VideoTypeEnum.dy_collects, new DateTime(2025, 3, 5), "自定义夹", true));
        Assert.NotNull(LibraryStorage.ResolveUnifiedBase(Setting(priority: "custom"), VideoTypeEnum.dy_collects, new DateTime(2025, 3, 5), "张三", false));
    }

    [Fact]
    public void ResolveRecycleBase_PrefersExplicitPathThenUnifiedRootThenSourceRoot()
    {
        var custom = Setting();
        custom.RecyclePath = "/data/recycle";
        Assert.Equal("/data/recycle", LibraryStorage.ResolveRecycleBase(custom, "/app/collect"));
        Assert.Equal("/app/all", LibraryStorage.ResolveRecycleBase(Setting(enabled: true), "/app/collect"));
        Assert.Equal("/app/collect", LibraryStorage.ResolveRecycleBase(Setting(enabled: false), "/app/collect"));
    }

    [Fact]
    public void Normalize_FixesInvalidLayoutAndPriority()
    {
        var setting = LibraryStorage.Normalize(new LibrarySetting { Layout = "weird", SavePathPriority = "x" });
        Assert.Equal("author", setting.Layout);
        Assert.Equal("root", setting.SavePathPriority);
        Assert.Equal("/app/all", setting.UnifiedRootPath);
    }

    [Fact]
    public void LibraryTemplate_RendersRemarkPlaceholder()
    {
        var video = new DouyinVideo { Author = "张三", VideoTitle = "今日午餐", AwemeId = "123", CreateTime = new DateTime(2025, 3, 5) };
        Assert.Equal("张三-老王-123", LibraryTemplate.Render("{author}-{remark}-{id}", video, "老王"));
        Assert.Equal("张三--123", LibraryTemplate.Render("{author}-{remark}-{id}", video));
    }

    [Fact]
    public void VideoTitleGenerator_RendersRemarkPlaceholder()
    {
        var data = new VideoTitleDataTemplate { VideoTitle = "午餐", Author = "张三", Remark = "备注王", Id = "1", ReleaseTime = new DateTime(2025, 3, 5) };
        Assert.Equal("备注王-午餐-20250305", VideoTitleGenerator.Generate("{Remark}-{VideoTitle}-{ReleaseTime}", data));
    }

    [Fact]
    public void Perceptual_ComparesHashesAndDuration()
    {
        var a = new PerceptualInfo { DurationMs = 10000, Hash1 = "0000000000000000", Hash2 = "ffffffffffffffff", Hash3 = "0000000000000000" };
        var b = new PerceptualInfo { DurationMs = 10400, Hash1 = "0000000000000001", Hash2 = "fffffffffffffffe", Hash3 = "0000000000000000" };
        var c = new PerceptualInfo { DurationMs = 10000, Hash1 = "ffffffffffffffff", Hash2 = "0000000000000000", Hash3 = "ffffffffffffffff" };
        var far = new PerceptualInfo { DurationMs = 20000, Hash1 = "0000000000000000", Hash2 = "ffffffffffffffff", Hash3 = "0000000000000000" };

        Assert.Equal(1, VideoPerceptual.Hamming("0000000000000000", "0000000000000001"));
        Assert.True(VideoPerceptual.AreSimilar(a, b));
        Assert.False(VideoPerceptual.AreSimilar(a, c));
        Assert.False(VideoPerceptual.AreSimilar(a, far));
    }
}
