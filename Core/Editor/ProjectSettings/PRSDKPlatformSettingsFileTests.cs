#if PRSDK_TESTS
using System;
using System.IO;
using NUnit.Framework;

/// <summary>
/// Копии настроек площадок по проектам: загрузка, стартовая копия, правка новее копии, сбой записи.
/// </summary>
public sealed class PRSDKPlatformSettingsFileTests
{
    private string folder;
    private string live;
    private string stored;

    [SetUp]
    public void SetUp()
    {
        folder = Path.Combine(Path.GetTempPath(), "PRSDKPlatformSettingsFileTests_" + Path.GetRandomFileName());
        Directory.CreateDirectory(Path.Combine(folder, "Plugin"));
        live = Path.Combine(folder, "Plugin", "Settings.asset");
        stored = Path.Combine(folder, "Project", "PlatformSettings~", "YG2", "Settings.asset");
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    [Test]
    public void Load_PutsProjectCopy_IntoPlugin()
    {
        // Arrange
        File.WriteAllText(live, "game A");
        Write(stored, "game B", DateTime.UtcNow.AddMinutes(-5));

        // Act
        var actual = PRSDKPlatformSettingsFile.Load(live, stored, false, out _);

        // Assert
        Assert.AreEqual(PRSDKPlatformSettingsFile.LoadResult.Loaded, actual);

        Assert.AreEqual("game B", File.ReadAllText(live));
    }

    [Test]
    public void Load_WithoutCopy_SeedsFromCurrent_AndKeepsIt()
    {
        // Arrange
        File.WriteAllText(live, "game A");

        // Act
        var actual = PRSDKPlatformSettingsFile.Load(live, stored, false, out _);

        // Assert
        Assert.AreEqual(PRSDKPlatformSettingsFile.LoadResult.Seeded, actual);

        Assert.AreEqual("game A", File.ReadAllText(live));
        Assert.AreEqual("game A", File.ReadAllText(stored));
    }

    [Test]
    public void Load_PreferNewer_KeepsFreshEdit_AndUpdatesCopy()
    {
        // Arrange
        Write(stored, "old", DateTime.UtcNow.AddMinutes(-5));
        File.WriteAllText(live, "edited");

        // Act
        var actual = PRSDKPlatformSettingsFile.Load(live, stored, true, out _);

        // Assert
        Assert.AreEqual(PRSDKPlatformSettingsFile.LoadResult.KeptNewer, actual);

        Assert.AreEqual("edited", File.ReadAllText(live));
        Assert.AreEqual("edited", File.ReadAllText(stored));
    }

    [Test]
    public void Load_PreferNewer_TakesCopyFromGit_WhenItIsNewer()
    {
        // Arrange
        Write(live, "local", DateTime.UtcNow.AddMinutes(-5));
        File.WriteAllText(stored = PrepareStored(), "pulled");

        // Act
        var actual = PRSDKPlatformSettingsFile.Load(live, stored, true, out _);

        // Assert
        Assert.AreEqual(PRSDKPlatformSettingsFile.LoadResult.Loaded, actual);

        Assert.AreEqual("pulled", File.ReadAllText(live));
    }

    [Test]
    public void Load_Same_TouchesNothing()
    {
        // Arrange
        File.WriteAllText(live, "same");
        Write(stored, "same", DateTime.UtcNow.AddMinutes(-5));
        DateTime before = File.GetLastWriteTimeUtc(stored);

        // Act
        var actual = PRSDKPlatformSettingsFile.Load(live, stored, true, out _);

        // Assert
        Assert.AreEqual(PRSDKPlatformSettingsFile.LoadResult.Same, actual);

        Assert.AreEqual(before, File.GetLastWriteTimeUtc(stored));
    }

    [Test]
    public void Load_WithoutLiveFile_RestoresProjectCopy()
    {
        // Arrange
        Write(stored, "game B", DateTime.UtcNow);

        // Act
        var actual = PRSDKPlatformSettingsFile.Load(live, stored, false, out _);

        // Assert
        Assert.AreEqual(PRSDKPlatformSettingsFile.LoadResult.Loaded, actual);

        Assert.AreEqual("game B", File.ReadAllText(live));
    }

    [Test]
    public void Load_WithoutLiveFileAndCopy_DoesNothing()
    {
        // Act
        var actual = PRSDKPlatformSettingsFile.Load(live, stored, false, out _);

        // Assert
        Assert.AreEqual(PRSDKPlatformSettingsFile.LoadResult.None, actual);

        Assert.IsFalse(File.Exists(live));
        Assert.IsFalse(File.Exists(stored));
    }

    [Test]
    public void Save_LockedCopy_FailsAndKeepsOldCopy()
    {
        // Arrange
        Write(stored, "old copy", DateTime.UtcNow.AddMinutes(-5));
        File.WriteAllText(live, "new");

        using (new FileStream(stored, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.IsFalse(PRSDKPlatformSettingsFile.Save(live, stored, out string error));
            Assert.IsNotNull(error);
        }

        // Act
        var actual = File.ReadAllText(stored);

        // Assert
        Assert.AreEqual("old copy", actual);
        Assert.IsFalse(File.Exists(stored + ".new"));
    }

    [Test]
    public void Load_LockedPluginFile_FailsAndKeepsBoth()
    {
        // Arrange
        File.WriteAllText(live, "game A");
        Write(stored, "game B", DateTime.UtcNow.AddMinutes(-5));

        // Открытый без общего доступа файл Windows не даёт перезаписать.
        using (new FileStream(live, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.AreEqual(PRSDKPlatformSettingsFile.LoadResult.Failed, PRSDKPlatformSettingsFile.Load(live, stored, false, out string error));
            Assert.IsNotNull(error);
        }

        // Act
        var actual = File.ReadAllText(live);

        // Assert
        Assert.AreEqual("game A", actual);
        Assert.AreEqual("game B", File.ReadAllText(stored));
    }

    [Test]
    public void Save_SkipsEqual_AndWritesChanged()
    {
        // Arrange
        File.WriteAllText(live, "v1");

        // Act
        var actual = PRSDKPlatformSettingsFile.Save(live, stored, out _);

        // Assert
        Assert.IsTrue(actual);
        Assert.IsFalse(PRSDKPlatformSettingsFile.Save(live, stored, out _));

        // Act
        File.WriteAllText(live, "v2");

        // Assert
        Assert.IsTrue(PRSDKPlatformSettingsFile.Save(live, stored, out _));
        Assert.AreEqual("v2", File.ReadAllText(stored));
    }

    private string PrepareStored()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(stored)!);
        return stored;
    }

    private static void Write(string path, string text, DateTime time)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        File.SetLastWriteTimeUtc(path, time);
    }
}
#endif
