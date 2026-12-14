#if PRSDK_TESTS
using NUnit.Framework;

/// <summary>
/// Пауза по фокусу и признак автоматической проверки.
/// </summary>
public class AutomatedRunPauseTests
{
    private IServerTime previousServerTime;

    [SetUp]
    public void SetUp()
    {
        // События паузы берут время у SDK, а в EditMode он не поднят.
        previousServerTime = PRUnitySDK.ServerTime;
        PRUnitySDK.ServerTime ??= new LocalServerTime();
    }

    [TearDown]
    public void TearDown()
    {
        PRUnitySDK.IsAutomatedRun = false;
        PRUnitySDK.PauseManager.SetFocusPaused(false, this);
        PRUnitySDK.ServerTime = previousServerTime;
    }

    [Test]
    public void FocusLoss_DuringAutomatedRun_DoesNotPause()
    {
        // Arrange
        PRUnitySDK.IsAutomatedRun = true;

        // Act
        PRUnitySDK.PauseManager.SetFocusPaused(true, this);

        // Assert
        Assert.That(PRUnitySDK.PauseManager.IsFocusPaused, Is.False);
    }

    [Test]
    public void AutomatedRun_ClearsFocusPauseAlreadySet()
    {
        // Arrange
        PRUnitySDK.PauseManager.SetFocusPaused(true, this);

        // Act
        PRUnitySDK.IsAutomatedRun = true;

        // Assert
        Assert.That(PRUnitySDK.PauseManager.IsFocusPaused, Is.False);
    }

    [Test]
    public void FocusLoss_WithoutAutomatedRun_Pauses()
    {
        // Act
        PRUnitySDK.PauseManager.SetFocusPaused(true, this);

        // Assert
        Assert.That(PRUnitySDK.PauseManager.IsFocusPaused, Is.True);
    }

    [Test]
    public void AutomatedRun_DoesNotCancelLogicPause()
    {
        // Arrange
        PRUnitySDK.IsAutomatedRun = true;
        PRUnitySDK.PauseManager.SetLogicPaused(true, this);

        bool paused = PRUnitySDK.PauseManager.IsLogicPaused;

        // Act
        PRUnitySDK.PauseManager.SetLogicPaused(false, this);

        // Assert
        Assert.That(paused, Is.True);
    }
}
#endif
