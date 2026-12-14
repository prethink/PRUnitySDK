#if PRSDK_TESTS
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// Версия сохранения: преобразование по шагам, новое сохранение и сохранения новее сборки.
/// </summary>
public class SaveDataVersioningTests
{
    /// <summary>
    /// Шаг, который дописывает в сохранение, с какой версии он сработал.
    /// </summary>
    private sealed class MarkMigration : ISaveMigration
    {
        public MarkMigration(int fromVersion)
        {
            FromVersion = fromVersion;
        }

        public int FromVersion { get; }

        public void Migrate(JObject save)
        {
            var marks = (JArray)(save["Marks"] ??= new JArray());
            marks.Add(FromVersion);
        }
    }

    private sealed class FailingMigration : ISaveMigration
    {
        public int FromVersion => 0;

        public void Migrate(JObject save) => throw new InvalidOperationException("broken");
    }

    private static Func<IReadOnlyDictionary<int, ISaveMigration>> Steps(params ISaveMigration[] steps)
    {
        var result = new Dictionary<int, ISaveMigration>();

        foreach (ISaveMigration step in steps)
            result.Add(step.FromVersion, step);

        return () => result;
    }

    [Test]
    public void SaveWithoutVersionIsVersionZero()
    {
        // Act
        var actual = SaveDataVersioning.ReadVersion(JObject.Parse("{\"SaveId\":\"a\"}"));

        // Assert
        Assert.AreEqual(0, actual);
    }

    [Test]
    public void SameVersionIsLeftUntouched()
    {
        // Arrange
        JObject save = JObject.Parse("{\"Version\":2}");

        // Act
        bool kept = SaveDataVersioning.Upgrade(save, 2, SaveVersionMismatchAction.Convert, Steps(new MarkMigration(1)));

        // Assert
        Assert.IsTrue(kept);
        Assert.IsNull(save["Marks"]);
    }

    [Test]
    public void ConvertRunsStepsInOrderAndSetsVersion()
    {
        // Arrange
        JObject save = JObject.Parse("{}");

        // Act
        bool kept = SaveDataVersioning.Upgrade(save, 3, SaveVersionMismatchAction.Convert,
            Steps(new MarkMigration(2), new MarkMigration(0)));

        // Assert
        Assert.IsTrue(kept);
        CollectionAssert.AreEqual(new[] { 0, 2 }, save["Marks"].ToObject<int[]>());
        Assert.AreEqual(3, SaveDataVersioning.ReadVersion(save));
    }

    [Test]
    public void ConvertWithoutStepsOnlyRaisesVersion()
    {
        // Arrange
        JObject save = JObject.Parse("{\"Version\":1}");

        // Act
        var actual = SaveDataVersioning.Upgrade(save, 4, SaveVersionMismatchAction.Convert, Steps());

        // Assert
        Assert.IsTrue(actual);
        Assert.AreEqual(4, SaveDataVersioning.ReadVersion(save));
    }

    [Test]
    public void FailedStepDiscardsSave()
    {
        // Arrange
        LogAssert.Expect(LogType.Error, new Regex("FailingMigration"));

        // Act
        var actual = SaveDataVersioning.Upgrade(JObject.Parse("{}"), 1, SaveVersionMismatchAction.Convert, Steps(new FailingMigration()));

        // Assert
        Assert.IsFalse(actual);
    }

    /// <remarks>
    /// Исключение в шаге — ошибка кода, а не решение проекта: сохранение игрока цело, и хранилище не должно
    /// заменить его новым. Поэтому сорвавшийся шаг отличим от намеренного <see cref="SaveVersionMismatchAction.StartNew"/>.
    /// </remarks>
    [Test]
    public void FailedStepIsToldApartFromStartNew()
    {
        // Arrange
        LogAssert.Expect(LogType.Error, new Regex("FailingMigration"));

        // Act
        var actual = SaveDataVersioning.Upgrade(JObject.Parse("{}"), 1, SaveVersionMismatchAction.Convert,
            Steps(new FailingMigration()), out bool failedStep);

        // Assert
        Assert.IsFalse(actual);
        Assert.IsTrue(failedStep);

        // Act
        LogAssert.Expect(LogType.Warning, new Regex(".*"));
        var actual2 = SaveDataVersioning.Upgrade(JObject.Parse("{}"), 1, SaveVersionMismatchAction.StartNew,
            Steps(), out bool startNew);

        // Assert
        Assert.IsFalse(actual2);
        Assert.IsFalse(startNew);

        // Act
        var actual3 = SaveDataVersioning.Upgrade(JObject.Parse("{}"), 1, SaveVersionMismatchAction.Convert,
            Steps(), out bool converted);

        // Assert
        Assert.IsTrue(actual3);
        Assert.IsFalse(converted);
    }

