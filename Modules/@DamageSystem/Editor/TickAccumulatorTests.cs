#if PRSDK_TESTS
using NUnit.Framework;

public class TickAccumulatorTests
{
    [Test]
    public void SteadyFrames_GiveTickPerInterval()
    {
        // Arrange
        var ticks = new TickAccumulator(0.5f, 5);
        int total = 0;

        // Act
        for (int i = 0; i < 30; i++)
            total += ticks.Add(0.1f);

        // Assert
        Assert.AreEqual(6, total);
    }

    [Test]
    public void EffectEndsBeforeLastFrameIsCounted_FinishGivesLastTick()
    {
        // Arrange
        // Яд на 3 с, тик 0,5 с: статус снят в 30-м кадре раньше, чем корутина его посчитала.
        var ticks = new TickAccumulator(0.5f, 5);
        int total = 0;
        for (int i = 0; i < 29; i++)
            total += ticks.Add(0.1f);

        // Act
        total += ticks.Finish(0.1f);

        // Assert
        Assert.AreEqual(6, total);
    }

    [Test]
    public void Finish_PartialIntervalIsNotATick()
    {
        // Arrange
        var ticks = new TickAccumulator(0.5f, 5);

        // Act
        ticks.Add(0.2f);

        // Assert
        Assert.AreEqual(0, ticks.Finish(0.1f));
        Assert.AreEqual(0f, ticks.Elapsed);
    }

    [Test]
    public void LongFrame_CatchesUpTicks()
    {
        // Arrange
        var ticks = new TickAccumulator(0.5f, 5);

        // Act
        var actual = ticks.Add(1.5f);

        // Assert
        Assert.AreEqual(3, actual);
    }

    [Test]
    public void VeryLongFrame_CapsAndDropsBacklog()
    {
        // Arrange
        var ticks = new TickAccumulator(0.5f, 5);

        // Act
        var actual = ticks.Add(10f);

        // Assert
        Assert.AreEqual(5, actual);
        Assert.Less(ticks.Elapsed, 0.5f, "после предела целый интервал не копится");
        Assert.AreEqual(0, ticks.Add(0f), "следующий кадр не добивает отложенный тик");
    }

    [Test]
    public void CappedFrame_KeepsOnlyPhaseOfInterval()
    {
        // Arrange
        // Подвисание 3,2 с при тике 0,5 с: пять тиков, остаток 0,2 с — следующий тик через 0,3 с, а не сразу.
        var ticks = new TickAccumulator(0.5f, 5);

        // Act
        var actual = ticks.Add(3.2f);

        // Assert
        Assert.AreEqual(5, actual);
        Assert.AreEqual(0.2f, ticks.Elapsed, 1e-3f);
        Assert.AreEqual(0, ticks.Add(0.25f));
        Assert.AreEqual(1, ticks.Add(0.05f));
    }

    [Test]
    public void ZeroTime_NoTicks()
    {
        // Arrange
        var ticks = new TickAccumulator(0.5f, 5);

        // Act
        var actual = ticks.Add(0f);

        // Assert
        Assert.AreEqual(0, actual);
        Assert.AreEqual(0, ticks.Add(-1f));
    }
}
#endif
