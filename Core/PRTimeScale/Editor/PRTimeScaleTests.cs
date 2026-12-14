#if PRSDK_TESTS
using System.Collections.Generic;
using NUnit.Framework;

/// <summary>
/// Слои времени флагами: кого модификатор задевает, как масштабы перемножаются и что сообщает событие.
/// </summary>
public class PRTimeScaleTests
{
    private PRTimeScale previous;
    private PRTimeScale timeScale;
    private Listener listener;

    [SetUp]
    public void SetUp()
    {
        previous = PRTimeScale.Instance;
        timeScale = new PRTimeScale();
        timeScale.SingletonInitialize();
        PRTimeScale.Override(timeScale);

        listener = new Listener();
        EventBus.Subscribe(listener);
    }

    [TearDown]
    public void TearDown()
    {
        EventBus.Unsubscribe(listener);
        EventBus.Unsubscribe(timeScale);
        PRTimeScale.Override(previous);
    }

    [Test]
    public void Kronos_SlowsWorldAndEnemies_NotPlayerOrUi()
    {
        // Arrange
        timeScale.AddModifier(0.3f, TimeLayer.Global, TimeLayer.Player | TimeLayer.UI);

        // Act
        var actual = timeScale.GetWorldTimeScale();

        // Assert
        Assert.AreEqual(0.3f, actual, 1e-5f);
        Assert.AreEqual(0.3f, timeScale.Resolve(TimeLayer.NPC | TimeLayer.Enemy), 1e-5f);
        Assert.AreEqual(1f, timeScale.Resolve(TimeLayer.Player), 1e-5f);
        Assert.AreEqual(1f, timeScale.Resolve(TimeLayer.UI), 1e-5f);

        // Физика идёт в темпе мира — игрок догоняет обычный темп множителем больше единицы.
        Assert.AreEqual(1f / 0.3f, timeScale.RelativeToWorld(TimeLayer.Player), 1e-4f);
    }

    [Test]
    public void Modifier_HitsObjectThroughAnyCommonLayer()
    {
        // Arrange
        timeScale.AddModifier(0.5f, TimeLayer.Enemy);

        // Act
        var actual = timeScale.Resolve(TimeLayer.NPC | TimeLayer.Enemy);

        // Assert
        Assert.AreEqual(0.5f, actual, 1e-5f);
        Assert.AreEqual(1f, timeScale.Resolve(TimeLayer.NPC), 1e-5f);
        Assert.AreEqual(1f, timeScale.GetWorldTimeScale(), 1e-5f);
    }

    [Test]
    public void Modifiers_Multiply_AndOwnerRemovesOnlyOwn()
    {
        // Arrange
        object ability = new();
        object finisher = new();
        timeScale.AddModifier(0.5f, owner: ability);
        timeScale.AddModifier(0.5f, TimeLayer.World, owner: finisher);

        // Act
        var actual = timeScale.GetWorldTimeScale();

        // Assert
        Assert.AreEqual(0.25f, actual, 1e-5f);
        Assert.AreEqual(0.5f, timeScale.Resolve(TimeLayer.Player), 1e-5f);

        Assert.AreEqual(1, timeScale.RemoveModifiers(ability));
        Assert.AreEqual(0.5f, timeScale.GetWorldTimeScale(), 1e-5f);
        Assert.AreEqual(1f, timeScale.Resolve(TimeLayer.Player), 1e-5f);
    }

    [Test]
    public void NpcGroup_HitsBotsPetsMobs_SingleLayerOnlyItself()
    {
        // Arrange
        timeScale.AddModifier(0.5f, TimeLayer.NPC);
        timeScale.AddModifier(0.5f, TimeLayer.Pets);

        // Act
        var actual = timeScale.Resolve(TimeLayer.Bots);

        // Assert
        Assert.AreEqual(0.5f, actual, 1e-5f);
        Assert.AreEqual(0.5f, timeScale.Resolve(TimeLayer.Mobs | TimeLayer.Enemy), 1e-5f);
        Assert.AreEqual(0.25f, timeScale.Resolve(TimeLayer.Pets), 1e-5f);
        Assert.AreEqual(1f, timeScale.Resolve(TimeLayer.Player), 1e-5f);
        Assert.AreEqual(1f, timeScale.GetWorldTimeScale(), 1e-5f);
    }

    [Test]
    public void Except_ExcludesWholeObject_EvenWithOtherLayers()
    {
        // Arrange
        timeScale.AddModifier(0.3f, TimeLayer.Global, TimeLayer.Enemy);
        timeScale.AddModifier(0.5f, TimeLayer.Global, TimeLayer.Player);

        // Враг-моб и игрок с эффектом не задеты своими исключениями, хотя второй их слой в Affects есть.

        // Act
        var actual = timeScale.Resolve(TimeLayer.Mobs | TimeLayer.Enemy);

        // Assert
        Assert.AreEqual(0.5f, actual, 1e-5f);
        Assert.AreEqual(0.3f, timeScale.Resolve(TimeLayer.Player | TimeLayer.Effects), 1e-5f);
        Assert.AreEqual(0.15f, timeScale.Resolve(TimeLayer.Mobs), 1e-5f);
    }