    /// <summary>
    /// Сорвавшийся шаг делает сохранение нечитаемым (хранилище его не перезапишет), намеренный сброс — начинает новое.
    /// </summary>
    [Test]
    public void FailedStepMakesSaveUnreadableStartNewGivesNewSave()
    {
        // Arrange
        IServerTime previous = PRUnitySDK.ServerTime;
        PRUnitySDK.ServerTime = new LocalServerTime();

        try
        {
            // Arrange
            LogAssert.Expect(LogType.Error, new Regex("FailingMigration"));

            // Act
            bool loaded = SaveDataVersioning.TryReadJson(JObject.Parse("{\"SaveId\":\"player\"}"), 1,
                SaveVersionMismatchAction.Convert, Steps(new FailingMigration()), out PRSaveData afterFailure, out bool unreadable);

            // Assert
            Assert.IsFalse(loaded);
            Assert.IsTrue(unreadable, "Сорвавшийся шаг: сохранение игрока цело, перезаписывать его нельзя.");
            Assert.IsNotNull(afterFailure, "Данные для игры есть всегда.");
            Assert.AreNotEqual("player", afterFailure.SaveId);

            // Act
            LogAssert.Expect(LogType.Warning, new Regex(".*"));

            loaded = SaveDataVersioning.TryReadJson(JObject.Parse("{\"SaveId\":\"player\"}"), 1,
                SaveVersionMismatchAction.StartNew, Steps(), out PRSaveData afterReset, out unreadable);

            // Assert
            Assert.IsFalse(loaded);
            Assert.IsFalse(unreadable, "Намеренный сброс: новое сохранение записывать можно.");
            Assert.IsNotNull(afterReset);

            // Act
            loaded = SaveDataVersioning.TryReadJson(JObject.Parse("{\"SaveId\":\"player\"}"), 1,
                SaveVersionMismatchAction.Convert, Steps(), out PRSaveData converted, out unreadable);

            // Assert
            Assert.IsTrue(loaded);
            Assert.IsFalse(unreadable);
            Assert.AreEqual("player", converted.SaveId);
            Assert.AreEqual(1, converted.Version);
        }
        finally
        {
            PRUnitySDK.ServerTime = previous;
        }
    }

    [Test]
    public void KeepLoadsOlderSaveWithoutSteps()
    {
        // Arrange
        JObject save = JObject.Parse("{\"Version\":1}");

        // Act
        bool kept = SaveDataVersioning.Upgrade(save, 3, SaveVersionMismatchAction.Keep,
            Steps(new MarkMigration(1), new MarkMigration(2)));

        // Assert
        Assert.IsTrue(kept);
        Assert.IsNull(save["Marks"]);
        Assert.AreEqual(3, SaveDataVersioning.ReadVersion(save));
    }

    [Test]
    public void StartNewDiscardsOlderSave()
    {
        // Act
        var actual = SaveDataVersioning.Upgrade(JObject.Parse("{\"Version\":1}"), 2, SaveVersionMismatchAction.StartNew, Steps());

        // Assert
        Assert.IsFalse(actual);
    }

    [Test]
    public void NewerSaveIsKeptEvenWithStartNew()
    {
        // Arrange
        JObject save = JObject.Parse("{\"Version\":5}");

        // Act
        var actual = SaveDataVersioning.Upgrade(save, 2, SaveVersionMismatchAction.StartNew, Steps());

        // Assert
        Assert.IsTrue(actual);
        Assert.AreEqual(5, SaveDataVersioning.ReadVersion(save));
    }

    private sealed class FutureSaveStorage : GameDataStorageBase
    {
        protected override bool NeedsPlatform => false;

        protected override string ReadRaw() =>
            new JObject { ["Version"] = SaveDataVersioning.CurrentVersion + 1, ["SaveId"] = "future" }.ToString();

        protected override bool WriteRaw(string raw) =>
            throw new InvalidOperationException("A newer save must never be overwritten.");
    }

    [Test]
    public void NewerSaveIsReadableButCannotBeOverwritten()
    {
        // Arrange
        IServerTime previous = PRUnitySDK.ServerTime;
        PRUnitySDK.ServerTime = new LocalServerTime();

        try
        {
            // Arrange
            var storage = new FutureSaveStorage();

            // Act
            var actual = storage.TryLoad();

            // Assert
            Assert.IsTrue(actual);
            Assert.IsTrue(storage.IsWriteBlocked);

            // Act
            storage.Save();

            // Assert
            Assert.IsFalse(storage.LastSaveWritten);
        }
        finally
        {
            PRUnitySDK.ServerTime = previous;
        }
    }

    [Test]
    public void ParseKeepsDatesAsWrittenAndDecimalsExact()
    {
        // Act
        JObject save = SaveDataVersioning.Parse("{\"SaveDate\":\"2026-09-26T16:14:04.401+07:00\",\"Score\":79228162514264337593543950.335}");

        // Assert
        Assert.AreEqual(JTokenType.String, save["SaveDate"].Type);
        Assert.AreEqual("2026-09-26T16:14:04.401+07:00", save["SaveDate"].Value<string>());
        Assert.AreEqual(79228162514264337593543950.335m, save["Score"].Value<decimal>());
    }
}
#endif
