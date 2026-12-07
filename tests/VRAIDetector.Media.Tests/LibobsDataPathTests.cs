using VRAIDetector.Media;
using Xunit;

namespace VRAIDetector.Media.Tests;

/// <summary>libobs finds its shader effects by gluing the data path and the file name together with nothing in between
/// (check_path in libobs/obs-internal.h). With the shipped runtime, every effect libobs 33 loads at video start-up must
/// be found that way, or obs_reset_video fails with code -1 (seen on the first Windows PC, 2026-11-20).</summary>
public sealed class LibobsDataPathTests
{
    private static readonly string Runtime = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "runtime", "media-runtime"));

    [Theory]
    [InlineData("default.effect")] [InlineData("default_rect.effect")] [InlineData("opaque.effect")] [InlineData("solid.effect")]
    [InlineData("repeat.effect")] [InlineData("format_conversion.effect")] [InlineData("bicubic_scale.effect")] [InlineData("lanczos_scale.effect")]
    [InlineData("area.effect")] [InlineData("bilinear_lowres_scale.effect")] [InlineData("premultiplied_alpha.effect")]
    public void Libobs_finds_each_startup_effect_the_way_it_joins_paths(string effect)
        => Assert.True(File.Exists(EmbeddedMediaEngine.LibobsDataPath(Runtime) + effect), EmbeddedMediaEngine.LibobsDataPath(Runtime) + effect);
}

/// <summary>libobs finds an effect's folder with strrchr(path, '/') (libobs/util/cf-lexer.c insert_path), so a Windows
/// path with backslashes made every `#include "color.effect"` fail and obs_reset_video return -1. The paths the app
/// gives libobs must use forward slashes only.</summary>
public sealed class LibobsWindowsPathTests
{
    [Fact]
    public void A_windows_install_path_reaches_libobs_with_forward_slashes()
    {
        var path = EmbeddedMediaEngine.LibobsDataPath(@"C:\Program Files\VR AI Director\media-runtime");
        Assert.DoesNotContain('\\', path);
        Assert.EndsWith("/data/libobs/", path);
        Assert.StartsWith("C:/Program Files/VR AI Director/media-runtime", path);
    }

    [Fact]
    public void The_include_folder_libobs_derives_is_the_effects_folder()
    {
        // The same rule as libobs: everything up to and including the last '/'.
        var effect = EmbeddedMediaEngine.LibobsDataPath(@"C:\Program Files\VR AI Director\media-runtime") + "default.effect";
        var folder = effect[..(effect.LastIndexOf('/') + 1)];
        Assert.Equal("C:/Program Files/VR AI Director/media-runtime/data/libobs/", folder);
        Assert.Equal("C:/x/y", EmbeddedMediaEngine.ObsPath(@"C:\x\y"));
    }
}
