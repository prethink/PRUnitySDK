#if PRSDK_TESTS
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Стек камер: закрытая камера уходит из стека целиком и не возвращается при восстановлении.
/// </summary>
public class CameraTrackerStackTests
{
    private readonly List<Object> created = new();

    private CameraTracker tracker;
    private CameraTracker previous;

    [SetUp]
    public void SetUp()
    {
        // Свой экземпляр, а не прежний: проверка не трогает стек живой игры. Контроллер обращается
        // к CameraTracker.Instance, поэтому экземпляр подставляется на время проверки.
        previous = CameraTracker.Instance;
        tracker = new CameraTracker();
        CameraTracker.Override(tracker);
    }

    [TearDown]
    public void TearDown()
    {
        CameraTracker.Override(previous);

        // Объекты из закрытой дополнительной сцены уже уничтожены вместе с ней.
        foreach (Object item in created)
        {
            if (item != null)
                Object.DestroyImmediate(item);
        }

        created.Clear();
    }

    [Test]
    public void RemoveFromStack_CameraPushedTwiceAroundAnother_LeavesOnlyTheOther()
    {
        // Arrange
        CameraControllerBase first = Create("First");
        CameraControllerBase second = Create("Second");

        // A → B → снова A: например, крупный план открыли, сверху показали другую камеру и вернулись к нему.
        tracker.Push(first);
        tracker.Push(second);
        tracker.Push(first);

        // Act
        tracker.RemoveFromStack(first);

        // Assert
        Assert.AreSame(second, tracker.Peek());
        Assert.AreEqual(1, tracker.Count, "Закрытая камера не должна остаться в стеке под другой.");
    }

    [Test]
    public void Push_SameCameraAgain_DoesNotGrowStack()
    {
        // Arrange
        CameraControllerBase first = Create("First");
        CameraControllerBase second = Create("Second");

        // Act
        for (int i = 0; i < 3; i++)
        {
            tracker.Push(first);
            tracker.Push(second);
        }

        // Assert
        Assert.AreEqual(2, tracker.Count);
        Assert.AreSame(second, tracker.Peek());
    }

    [Test]
    public void Push_CameraAlreadyBelow_MovesItToTop()
    {
        // Arrange
        CameraControllerBase first = Create("First");
        CameraControllerBase second = Create("Second");

        tracker.Push(first);
        tracker.Push(second);
        tracker.Push(first);

        // Act
        tracker.RemoveFromStack(first);
        tracker.RemoveFromStack(second);

        // Assert
        Assert.IsTrue(tracker.IsEmptyStack());
    }

    [Test]
    public void DestroyingCurrentController_RestoresPlayerCamerasAndClearsCurrent()
    {
        // Arrange
        CameraControllerTestDouble focus = Create("Focus");
        var camera = new GameObject("CameraTrackerStackTests_Camera").AddComponent<Camera>();
        created.Add(camera.gameObject);

        // Крупный план включён: он текущий, камеры игрока спрятаны.
        tracker.Push(focus);
        MakeCurrent(focus, camera);
        tracker.HidePlayerCameras();

        // Act
        focus.DestroyForTest();

        // Assert
        Assert.IsFalse(tracker.IsMainCameraActive, "После уничтожения текущей камеры должны вернуться камеры игрока.");
        Assert.IsTrue(tracker.IsEmptyStack());
        Assert.IsNull(tracker.Current, "Трекер не должен считать текущей камеру уничтоженного контроллера.");
        Assert.IsFalse(focus.IsCurrent);
    }

    [Test]
    public void DestroyingNotCurrentController_LeavesStackAndCameras()
    {
        // Arrange
        CameraControllerTestDouble below = Create("Below");
        CameraControllerTestDouble top = Create("Top");

        tracker.Push(below);
        tracker.Push(top);
        tracker.HidePlayerCameras();

        // Act
        below.DestroyForTest();

        // Assert
        Assert.AreSame(top, tracker.Peek());
        Assert.AreEqual(1, tracker.Count);
        Assert.IsTrue(tracker.IsMainCameraActive, "Уничтожение не текущей камеры ничего не переключает.");
    }

    [Test]
    public void DestroyingCurrentAboveAnother_RestoresTheOne()
    {
        // Arrange
        Camera camera = SetSceneCamera();
        CameraControllerTestDouble below = Create("Below");
        CameraControllerTestDouble above = Create("Above");

        // A → B: B текущий поверх A.
        tracker.Push(below);
        tracker.Push(above);
        MakeCurrent(above, camera);

        // Act
        above.DestroyForTest();

        // Assert
        Assert.AreSame(below, tracker.Peek());
        Assert.AreEqual(1, tracker.Count);
        Assert.IsTrue(below.IsCurrent, "После уничтожения верхней текущей должна стать нижняя.");
        Assert.IsFalse(above.IsCurrent);
        Assert.AreSame(camera, tracker.Current);
        Assert.IsTrue(tracker.IsMainCameraActive);
    }

