#if PRSDK_TESTS
using System;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// Общая база хранилищ: сохранение, которое не прочиталось, не затирается пустым.
/// </summary>
public class GameDataStorageBaseTests
{
    /// <summary>
    /// Хранилище в памяти: строка «площадки» и счётчик записей.
    /// </summary>
    private sealed class MemoryStorage : GameDataStorageBase
    {
        public string Raw;

        public int Writes;

        public bool Accepts = true;

        /// <summary>
        /// «Площадка» не поднялась: читать нечего.
        /// </summary>
        public bool Offline;

        protected override string ReadRaw()
        {
            if (!Offline)
                return Raw;

            MarkUnavailable();
            return string.Empty;
        }

        protected override bool WriteRaw(string raw)
        {
            if (!Accepts)
                return false;

            Raw = raw;
            Writes++;
            return true;
        }
    }

    private sealed class FixedTime : IServerTime
    {
        public DateTime Now = new(2026, 11, 14, 12, 0, 0);

        public DateTime GetNow() => Now;
    }

    private const string Garbage = "{oops";

    /// <summary>
    /// Ключ хранилища по умолчанию.
    /// </summary>
    private const string PlayerPrefsKey = "PRSaveData";

    private IServerTime previousTime;
    private FixedTime time;
    private bool hadPrefs;
    private string previousPrefs;

    [SetUp]
    public void SetUp()
    {
        // В EditMode SDK не поднят: даты сохранения берутся из подставленных часов.
        previousTime = PRUnitySDK.ServerTime;
        time = new FixedTime();
        PRUnitySDK.ServerTime = time;


        hadPrefs = PlayerPrefs.HasKey(PlayerPrefsKey);
        previousPrefs = PlayerPrefs.GetString(PlayerPrefsKey, string.Empty);
    }

    /// <summary>
    /// Нечитаемое сохранение пишет в журнал ошибку — это и есть проверяемое поведение, тест из-за неё не падает.
    /// </summary>
    /// <remarks>
    /// Зовётся в теле теста: выставленный в SetUp флаг на тест не действует. Сбрасывает его сам Unity.
    /// </remarks>
    private static void IgnoreLoggedErrors()
    {
        LogAssert.ignoreFailingMessages = true;
    }

    [TearDown]
    public void TearDown()
    {
        if (hadPrefs)
            PlayerPrefs.SetString(PlayerPrefsKey, previousPrefs);
        else
            PlayerPrefs.DeleteKey(PlayerPrefsKey);

        PlayerPrefs.Save();

        PRUnitySDK.ServerTime = previousTime;
    }

    /// <summary>
    /// Строка настоящего сохранения — в том виде, в каком её пишет проект (с шифрованием, если оно включено).
    /// </summary>
    private static string SaveWith(string saveId)
    {
        return SaveDataVersioning.Serialize(new PRSaveData { SaveId = saveId });
    }

    [Test]
    public void EmptyStorageIsFirstLaunchAndCanBeWritten()
    {
        // Arrange
        IgnoreLoggedErrors();

        var storage = new MemoryStorage { Raw = string.Empty };

        // Act
        var actual = storage.TryLoad();

        // Assert
        Assert.IsFalse(actual);
        Assert.IsFalse(storage.IsWriteBlocked);

        // Act
        storage.Save();

        // Assert
        Assert.AreEqual(1, storage.Writes);
        Assert.IsNotEmpty(storage.Raw);
    }

    [Test]
    public void NullFromStorageIsFirstLaunch()
    {
        // Arrange
        IgnoreLoggedErrors();

        var storage = new MemoryStorage { Raw = null };

        // Act
        var actual = storage.TryLoad();

        // Assert
        Assert.IsFalse(actual);
        Assert.IsFalse(storage.IsWriteBlocked);
        Assert.IsNotNull(storage.GetProjectData());
        Assert.IsNotNull(storage.GetGameSettings());
    }

    [Test]
    public void ExistingSaveIsLoadedAndRewritten()
    {
        // Arrange
        IgnoreLoggedErrors();

        var storage = new MemoryStorage { Raw = SaveWith("player-1") };

        // Act
        var actual = storage.TryLoad();

        // Assert
        Assert.IsTrue(actual);
        Assert.IsFalse(storage.IsWriteBlocked);

        // Act
        time.Now = time.Now.AddMinutes(5);
        storage.Save();

        // Assert
        Assert.AreEqual(1, storage.Writes);
        Assert.AreEqual(time.Now, storage.LastUpdateDate);

        // Записанное читается обратно тем же сохранением.

        // Act
        var actual2 = SaveDataVersioning.TryReadRaw(storage.Raw, out PRSaveData data);

        // Assert
        Assert.IsTrue(actual2);
        Assert.AreEqual("player-1", data.SaveId);
    }