    [Test]
    public void Touches_TreatsNoLayersAsWorld()
    {
        // Act
        var actual = PRTimeScale.Touches(TimeLayer.World, TimeLayer.None);

        // Assert
        Assert.IsTrue(actual);
        Assert.IsFalse(PRTimeScale.Touches(TimeLayer.Pets, TimeLayer.None));
        Assert.IsTrue(PRTimeScale.Touches(TimeLayer.NPC, TimeLayer.Bots | TimeLayer.Enemy));
    }

    [Test]
    public void NoLayers_CountAsWorld()
    {
        // Arrange
        timeScale.AddModifier(0.4f, TimeLayer.World);

        // Act
        var actual = timeScale.Resolve(TimeLayer.None);

        // Assert
        Assert.AreEqual(0.4f, actual, 1e-5f);
    }

    [Test]
    public void Events_ReportTargetLayers()
    {
        // Arrange
        TimeScaleModifierHandle handle = timeScale.AddModifier(0.3f, TimeLayer.Global, TimeLayer.Player);

        // Act
        timeScale.RemoveModifier(handle);

        // Assert
        Assert.AreEqual(2, listener.Changes.Count);
        Assert.AreEqual(TimeLayer.Global, listener.Changes[0]);
        Assert.AreEqual(listener.Changes[0], listener.Changes[1]);
    }

    [Test]
    public void Reset_RemovesAll()
    {
        // Arrange
        timeScale.AddModifier(0.1f);
        timeScale.AddModifier(0.2f, TimeLayer.NPC);

        // Act
        timeScale.Reset();

        // Assert
        Assert.AreEqual(0, timeScale.Modifiers.Count);
        Assert.AreEqual(1f, timeScale.Resolve(TimeLayer.Global), 1e-5f);
    }

    [Test]
    public void InvalidValues_AreRejectedOrClamped()
    {
        // Arrange
        UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;

        // Act
        var actual = timeScale.AddModifier(float.NaN).IsValid;

        // Assert
        Assert.IsFalse(actual);
        Assert.IsFalse(timeScale.AddModifier(float.PositiveInfinity).IsValid);
        Assert.AreEqual(1f, timeScale.GetWorldTimeScale(), 1e-5f);

        Assert.IsTrue(timeScale.AddModifier(-2f, TimeLayer.NPC).IsValid);
        Assert.AreEqual(0f, timeScale.Resolve(TimeLayer.Bots), 1e-5f);
    }

    [Test]
    public void Product_IsCappedAtMax()
    {
        // Arrange
        timeScale.AddModifier(1e30f, TimeLayer.World);
        timeScale.AddModifier(1e30f, TimeLayer.World);

        // Act
        var actual = timeScale.GetWorldTimeScale();

        // Assert
        Assert.AreEqual(PRTimeScale.MaxTimeScale, actual, 1e-3f);

        // Act
        // Заморозка поверх огромного ускорения — остановка, а не NaN.
        timeScale.AddModifier(0f, TimeLayer.World);

        // Assert
        Assert.AreEqual(0f, timeScale.GetWorldTimeScale());
    }

    [Test]
    public void Product_DoesNotDependOnOrder()
    {
        // Arrange
        timeScale.AddModifier(1000000f, TimeLayer.World);
        timeScale.AddModifier(0.000001f, TimeLayer.World);

        // Act
        var actual = timeScale.GetWorldTimeScale();

        // Assert
        Assert.AreEqual(1f, actual, 1e-4f);

        // Act
        timeScale.Reset();
        timeScale.AddModifier(0.000001f, TimeLayer.World);
        timeScale.AddModifier(1000000f, TimeLayer.World);

        // Assert
        Assert.AreEqual(1f, timeScale.GetWorldTimeScale(), 1e-4f);
    }

    [Test]
    public void LayerClock_StaysContinuous_WhenLayersChange()
    {
        // Arrange
        var clocks = new Dictionary<TimeLayer, float> { [TimeLayer.Player] = 100f, [TimeLayer.Player | TimeLayer.Enemy] = 40f };
        TimeLayer layers = TimeLayer.Player;
        var clock = new TimeLayerClock(() => layers, mask => clocks[mask]);

        float started = clock.Now;

        // Assert
        Assert.AreEqual(100f, started, 1e-5f);

        // Act
        // Маска сменилась — часы объекта продолжают со 100, а не прыгают на 40.
        layers = TimeLayer.Player | TimeLayer.Enemy;

        // Assert
        Assert.AreEqual(100f, clock.Now, 1e-5f);

        // Act
        // Дальше идут ходом новых часов.
        clocks[TimeLayer.Player | TimeLayer.Enemy] = 43f;

        // Assert
        Assert.AreEqual(103f, clock.Now, 1e-5f);

        // Act
        // И обратно — снова без скачка.
        clocks[TimeLayer.Player] = 200f;
        layers = TimeLayer.Player;

        // Assert
        Assert.AreEqual(103f, clock.Now, 1e-5f);

        // Act
        clocks[TimeLayer.Player] = 201f;

        // Assert
        Assert.AreEqual(104f, clock.Now, 1e-5f);
    }

    private sealed class Listener : IOnPRTimeScaleChange
    {
        public readonly List<TimeLayer> Changes = new();

        public void OnPRTimeScaleChange(TimeLayer layers) => Changes.Add(layers);
    }
}
#endif
