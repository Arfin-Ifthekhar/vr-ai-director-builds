using VRAIDetector.GameIntegration;
using Xunit;

namespace VRAIDetector.GameIntegration.Tests;

/// <summary>Fixes from the 2026-11-21 code review of game integration.</summary>
public sealed class ReviewFixTests
{
    [Fact]
    public void BepInEx_is_only_removed_when_nothing_from_another_mod_is_left()
    {
        var root = Path.Combine(Path.GetTempPath(), "vraid-bepinex-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "cache"));
            Directory.CreateDirectory(Path.Combine(root, "config"));
            File.WriteAllText(Path.Combine(root, "cache", "chainloader_typeloader.dat"), "");
            File.WriteAllText(Path.Combine(root, "LogOutput.log"), "");
            File.WriteAllText(Path.Combine(root, "config", "BepInEx.cfg"), "");
            Assert.True(GamePreparationService.OnlyBepInExRuntimeFilesLeft(root));

            Directory.CreateDirectory(Path.Combine(root, "patchers"));
            File.WriteAllText(Path.Combine(root, "patchers", "OtherMod.Patcher.dll"), "");
            Assert.False(GamePreparationService.OnlyBepInExRuntimeFilesLeft(root));
            File.Delete(Path.Combine(root, "patchers", "OtherMod.Patcher.dll"));
            File.WriteAllText(Path.Combine(root, "config", "com.other.mod.cfg"), "");
            Assert.False(GamePreparationService.OnlyBepInExRuntimeFilesLeft(root));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task A_bad_export_folder_does_not_hide_the_other_prepared_games()
    {
        var root = Path.Combine(Path.GetTempPath(), "vraid-exports-" + Guid.NewGuid().ToString("N"));
        try
        {
            var bad = Path.Combine(root, "edited-game");
            Directory.CreateDirectory(bad);
            File.WriteAllText(Path.Combine(bad, GamePreparationService.MetadataFile), "{\"schemaVersion\":2}");
            var games = await new GamePreparationService().GetPreparedGamesAsync(root);
            Assert.Empty(games); // no exception: the bad folder is skipped
        }
        finally { Directory.Delete(root, true); }
    }
}
