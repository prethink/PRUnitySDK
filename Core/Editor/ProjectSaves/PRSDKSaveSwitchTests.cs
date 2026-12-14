#if PRSDK_TESTS
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

/// <summary>
/// Переключение сохранений площадок: подмена файлов, сбой копии, подмены и записи владельца, восстановление после аварии, <c>.meta</c>.
/// </summary>
/// <remarks>
/// Сбой — настоящая блокировка файла: открытый без общего доступа файл Windows не даёт ни прочитать, ни перезаписать.
/// </remarks>
public sealed class PRSDKSaveSwitchTests
{
    // Как GUID ассетов Unity: журнал с другим форматом восстановление не принимает.
    private const string A = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string B = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    private string folder;
    private string root;
    private Store first;
    private Store second;
    private PRSDKSaveSwitch saves;
    private string owner;
    private System.Func<string> readOwner;
    private System.Action<string> writeOwner;

    /// <summary>
    /// Площадка теста. Конструктор с параметрами: <see cref="PRSDKProjectSaves.Stores"/> берёт только площадки
    /// без параметров, и эта в настоящее переключение не попадает.
    /// </summary>
    private sealed class Store : IPRSDKEditorSaveStore
    {
        public Store(string platform, string file)
        {
            Platform = platform;
            File = file;
        }

        public string Platform { get; }
        public string File { get; }

        /// <summary>
        /// Сколько раз перечисляли файлы: проверка имён, копия, в папку проекта, на место, откат — по разу.
        /// </summary>
        public int Passes { get; private set; }

        /// <summary>
        /// Зовётся на каждом перечислении с его номером: так тест вмешивается в нужную стадию.
        /// </summary>
        public System.Action<int> OnPass { get; set; }

        public IEnumerable<string> Files
        {
            get
            {
                OnPass?.Invoke(++Passes);
                yield return File;
            }
        }
    }

    [SetUp]
    public void SetUp()
    {
        folder = Path.Combine(Path.GetTempPath(), "PRSDKSaveSwitchTests_" + Path.GetRandomFileName());
        root = Path.Combine(folder, "Saves");
        string live = Path.Combine(folder, "Live");
        Directory.CreateDirectory(live);
        first = new Store("First", Path.Combine(live, "first.json"));
        second = new Store("Second", Path.Combine(live, "second.json"));
        owner = A;
        readOwner = () => owner;
        writeOwner = value => owner = value;
        saves = new PRSDKSaveSwitch(root, new IPRSDKEditorSaveStore[] { first, second }, () => readOwner(), value => writeOwner(value));
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    [Test]
    public void Switch_MovesLiveFilesToOldProject_AndPutsNewProjectFiles()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");
        File.WriteAllText(second.File, "A2");
        WriteProject(B, first, "B1");
        WriteProject(B, second, "B2");

        // Act
        var actual = saves.TrySwitch(A, B, out string error);

        // Assert
        Assert.IsTrue(actual, error);

        Assert.AreEqual(B, owner);
        Assert.AreEqual("B1", File.ReadAllText(first.File));
        Assert.AreEqual("B2", File.ReadAllText(second.File));
        Assert.AreEqual("A1", ReadProject(A, first));
        Assert.AreEqual("A2", ReadProject(A, second));
        Assert.IsFalse(File.Exists(saves.JournalPath));
    }

    [Test]
    public void Switch_ToProjectWithoutSave_DeletesLiveFileAndMeta()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");
        File.WriteAllText(first.File + ".meta", "guid");

        // Act
        var actual = saves.TrySwitch(A, B, out string error);

        // Assert
        Assert.IsTrue(actual, error);