    [Test]
    public void DestroyingCurrentWithoutRestore_ClearsCurrentOnly()
    {
        // Arrange
        Camera camera = SetSceneCamera();
        CameraControllerTestDouble below = Create("Below");
        CameraControllerTestDouble above = Create("Above");

        tracker.Push(below);
        tracker.Push(above);
        MakeCurrent(above, camera);
        tracker.HidePlayerCameras();

        // Выход из игры или выгрузка сцены: переключаться не на кого, но и держать уходящего нельзя.
        above.RestoreOnDestroyOverride = false;

        // Act
        above.DestroyForTest();

        // Assert
        Assert.IsNull(tracker.Current, "Трекер не должен держать камеру уходящего контроллера.");
        Assert.IsFalse(below.IsCurrent, "Без восстановления нижняя не включается.");
        Assert.AreSame(below, tracker.Peek());
        Assert.IsTrue(tracker.IsMainCameraActive, "Без восстановления камеры не переключаются.");
    }

    [Test]
    public void DestroyingController_WithoutTracker_DoesNotCreateOne()
    {
        // Arrange
        CameraControllerTestDouble controller = Create("Lonely");
        CameraTracker.Override(null);

        controller.DestroyForTest();

        // Act
        var actual = CameraTracker.TryGetInstance(out _);

        // Assert
        Assert.IsFalse(actual, "Уничтожение не должно поднимать трекер заново.");
    }

    [Test]
    public void RestoreSurvivingCamera_SkipsControllersOfUnloadingScene()
    {
        // Arrange
        SetSceneCamera();
        CameraControllerTestDouble survivor = Create("Survivor");
        // Отдельная сцена: Test Runner работает в несохранённой, и дополнительную к ней не создать.
        Scene leaving = EditorSceneManager.NewPreviewScene();

        try
        {
            // Arrange
            CameraControllerTestDouble neighbour = Create("Neighbour");
            SceneManager.MoveGameObjectToScene(neighbour.gameObject, leaving);

            // Выжившая (как PlayerCamerasStack в DontDestroyOnLoad) внизу, сосед из уходящей сцены над ней.
            tracker.Push(survivor);
            tracker.Push(neighbour);

            // Act
            tracker.RestoreSurvivingCamera(leaving);

            // Assert
            Assert.IsTrue(survivor.IsCurrent, "Включиться должна камера, пережившая выгрузку.");
            Assert.IsFalse(neighbour.IsCurrent, "Контроллер уходящей сцены включать нельзя.");
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(leaving);
        }
    }

    [Test]
    public void RestoreSurvivingCamera_NoSurvivor_ShowsPlayerCamerasAndClearsCurrent()
    {
        // Arrange
        Camera camera = SetSceneCamera();
        // Отдельная сцена: Test Runner работает в несохранённой, и дополнительную к ней не создать.
        Scene leaving = EditorSceneManager.NewPreviewScene();

        try
        {
            // Arrange
            CameraControllerTestDouble neighbour = Create("Neighbour");
            SceneManager.MoveGameObjectToScene(neighbour.gameObject, leaving);
            tracker.Push(neighbour);
            MakeCurrent(neighbour, camera);
            tracker.HidePlayerCameras();

            // Act
            tracker.RestoreSurvivingCamera(leaving);

            // Assert
            Assert.IsFalse(tracker.IsMainCameraActive, "Без переживших камер возвращаются камеры игрока.");
            Assert.IsNull(tracker.Current);
            Assert.IsFalse(neighbour.IsCurrent);
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(leaving);
        }
    }

    /// <summary>
    /// Камера сцены для трекера: восстановление включает именно её.
    /// </summary>
    private Camera SetSceneCamera()
    {
        var camera = new GameObject("CameraTrackerStackTests_SceneCamera").AddComponent<Camera>();
        created.Add(camera.gameObject);

        // SetMainCamera внутренний, как и SetCurrent: тестовая сборка его не видит.
        typeof(CameraTracker).GetProperty(nameof(CameraTracker.MainCamera))
            .GetSetMethod(nonPublic: true)
            .Invoke(tracker, new object[] { camera });

        return camera;
    }

    /// <summary>
    /// Делает контроллер текущим так же, как <c>SetMain</c>, но без камеры сцены и событий.
    /// </summary>
    private void MakeCurrent(CameraControllerBase controller, Camera camera)
    {
        // SetCurrent трекера внутренний: тестовая сборка его не видит.
        typeof(CameraTracker)
            .GetMethod("SetCurrent", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(tracker, new object[] { controller, camera });
    }

    private CameraControllerTestDouble Create(string name)
    {
        var gameObject = new GameObject("CameraTrackerStackTests_" + name);
        gameObject.SetActive(false);
        created.Add(gameObject);

        return gameObject.AddComponent<CameraControllerTestDouble>();
    }
}
#endif