    [Test]
    public void UnreadableSaveIsNeverOverwritten()
    {
        // Arrange
        IgnoreLoggedErrors();

        var storage = new MemoryStorage { Raw = Garbage };

        // Act
        var actual = storage.TryLoad();

        // Assert
        Assert.IsFalse(actual, "Нечитаемое сохранение для игры — как первый запуск.");
        Assert.IsTrue(storage.IsWriteBlocked);

        // Act
        // Ровно то, что делает GameManager при первом запуске: заполнить данные и записать.
        storage.UpdateProjectData(new ProjectData());
        storage.UpdateGameSettings(new GameSettings(), true);
        storage.Save();

        // Assert
        Assert.AreEqual(0, storage.Writes);
        Assert.AreEqual(Garbage, storage.Raw, "Строка игрока должна остаться как была.");
    }

    [Test]
    public void UnreadableSaveStillGivesTheGameData()
    {
        // Arrange
        IgnoreLoggedErrors();

        var storage = new MemoryStorage { Raw = Garbage };
        storage.TryLoad();

        // Act
        var actual = storage.GetProjectData();

        // Assert
        Assert.IsNotNull(actual);
        Assert.IsNotNull(storage.GetGameSettings());

        // Act
        bool ready = false;
        storage.ReadySignal.SubscribeOnReady(() => ready = true);

        // Assert
        Assert.IsTrue(ready, "Сигнал готовности поднят и при нечитаемом сохранении.");
    }

    /// <remarks>
    /// Чтение пропускает ошибку отдельного поля (<c>PRJsonUtils.GetJsonYandexSettings</c>): оно остаётся по умолчанию,
    /// остальное загружается. Сохранение поэтому читаемое, и запись не блокируется.
    /// </remarks>
    [Test]
    public void WrongTypeInsideProjectDataLoadsWithoutThatField()
    {
        // Arrange
        IgnoreLoggedErrors();

        var storage = new MemoryStorage { Raw = "{\"SaveId\":\"a\",\"ProjectData\":{\"Resources\":5}}" };

        storage.TryLoad();

        if (storage.IsWriteBlocked)
            Assert.Ignore("Настройки проекта читают только зашифрованные сохранения: открытый JSON здесь нечитаем.");

        // Act
        var actual = storage.GetProjectData();

        // Assert
        Assert.IsNotNull(actual);

        // Act
        storage.Save();

        // Assert
        Assert.AreEqual(1, storage.Writes);
    }

    /// <remarks>
    /// Главная часть сохранения записана не объектом: пропустить такую ошибку значило бы признать прочитанным
    /// сохранение без прогресса.
    /// </remarks>
    [TestCase("{\"SaveId\":\"a\",\"ProjectData\":123}")]
    [TestCase("{\"SaveId\":\"a\",\"ProjectData\":[1,2]}")]
    [TestCase("{\"SaveId\":\"a\",\"ProjectData\":{},\"GameSettings\":\"x\"}")]
    public void MainPartOfWrongTypeIsUnreadable(string raw)
    {
        // Arrange
        IgnoreLoggedErrors();

        var storage = new MemoryStorage { Raw = raw };

        // Act
        var actual = storage.TryLoad();

        // Assert
        Assert.IsFalse(actual);
        Assert.IsTrue(storage.IsWriteBlocked);

        // Act
        storage.Save();

        // Assert
        Assert.AreEqual(0, storage.Writes);
        Assert.AreEqual(raw, storage.Raw);
    }

    [Test]
    public void TruncatedSaveIsUnreadable()
    {
        // Arrange
        IgnoreLoggedErrors();

        // Оборванная запись: начало настоящего сохранения без конца.
        string full = SaveWith("player-1");
        var storage = new MemoryStorage { Raw = full.Substring(0, full.Length / 2) };
        string before = storage.Raw;

        // Act
        var actual = storage.TryLoad();

        // Assert
        Assert.IsFalse(actual);
        Assert.IsTrue(storage.IsWriteBlocked);

        // Act
        storage.Save();

        // Assert
        Assert.AreEqual(before, storage.Raw);
    }

    [Test]
    public void SaveWithEmptyPartsGetsDefaults()
    {
        // Arrange
        IgnoreLoggedErrors();

        var storage = new MemoryStorage { Raw = "{\"SaveId\":\"a\",\"GameSettings\":null,\"ProjectData\":null}" };

        storage.TryLoad();

        if (storage.IsWriteBlocked)
            Assert.Ignore("Настройки проекта читают только зашифрованные сохранения: открытый JSON здесь нечитаем.");

        // Act
        var actual = storage.GetProjectData();

        // Assert
        Assert.IsNotNull(actual);
        Assert.IsNotNull(storage.GetGameSettings());
    }

    [Test]
    public void ReloadAfterUnreadableSaveUnblocksWriting()
    {
        // Arrange
        IgnoreLoggedErrors();

        var storage = new MemoryStorage { Raw = Garbage };
        storage.TryLoad();

        storage.Raw = string.Empty;

        // Act
        storage.TryLoad();

        // Assert
        Assert.IsFalse(storage.IsWriteBlocked);
    }