        Assert.IsFalse(File.Exists(first.File));
        Assert.IsFalse(File.Exists(first.File + ".meta"));
        Assert.AreEqual("A1", ReadProject(A, first));
    }

    [Test]
    public void BackupFailure_LeavesLiveFilesUntouched()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");
        File.WriteAllText(second.File, "A2");
        WriteProject(B, first, "B1");

        // Act
        // Второй файл не прочитать: копия не соберётся целиком.
        using (new FileStream(second.File, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.IsFalse(saves.TrySwitch(A, B, out _));

        // Assert
        Assert.AreEqual(A, owner);
        Assert.AreEqual("A1", File.ReadAllText(first.File));
        Assert.AreEqual("A2", File.ReadAllText(second.File));
        Assert.IsFalse(File.Exists(saves.JournalPath));
    }

    [Test]
    public void SwapFailure_RollsBackEveryStore()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");
        File.WriteAllText(second.File, "A2");
        WriteProject(B, first, "B1");
        WriteProject(B, second, "B2");

        // Act
        // Второй файл читается (копия собирается), но не перезаписывается: первая площадка уже подменена.
        using (new FileStream(second.File, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.IsFalse(saves.TrySwitch(A, B, out _));

        // Assert
        Assert.AreEqual(A, owner);
        Assert.AreEqual("A1", File.ReadAllText(first.File));
        Assert.AreEqual("A2", File.ReadAllText(second.File));
        Assert.IsFalse(File.Exists(saves.JournalPath));
    }

    [Test]
    public void OwnerWriteFailure_RollsBackFiles()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");
        File.WriteAllText(second.File, "A2");
        WriteProject(B, first, "B1");
        WriteProject(B, second, "B2");
        // Новый владелец не пишется вовсе, прежний — пишется.
        writeOwner = value => { if (value == B) throw new IOException("владелец занят"); owner = value; };

        // Act
        var actual = saves.TrySwitch(A, B, out string error);

        // Assert
        Assert.IsFalse(actual);

        StringAssert.Contains("владелец занят", error);
        Assert.AreEqual("A1", File.ReadAllText(first.File));
        Assert.AreEqual("A2", File.ReadAllText(second.File));
        Assert.AreEqual(A, owner);
        Assert.IsFalse(saves.HasUnfinished);
    }

    [Test]
    public void OwnerHalfWritten_RestoresFilesAndOwner()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");
        WriteProject(B, first, "B1");
        // Запись успела испортить владельца и упала.
        writeOwner = value => { if (value == B) { owner = "proj"; throw new IOException("оборвалось"); } owner = value; };

        // Act
        var actual = saves.TrySwitch(A, B, out _);

        // Assert
        Assert.IsFalse(actual);

        Assert.AreEqual("A1", File.ReadAllText(first.File));
        Assert.AreEqual(A, owner);
        Assert.IsFalse(saves.HasUnfinished);
    }

    [Test]
    public void OwnerWrittenThenFailure_CountsAsSwitched()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");
        WriteProject(B, first, "B1");
        // Владелец записан целиком, упало уже после: файлы и запись сходятся с B — переключение состоялось.
        writeOwner = value => { owner = value; throw new IOException("после записи"); };

        // Act
        var actual = saves.TrySwitch(A, B, out _);

        // Assert
        Assert.IsTrue(actual);

        Assert.AreEqual("B1", File.ReadAllText(first.File));
        Assert.AreEqual(B, owner);
        Assert.IsFalse(saves.HasUnfinished);
    }

    [Test]
    public void OwnerNotRestored_KeepsJournal_UntilRecover()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");
        WriteProject(B, first, "B1");
        // Запись владельца сломана целиком: испорчен и не возвращается.
        writeOwner = value => { owner = "proj"; throw new IOException("диск"); };

        // Act
        var actual = saves.TrySwitch(A, B, out string error);

        // Assert
        Assert.IsFalse(actual);

        StringAssert.Contains("Владелец не возвращён", error);
        Assert.AreEqual("A1", File.ReadAllText(first.File));
        Assert.IsTrue(saves.HasUnfinished);

        // Пока запись не починилась, восстановление тоже не заканчивается.
        Assert.AreEqual(PRSDKSaveSwitch.Recovery.Incomplete, saves.RecoverInterrupted());
        Assert.IsTrue(saves.HasUnfinished);

        // Act
        writeOwner = value => owner = value;

        // Assert
        Assert.AreEqual(PRSDKSaveSwitch.Recovery.RolledBack, saves.RecoverInterrupted());
        Assert.AreEqual(A, owner);
        Assert.AreEqual("A1", File.ReadAllText(first.File));
        Assert.IsFalse(saves.HasUnfinished);
    }

    [Test]
    public void RollbackStarted_RecoverDoesNotTrustNewOwner()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");
        WriteProject(B, first, "B1");
        // Владелец записан B, но проверочное чтение один раз падает; вернуть A не выходит.
        bool readFails = false;
        readOwner = () => { if (readFails) { readFails = false; throw new IOException("занят"); } return owner; };
        writeOwner = value => { if (value == A) throw new IOException("диск"); owner = value; readFails = true; };

        // Act
        var actual = saves.TrySwitch(A, B, out _);

        // Assert
        Assert.IsFalse(actual);

        // Файлы откатились, владелец остался B — журнал с отметкой отката.
        Assert.AreEqual("A1", File.ReadAllText(first.File));
        Assert.AreEqual(B, owner);
        Assert.IsTrue(saves.HasUnfinished);

        // Act
        // Владелец «куда» больше не довод: восстановление доводит откат, а не признаёт переключение.
        writeOwner = value => owner = value;

        // Assert
        Assert.AreEqual(PRSDKSaveSwitch.Recovery.RolledBack, saves.RecoverInterrupted());
        Assert.AreEqual(A, owner);
        Assert.AreEqual("A1", File.ReadAllText(first.File));
        Assert.IsFalse(saves.HasUnfinished);
    }

    [Test]
    public void CrashDuringRollback_RecoverFinishesRollback()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");
        WriteProject(B, first, "B1");

        // Act
        var actual = saves.TrySwitch(A, B, out _);

        // Assert
        Assert.IsTrue(actual);

        // Act
        // Авария посреди отката: файлы и владелец ещё от B, в журнале отметка.
        File.WriteAllLines(saves.JournalPath, new[] { A, B, "rollback" });

        // Assert
        Assert.AreEqual(PRSDKSaveSwitch.Recovery.RolledBack, saves.RecoverInterrupted());

        Assert.AreEqual("A1", File.ReadAllText(first.File));
        Assert.AreEqual(A, owner);
        Assert.IsFalse(saves.HasUnfinished);
    }

    [Test]
    public void RollbackMarkFailure_LeavesFilesForRecovery()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");
        WriteProject(B, first, "B1");
        FileStream journalLock = null;
        // Запись владельца портит его и падает, а журнал в этот момент не дописать — отметку отката не поставить.
        writeOwner = value =>
        {
            owner = "proj";
            journalLock = new FileStream(saves.JournalPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            throw new IOException("оборвалось");
        };

        try
        {
            Assert.IsFalse(saves.TrySwitch(A, B, out string error));
            StringAssert.Contains("отметка отката", error);
        }
        finally { journalLock?.Dispose(); }

        // Без отметки откат не начат: файлы от B, журнал без отметки.

        // Act
        var actual = File.ReadAllText(first.File);

        // Assert
        Assert.AreEqual("B1", actual);
        Assert.IsTrue(saves.HasUnfinished);

        // Act
        // Владелец не «куда» — восстановление откатывает.
        writeOwner = value => owner = value;

        // Assert
        Assert.AreEqual(PRSDKSaveSwitch.Recovery.RolledBack, saves.RecoverInterrupted());
        Assert.AreEqual("A1", File.ReadAllText(first.File));
        Assert.AreEqual(A, owner);
    }

    [Test]
    public void DamagedJournal_RecoverTouchesNothing()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");
        WriteProject(B, first, "B1");

        // Act
        var actual = saves.TrySwitch(A, B, out _);

        // Assert
        Assert.IsTrue(actual);

        // Act
        // Журнал без «куда»: из него нельзя понять ни владельца, ни направления.
        File.WriteAllLines(saves.JournalPath, new[] { "proj" });

        // Assert
        Assert.AreEqual(PRSDKSaveSwitch.Recovery.Unreadable, saves.RecoverInterrupted());

        Assert.AreEqual("B1", File.ReadAllText(first.File));
        Assert.AreEqual(B, owner);
        Assert.IsTrue(saves.HasUnfinished);
    }

    [Test]
    public void Journal_WithTruncatedGuid_DoesNotRecover()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");
        WriteProject(B, first, "B1");

        // Act
        var actual = saves.TrySwitch(A, B, out _);

        // Assert
        Assert.IsTrue(actual);

        // Act
        // «Откуда» обрезан: откат записал бы обрывок владельцем.
        File.WriteAllLines(saves.JournalPath, new[] { A.Substring(0, 8), B });
        owner = A;

        // Assert
        Assert.AreEqual(PRSDKSaveSwitch.Recovery.Unreadable, saves.RecoverInterrupted());

        Assert.AreEqual("B1", File.ReadAllText(first.File));
        Assert.AreEqual(A, owner);
        Assert.IsTrue(saves.HasUnfinished);
    }

    [Test]
    public void LostBackup_RecoverKeepsLiveFiles()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");
        WriteProject(B, first, "B1");

        // Act
        var actual = saves.TrySwitch(A, B, out _);

        // Assert
        Assert.IsTrue(actual);

        // Act
        File.WriteAllLines(saves.JournalPath, new[] { A, B });
        owner = A;
        // Копию потеряли (перенос проекта без неё): «не было файла» от этого не отличить — файл не трогаем.
        Directory.Delete(Path.Combine(root, "Backup"), recursive: true);

        // Assert
        Assert.AreEqual(PRSDKSaveSwitch.Recovery.Incomplete, saves.RecoverInterrupted());

        Assert.AreEqual("B1", File.ReadAllText(first.File));
        Assert.IsTrue(saves.HasUnfinished);
    }

    [Test]
    public void AbsentInBackup_RollBackDeletesFile()
    {
        // Arrange
        // До переключения файла не было: откат его убирает, а не считает копию потерянной.
        WriteProject(B, first, "B1");

        // Act
        var actual = saves.TrySwitch(A, B, out _);

        // Assert
        Assert.IsTrue(actual);

        // Act
        File.WriteAllLines(saves.JournalPath, new[] { A, B });
        owner = A;

        // Assert
        Assert.AreEqual(PRSDKSaveSwitch.Recovery.RolledBack, saves.RecoverInterrupted());

        Assert.IsFalse(File.Exists(first.File));
        Assert.IsFalse(saves.HasUnfinished);
    }

    [Test]
    public void Switch_WithUnfinishedJournal_Refuses()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");
        WriteProject(B, first, "B1");

        // Act
        var actual = saves.TrySwitch(A, B, out _);

        // Assert
        Assert.IsTrue(actual);

        // Act
        File.WriteAllLines(saves.JournalPath, new[] { A, B });
        string backup = File.ReadAllText(Path.Combine(root, "Backup", first.Platform, "first.json"));

        var actual2 = saves.TrySwitch(B, A, out string error);

        // Assert
        Assert.IsFalse(actual2);

        StringAssert.Contains("не доведено", error);
        Assert.AreEqual(backup, File.ReadAllText(Path.Combine(root, "Backup", first.Platform, "first.json")));
        Assert.AreEqual("B1", File.ReadAllText(first.File));
    }

    [Test]
    public void SameFileNameInOnePlatform_Refuses()
    {
        // Arrange
        // Тот же «save.json» из другой папки той же площадки: в копии и в папке проекта он лёг бы поверх первого.
        string otherDir = Path.Combine(folder, "Other");
        Directory.CreateDirectory(otherDir);
        var twin = new Store(first.Platform, Path.Combine(otherDir, Path.GetFileName(first.File)));
        var clashing = new PRSDKSaveSwitch(root, new IPRSDKEditorSaveStore[] { first, twin }, () => owner, value => owner = value);
        File.WriteAllText(first.File, "A1");
        File.WriteAllText(twin.File, "A1-other");

        // Act
        var actual = clashing.TrySwitch(A, B, out string error);

        // Assert
        Assert.IsFalse(actual);

        StringAssert.Contains("одним именем", error);
        Assert.AreEqual("A1", File.ReadAllText(first.File));
        Assert.AreEqual("A1-other", File.ReadAllText(twin.File));
        Assert.AreEqual(A, owner);
        Assert.IsFalse(clashing.HasUnfinished);
    }

    [Test]
    public void LockedJournal_RecoverTouchesNothing()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");
        WriteProject(B, first, "B1");

        // Act
        var actual = saves.TrySwitch(A, B, out _);

        // Assert
        Assert.IsTrue(actual);

        // Act
        File.WriteAllLines(saves.JournalPath, new[] { A, B });
        owner = A;

        using (new FileStream(saves.JournalPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.AreEqual(PRSDKSaveSwitch.Recovery.Unreadable, saves.RecoverInterrupted());

        // Assert
        Assert.AreEqual("B1", File.ReadAllText(first.File));
        Assert.AreEqual(A, owner);
        Assert.IsTrue(saves.HasUnfinished);
    }

    [Test]
    public void JournalWriteFailure_LeavesNoJournal()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");
        WriteProject(B, first, "B1");
        Directory.CreateDirectory(root);

        // Act
        // Временный файл журнала занят: журнал не появляется вовсе, а не появляется наполовину.
        using (new FileStream(saves.JournalPath + ".new", FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            Assert.IsFalse(saves.TrySwitch(A, B, out _));

        // Assert
        Assert.IsFalse(saves.HasUnfinished);
        Assert.AreEqual("A1", File.ReadAllText(first.File));
        Assert.AreEqual(A, owner);
    }

    [Test]
    public void SwapFailure_RestoresDeletedMeta()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");
        File.WriteAllText(first.File + ".meta", "guid");
        File.WriteAllText(second.File, "A2");
        WriteProject(B, second, "B2");

        // У B нет первого сохранения — первый файл с .meta удаляется; второй не перезаписать — откат.
        using (new FileStream(second.File, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.IsFalse(saves.TrySwitch(A, B, out _));

        // Act
        var actual = File.ReadAllText(first.File);

        // Assert
        Assert.AreEqual("A1", actual);
        Assert.AreEqual("guid", File.ReadAllText(first.File + ".meta"));
    }

    [Test]
    public void Recover_WithJournalAndOldOwner_RestoresFilesFromBackup()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");
        File.WriteAllText(second.File, "A2");
        WriteProject(B, first, "B1");
        WriteProject(B, second, "B2");
        // Авария до записи владельца: файлы подменены, журнал остался, владелец прежний.

        // Act
        var actual = saves.TrySwitch(A, B, out _);

        // Assert
        Assert.IsTrue(actual);

        // Act
        File.WriteAllLines(saves.JournalPath, new[] { A, B });

        owner = A;
        PRSDKSaveSwitch.Recovery result = saves.RecoverInterrupted();

        // Assert
        Assert.AreEqual(PRSDKSaveSwitch.Recovery.RolledBack, result);
        Assert.AreEqual(A, owner);
        Assert.AreEqual("A1", File.ReadAllText(first.File));
        Assert.AreEqual("A2", File.ReadAllText(second.File));
        Assert.IsFalse(File.Exists(saves.JournalPath));
    }

    [Test]
    public void Recover_WhenOwnerAlreadyNew_KeepsFiles()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");
        WriteProject(B, first, "B1");

        // Act
        var actual = saves.TrySwitch(A, B, out _);

        // Assert
        Assert.IsTrue(actual);

        // Act
        // Авария после записи владельца, до удаления журнала.
        File.WriteAllLines(saves.JournalPath, new[] { A, B });

        owner = B;
        PRSDKSaveSwitch.Recovery result = saves.RecoverInterrupted();

        // Assert
        Assert.AreEqual(PRSDKSaveSwitch.Recovery.Completed, result);
        Assert.AreEqual(B, owner);
        Assert.AreEqual("B1", File.ReadAllText(first.File));
        Assert.IsFalse(File.Exists(saves.JournalPath));
    }

    [Test]
    public void Recover_WithoutJournal_DoesNothing()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");

        // Act
        PRSDKSaveSwitch.Recovery result = saves.RecoverInterrupted();

        // Assert
        Assert.AreEqual(PRSDKSaveSwitch.Recovery.None, result);
        Assert.AreEqual(A, owner);
        Assert.AreEqual("A1", File.ReadAllText(first.File));
    }

    [Test]
    public void SecondSwitch_ReplacesBackupWhole()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");
        WriteProject(B, first, "B1");

        // Act
        var actual = saves.TrySwitch(A, B, out _);

        // Assert
        Assert.IsTrue(actual);

        // Act
        var actual2 = saves.TrySwitch(B, A, out _);

        // Assert
        Assert.IsTrue(actual2);

        Assert.AreEqual("A1", File.ReadAllText(first.File));
        Assert.IsFalse(Directory.Exists(Path.Combine(root, "Backup.new")));
        Assert.IsFalse(Directory.Exists(Path.Combine(root, "Backup.old")));
        Assert.AreEqual("B1", File.ReadAllText(Path.Combine(root, "Backup", first.Platform, "first.json")));
    }

    [Test]
    public void IncompleteRollBack_KeepsJournal()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");
        File.WriteAllText(second.File, "A2");
        WriteProject(B, first, "B1");
        WriteProject(B, second, "B2");
        FileStream firstLock = null;
        // Откат — пятое перечисление: в этот момент первый файл держит кто-то другой.
        first.OnPass = pass => { if (pass == 5) firstLock = new FileStream(first.File, FileMode.Open, FileAccess.Read, FileShare.None); };

        // Act
        try
        {
            using (new FileStream(second.File, FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.IsFalse(saves.TrySwitch(A, B, out _));
        }
        finally { firstLock?.Dispose(); }

        // Assert
        Assert.IsTrue(saves.HasUnfinished);
        Assert.AreEqual(A, owner);

        // Act
        // Отпустили файл — восстановление при следующем запуске доводит откат.
        PRSDKSaveSwitch.Recovery result = saves.RecoverInterrupted();

        // Assert
        Assert.AreEqual(PRSDKSaveSwitch.Recovery.RolledBack, result);
        Assert.AreEqual(A, owner);
        Assert.AreEqual("A1", File.ReadAllText(first.File));
        Assert.IsFalse(saves.HasUnfinished);
    }

    [Test]
    public void Recover_WhenFileStillLocked_KeepsJournal()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");
        WriteProject(B, first, "B1");

        // Act
        var actual = saves.TrySwitch(A, B, out _);

        // Assert
        Assert.IsTrue(actual);

        // Act
        File.WriteAllLines(saves.JournalPath, new[] { A, B });

        using (new FileStream(first.File, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            // Arrange
            owner = A;

            // Act
            PRSDKSaveSwitch.Recovery result = saves.RecoverInterrupted();

            // Assert
            Assert.AreEqual(PRSDKSaveSwitch.Recovery.Incomplete, result);
            Assert.AreEqual(A, owner);
        }

        // Assert
        Assert.IsTrue(saves.HasUnfinished);
    }

    [Test]
    public void Meta_TravelsWithProjectSave()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");
        File.WriteAllText(first.File + ".meta", "guidA");

        // У B сохранения нет: файл и .meta уходят, а .meta остаётся у сохранения A.

        // Act
        var actual = saves.TrySwitch(A, B, out _);

        // Assert
        Assert.IsTrue(actual);
        Assert.IsFalse(File.Exists(first.File + ".meta"));

        // Act
        var actual2 = saves.TrySwitch(B, A, out _);

        // Assert
        Assert.IsTrue(actual2);

        Assert.AreEqual("A1", File.ReadAllText(first.File));
        Assert.AreEqual("guidA", File.ReadAllText(first.File + ".meta"));
    }

    [Test]
    public void Switch_ToSaveWithoutMeta_RemovesForeignMeta()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");
        File.WriteAllText(first.File + ".meta", "guidA");
        WriteProject(B, first, "B1");

        // Act
        var actual = saves.TrySwitch(A, B, out _);

        // Assert
        Assert.IsTrue(actual);

        Assert.AreEqual("B1", File.ReadAllText(first.File));
        Assert.IsFalse(File.Exists(first.File + ".meta"));
        Assert.AreEqual("guidA", File.ReadAllText(Path.Combine(saves.GetFolder(A, first.Platform), "first.json.meta")));
    }

    [Test]
    public void RollBack_ToSaveWithoutMeta_RemovesForeignMeta()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");
        File.WriteAllText(second.File, "A2");
        WriteProject(B, first, "B1");
        File.WriteAllText(Path.Combine(saves.GetFolder(B, first.Platform), "first.json.meta"), "guidB");
        WriteProject(B, second, "B2");

        // Первый файл получает .meta от B, второй не перезаписать — откат к A, у которого .meta не было.
        using (new FileStream(second.File, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.IsFalse(saves.TrySwitch(A, B, out _));

        // Act
        var actual = File.ReadAllText(first.File);

        // Assert
        Assert.AreEqual("A1", actual);
        Assert.IsFalse(File.Exists(first.File + ".meta"));
        Assert.IsFalse(saves.HasUnfinished);
    }

    [Test]
    public void Switch_FromNotGuidOwner_TouchesNothing()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");

        // Испорченный Owner.txt: путь вместо GUID увёл бы копию файлов за пределы папки сохранений.

        // Act
        var actual = saves.TrySwitch("../..", B, out string error);

        // Assert
        Assert.IsFalse(actual);

        StringAssert.Contains("GUID", error);
        Assert.AreEqual("A1", File.ReadAllText(first.File));
        Assert.IsFalse(saves.HasUnfinished);
        Assert.IsFalse(Directory.Exists(root));
    }

    [Test]
    public void JournalNotDeleted_SwitchStillSucceeds_RecoverCompletes()
    {
        // Arrange
        File.WriteAllText(first.File, "A1");
        WriteProject(B, first, "B1");
        // Журнал держат, пока пишется владелец: удалить его после записи не выйдет.
        FileStream journal = null;
        writeOwner = value =>
        {
            owner = value;
            journal ??= new FileStream(saves.JournalPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        };

        // Act
        try
        {
            Assert.IsTrue(saves.TrySwitch(A, B, out string error));
            StringAssert.Contains("не удалён", error);
            Assert.AreEqual(B, owner);
            Assert.AreEqual("B1", File.ReadAllText(first.File));
            Assert.IsTrue(saves.HasUnfinished);

            // Пока журнал держат, восстановление не заканчивается, но и файлы не трогает.
            Assert.AreEqual(PRSDKSaveSwitch.Recovery.Incomplete, saves.RecoverInterrupted());
            Assert.AreEqual("B1", File.ReadAllText(first.File));
        }
        finally
        {
            journal?.Dispose();
        }

        // Assert
        Assert.AreEqual(PRSDKSaveSwitch.Recovery.Completed, saves.RecoverInterrupted());
        Assert.AreEqual(B, owner);
        Assert.AreEqual("B1", File.ReadAllText(first.File));
        Assert.IsFalse(saves.HasUnfinished);
    }

    private void WriteProject(string project, Store store, string text)
    {
        string path = saves.GetFolder(project, store.Platform);
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, Path.GetFileName(store.File)), text);
    }

    private string ReadProject(string project, Store store) =>
        File.ReadAllText(Path.Combine(saves.GetFolder(project, store.Platform), Path.GetFileName(store.File)));
}
#endif
