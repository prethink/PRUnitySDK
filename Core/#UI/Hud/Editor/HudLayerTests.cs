#if PRSDK_TESTS
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Слои HUD живут независимо, но подчиняются общему переключателю видимости.
/// </summary>
public class HudLayerTests
{
    private const int Main = HudTracker.MainLayer;
    private const int CutScene = HudTracker.CutSceneLayer;
    private const int Fishing = 7;

    private sealed class Element : IHudElement
    {
        public readonly List<bool> Changes = new();
        public Action<bool> OnChange;

        public void SetHudVisible(bool isVisible)
        {
            Changes.Add(isVisible);
            OnChange?.Invoke(isVisible);
        }
    }

    private sealed class VisibilityListener : IHudVisibilityEvent
    {
        public readonly List<bool> Changes = new();

        public void OnHudVisibilityChanged(HudVisibilityEventArgs args) => Changes.Add(args.IsVisible);
    }

    [Test]
    public void Register_LegacyMainVisible_OtherLayersStartHidden()
    {
        // Arrange
        var hud = new HudTracker();
        var main = new Element();
        var overlay = new Element();

        // Assert
        Assert.AreEqual(0, Main);
        Assert.AreEqual(1, CutScene);

        // Act
        var actual = hud.Register(main);

        // Assert
        Assert.IsTrue(actual);

        // Act
        var actual2 = hud.Register(overlay, CutScene);

        // Assert
        Assert.IsTrue(actual2);

        // Act
        var actual3 = hud.Register(main, Fishing);

        // Assert
        Assert.IsFalse(actual3);
        Assert.IsFalse(hud.IsLayerVisible(Fishing));
        CollectionAssert.AreEqual(new[] { true }, main.Changes);
        CollectionAssert.AreEqual(new[] { false }, overlay.Changes);
    }

    [Test]
    public void MainAndCutScene_CanBeVisibleTogether_OrSeparately()
    {
        // Arrange
        var hud = new HudTracker();
        var main = new Element();
        var overlay = new Element();
        hud.Register(main);
        hud.Register(overlay, CutScene);

        // Act
        hud.SetLayerVisible(CutScene, true);

        // Assert
        Assert.IsTrue(hud.IsLayerVisible(Main));
        Assert.IsTrue(hud.IsLayerVisible(CutScene));

        // Act
        hud.SetLayerVisible(Main, false);

        // Assert
        Assert.IsTrue(hud.IsVisible);
        Assert.IsTrue(hud.IsLayerVisible(CutScene));

        // Act
        hud.SetLayerVisible(Main, true);
        hud.SetLayerVisible(CutScene, false);

        // Assert
        CollectionAssert.AreEqual(new[] { true, false, true }, main.Changes);
        CollectionAssert.AreEqual(new[] { false, true, false }, overlay.Changes);
    }

    [Test]
    public void LayerOwners_HideWins_UntilLastBlockerReleases()
    {
        // Arrange
        var hud = new HudTracker();
        var a = new object();
        var b = new object();
        var c = new object();
        hud.ShowLayer(Fishing, a);
        hud.ShowLayer(Fishing, b);
        hud.ShowLayer(Fishing, b);

        // Act
        hud.HideLayer(Fishing, a);
        hud.HideLayer(Fishing, c);

        // Assert
        Assert.IsFalse(hud.IsLayerVisible(Fishing));

        // Act
        hud.ReleaseLayer(Fishing, a);

        // Assert
        Assert.IsFalse(hud.IsLayerVisible(Fishing));

        // Act
        hud.ReleaseLayer(Fishing, c);

        // Assert
        Assert.IsTrue(hud.IsLayerVisible(Fishing));

        // Act
        hud.ReleaseLayer(Fishing, b);

        // Assert
        Assert.IsFalse(hud.IsLayerVisible(Fishing));
    }

    [Test]
    public void ReleaseLayer_OnlyTouchesOneLayer_AndPreservesItsBaseVisibility()
    {
        // Arrange
        var hud = new HudTracker();
        var owner = new object();
        hud.SetLayerVisible(CutScene, true);
        hud.HideLayer(CutScene, owner);
        hud.ShowLayer(Fishing, owner);
        hud.HideLayer(Main, owner);

        // Act
        hud.ReleaseLayer(CutScene, owner);

        // Assert
        Assert.IsTrue(hud.IsLayerVisible(CutScene));
        Assert.IsTrue(hud.IsLayerVisible(Fishing));
        Assert.IsFalse(hud.IsLayerVisible(Main));

        // Act
        hud.ReleaseLayer(Main, owner);

        // Assert
        Assert.IsTrue(hud.IsLayerVisible(Main));
    }