    [Test]
    public void RejectedWriteDoesNotThrow()
    {
        // Arrange
        IgnoreLoggedErrors();

        var storage = new MemoryStorage { Raw = string.Empty, Accepts = false };
        storage.TryLoad();

        // Act / Assert
        Assert.DoesNotThrow(storage.Save);
        Assert.AreEqual(0, storage.Writes);
    }

    [Test]
    public void StorageUnavailableOnLoadIsNeverWrittenLater()
    {
        // Arrange
        IgnoreLoggedErrors();

        string playerSave = SaveWith("player-1");
        var storage = new MemoryStorage { Raw = playerSave, Offline = true };

        // Act
        var actual = storage.TryLoad();

        // Assert
        Assert.IsFalse(actual);
        Assert.IsTrue(storage.IsWriteBlocked);

        // Act
        // Площадка ответила с опозданием: запись этого запуска легла бы поверх настоящего сохранения.
        storage.Offline = false;
        storage.Save();

        // Assert
        Assert.AreEqual(0, storage.Writes);
        Assert.AreEqual(playerSave, storage.Raw);
        Assert.IsFalse(storage.LastSaveWritten);
    }

    [Test]
    public void LastSaveWrittenFollowsTheStorage()
    {
        // Arrange
        IgnoreLoggedErrors();

        var storage = new MemoryStorage { Raw = string.Empty };

        // Act
        storage.TryLoad();

        // Assert
        Assert.IsFalse(storage.LastSaveWritten, "До первой записи.");

        // Act
        storage.Save();

        // Assert
        Assert.IsTrue(storage.LastSaveWritten);

        // Act
        storage.Accepts = false;
        storage.Save();

        // Assert
        Assert.IsFalse(storage.LastSaveWritten, "Хранилище запись не приняло.");

        // Act
        var blocked = new MemoryStorage { Raw = Garbage };
        blocked.TryLoad();
        blocked.Save();

        // Assert
        Assert.IsFalse(blocked.LastSaveWritten, "Запись выключена.");
    }

    /// <summary>
    /// Сохранение, которое хранилище держит объектом (стратегия Class у Яндекса): нет объекта — первый запуск,
    /// есть — прочитано.
    /// </summary>
    [Test]
    public void StoredObjectIsReadLikeAString()
    {
        // Arrange
        IgnoreLoggedErrors();

        // Act
        var actual = SaveDataVersioning.TryRead(null, out PRSaveData fresh, out bool missingUnreadable);

        // Assert
        Assert.IsFalse(actual);
        Assert.IsFalse(missingUnreadable);
        Assert.IsNotNull(fresh);

        // Act
        var stored = new PRSaveData { SaveId = "player-1" };
        SaveDataVersioning.Stamp(stored);

        var actual2 = SaveDataVersioning.TryRead(stored, out PRSaveData loaded, out bool unreadable);

        // Assert
        Assert.IsTrue(actual2);
        Assert.IsFalse(unreadable);
        Assert.AreEqual("player-1", loaded.SaveId);
    }

    [Test]
    public void ReadTellsMissingFromUnreadable()
    {
        // Arrange
        IgnoreLoggedErrors();

        // Act
        var actual = SaveDataVersioning.TryReadRaw(string.Empty, out _, out bool emptyUnreadable);

        // Assert
        Assert.IsFalse(actual);
        Assert.IsFalse(emptyUnreadable);

        // Act
        var actual2 = SaveDataVersioning.TryReadRaw(Garbage, out PRSaveData data, out bool garbageUnreadable);

        // Assert
        Assert.IsFalse(actual2);
        Assert.IsTrue(garbageUnreadable);
        Assert.IsNotNull(data, "Данные для игры есть всегда.");
    }

    /// <summary>
    /// Хранилище по умолчанию: нечитаемая строка в PlayerPrefs переживает запуск и запись.
    /// </summary>
    /// <remarks>
    /// На коде до общей базы тест красный: строка заменялась новым сохранением. Ключ PlayerPrefs возвращается в TearDown.
    /// </remarks>
    [Test]
    public void PlayerPrefsKeepsUnreadableSave()
    {
        // Arrange
        IgnoreLoggedErrors();

        PlayerPrefs.SetString(PlayerPrefsKey, Garbage);

        var storage = new PlayerPrefsSaveLoadManager();

        // Act
        var actual = storage.TryLoad();

        // Assert
        Assert.IsFalse(actual);

        // Act
        storage.UpdateProjectData(new ProjectData());
        storage.UpdateGameSettings(new GameSettings());
        storage.Save();

        // Assert
        Assert.AreEqual(Garbage, PlayerPrefs.GetString(PlayerPrefsKey, string.Empty));
    }
}
#endif