    [Test]
    public void GlobalHide_RestoresCurrentLayers_NotSnapshotBeforeHide()
    {
        // Arrange
        var hud = new HudTracker();
        var menu = new object();
        var dialog = new object();
        var fishing = new Element();
        var main = new Element();
        hud.Register(main);
        hud.Hide(menu);
        hud.Hide(dialog);
        hud.ShowLayer(Fishing, menu);
        hud.HideLayer(Main, menu);
        hud.Register(fishing, Fishing);

        // Act
        hud.Release(menu);

        // Assert
        Assert.IsFalse(hud.IsLayerVisible(Fishing));
        Assert.IsTrue(hud.IsHiddenBy(dialog));

        // Act
        hud.SetVisible(false);
        hud.ReleaseAll();

        // Assert
        Assert.IsFalse(hud.IsVisible);

        // Act
        hud.SetVisible(true);

        // Assert
        Assert.IsFalse(hud.IsLayerVisible(Main));
        CollectionAssert.AreEqual(new[] { true, false }, main.Changes);
        CollectionAssert.AreEqual(new[] { false, true }, fishing.Changes);
    }

    [Test]
    public void LegacyVisibilityEvent_OnlyFiresWhenGlobalGateChanges()
    {
        // Arrange
        var hud = new HudTracker();
        var listener = new VisibilityListener();
        IServerTime previous = PRUnitySDK.ServerTime;
        try
        {
            // Arrange
            PRUnitySDK.ServerTime ??= new LocalServerTime();
            EventBus.Subscribe(listener);
            hud.SetLayerVisible(Main, false);
            hud.SetLayerVisible(Fishing, true);
            hud.Hide(listener);
            hud.SetVisible(false);
            hud.Release(listener);

            // Act
            hud.SetVisible(true);

            // Assert
            CollectionAssert.AreEqual(new[] { false, true }, listener.Changes);
        }
        finally
        {
            EventBus.Unsubscribe(listener);
            PRUnitySDK.ServerTime = previous;
        }
    }

    [Test]
    public void MoveElement_ReappliesVisibility_AndUnregisterDropsCachedState()
    {
        // Arrange
        var hud = new HudTracker();
        var element = new Element();

        // Act
        var actual = hud.SetElementLayer(element, Fishing);

        // Assert
        Assert.IsFalse(actual);

        // Act
        hud.Register(element);
        var actual2 = hud.SetElementLayer(element, Fishing);

        // Assert
        Assert.IsTrue(actual2);

        // Act
        var actual3 = hud.SetElementLayer(element, Fishing);

        // Assert
        Assert.IsFalse(actual3);

        // Act
        hud.SetLayerVisible(Fishing, true);
        var actual4 = hud.Unregister(element);

        // Assert
        Assert.IsTrue(actual4);

        // Act
        hud.SetLayerVisible(Fishing, false);
        var actual5 = hud.Register(element);

        // Assert
        Assert.IsTrue(actual5);
        CollectionAssert.AreEqual(new[] { true, false, true, true }, element.Changes);
    }

    [Test]
    public void ReentrantChange_UpdatesEarlierElement_AndSkipsRemovedElement()
    {
        // Arrange
        var hud = new HudTracker();
        var overlay = new Element();
        var main = new Element();
        var removed = new Element();
        var added = new Element();
        hud.Register(overlay, Fishing);
        hud.Register(main);
        hud.Register(removed);
        main.OnChange = visible =>
        {
            if (visible)
                return;
            hud.Unregister(removed);
            hud.ShowLayer(Fishing, main);
            hud.Register(added, Fishing);
        };

        // Act
        hud.HideLayer(Main, main);

        // Assert
        CollectionAssert.AreEqual(new[] { false, true }, overlay.Changes);
        CollectionAssert.AreEqual(new[] { true }, removed.Changes);
        CollectionAssert.AreEqual(new[] { true }, added.Changes);
    }

    [Test]
    public void DestroyedUnityOwner_NextApplyPrunesGlobalAndLayerRequests()
    {
        // Arrange
        var hud = new HudTracker();
        // Не создаём GameObject в открытой сцене.
        var owner = new Texture2D(1, 1);
        try
        {
            hud.HideLayer(Main, owner);
            hud.ShowLayer(Fishing, owner);
            hud.Hide(owner);
        }
        finally
        {
            Object.DestroyImmediate(owner);
        }

        // Act
        hud.SetLayerVisible(CutScene, true);

        // Assert
        Assert.IsTrue(hud.IsVisible);
        Assert.IsTrue(hud.IsLayerVisible(Main));
        Assert.IsFalse(hud.IsLayerVisible(Fishing));
        Assert.IsTrue(hud.IsLayerVisible(CutScene));
    }
}
#endif
