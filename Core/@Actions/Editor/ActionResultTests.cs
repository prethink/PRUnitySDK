#if PRSDK_TESTS
using System;
using System.Collections.Generic;
using NUnit.Framework;

public class ActionResultTests
{
    [Test]
    public void DefaultResult_IsFailedWithoutReason()
    {
        // Arrange
        ActionResult result = default;

        // Act
        var actual = result.IsFailed;

        // Assert
        Assert.IsTrue(actual);
        Assert.IsFalse(result.IsSuccess);
        Assert.IsNull(result.FailureReason);
        Assert.IsNull(result.FailureReasonArgs);
        Assert.IsTrue(ActionResult.Success.IsSuccess);
        Assert.IsNull(ActionResult.Success.FailureReason);
    }

    [Test]
    public void Executor_PreservesRefusalAndDoesNotExecute()
    {
        // Arrange
        int checks = 0;
        int executions = 0;
        Func<string[]> args = () => new[] { "5" };
        ActionResult refusal = ActionResult.Fail(ActionLabels.InvalidAmount, args);

        // Act
        ActionResult result = new ActionExecuter().Execute(
            () => { checks++; return refusal; },
            () => { executions++; return ActionResult.Success; });

        // Assert
        Assert.AreEqual(1, checks);
        Assert.AreEqual(0, executions);
        Assert.IsTrue(result.IsFailed);
        Assert.AreSame(refusal.FailureReason, result.FailureReason);
        Assert.AreSame(args, result.FailureReasonArgs);
    }

    [Test]
    public void Executor_PreservesExecutionFailure()
    {
        // Arrange
        int executions = 0;

        // Act
        ActionResult result = new ActionExecuter().Execute(
            () => ActionResult.Success,
            () => { executions++; return ActionResult.Fail(ActionLabels.Unavailable); });

        // Assert
        Assert.AreEqual(1, executions);
        Assert.IsTrue(result.IsFailed);
        Assert.AreSame(ActionLabels.Unavailable, result.FailureReason);
    }

    [Test]
    public void Executor_PropagatesExceptionsAndRejectsNullDelegates()
    {
        // Arrange
        var executor = new ActionExecuter();

        // Act / Assert
        Assert.Throws<InvalidOperationException>(() => executor.Execute(
            () => ActionResult.Success, () => throw new InvalidOperationException()));
        Assert.Throws<ArgumentNullException>(() => executor.Execute(null, () => ActionResult.Success));
        Assert.Throws<ArgumentNullException>(() => executor.Execute(() => ActionResult.Success, null));
    }

    [Test]
    public void InlineExecution_UsesVirtualCheckOnEveryCall()
    {
        // Arrange
        var action = new ProbeAction();

        // Act
        var actual = action.CanExecute().IsSuccess;

        // Assert
        Assert.IsTrue(actual);

        // Act
        action.Availability = ActionResult.Fail(ActionLabels.MissingResource);
        ActionResult result = action.Execute();

        // Assert
        Assert.IsTrue(result.IsFailed);
        Assert.AreSame(ActionLabels.MissingResource, result.FailureReason);
        Assert.AreEqual(0, action.Executions);

        // Act
        action.Availability = ActionResult.Success;
        var actual2 = action.Execute().IsSuccess;

        // Assert
        Assert.IsTrue(actual2);
        Assert.AreEqual(1, action.Executions);
    }

    [Test]
    public void Sequence_StopsAndKeepsFailureAfterPartialExecution()
    {
        // Arrange
        var first = new ProbeAction();
        var failed = new ProbeAction { Outcome = ActionResult.Fail(ActionLabels.InvalidUrl) };
        var last = new ProbeAction();
        int count = 0;

        // Act
        ActionResult result = ActionSequence.Execute(new[] { first, failed, last }, true, ref count);

        // Assert
        Assert.IsTrue(result.IsFailed);
        Assert.IsTrue(result.IsPartiallyApplied);
        Assert.IsTrue(result.HasApplied);
        Assert.AreSame(ActionLabels.InvalidUrl, result.FailureReason);
        Assert.AreEqual(1, count);
        Assert.AreEqual(1, first.Executions);
        Assert.AreEqual(1, failed.Executions);
        Assert.AreEqual(0, last.Executions);
    }

    [Test]
    public void Sequence_ContinuesAndReportsPartialSuccess()
    {
        // Arrange
        var failed = new ProbeAction { Availability = ActionResult.Fail(ActionLabels.InvalidUrl) };
        var success = new ProbeAction();
        int count = 0;

        // Act
        ActionResult result = ActionSequence.Execute(new ProbeAction[] { failed, null, success }, false, ref count);

        // Assert
        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual(1, count);
        Assert.AreEqual(0, failed.Executions);
        Assert.AreEqual(1, success.Executions);
        Assert.IsTrue(ActionSequence.CanExecuteAny(new[] { failed, success }));
    }

    [Test]
    public void Sequence_AllFailPreservesFirstReasonAndPreviousCount()
    {
        // Arrange
        var first = new ProbeAction { Availability = ActionResult.Fail(ActionLabels.InvalidUrl) };
        var second = new ProbeAction { Availability = ActionResult.Fail(ActionLabels.MissingAction) };
        int count = 2;

        // Act
        ActionResult result = ActionSequence.Execute(new[] { first, second }, false, ref count);

        // Assert
        Assert.IsTrue(result.IsFailed);
        Assert.IsFalse(result.HasApplied);
        Assert.AreSame(ActionLabels.InvalidUrl, result.FailureReason);
        Assert.AreEqual(2, count);
        Assert.IsFalse(ActionSequence.CanExecuteAny(new[] { first, second }));
        Assert.AreSame(ActionLabels.InvalidUrl, ActionSequence.CheckAny(new[] { first, second }).FailureReason);
    }

    [Test]
    public void FailureArguments_AreLazyAndCanBeRefreshed()
    {
        // Arrange
        int value = 1;
        int reads = 0;
        Func<string[]> args = () => { reads++; return new[] { value.ToString() }; };

        // Act
        ActionResult result = new ActionExecuter().Execute(
            () => ActionResult.Fail(ActionLabels.InvalidAmount, args),
            () => ActionResult.Success);

        // Assert
        Assert.AreEqual(0, reads);
        Assert.AreEqual("1", result.FailureReasonArgs()[0]);

        // Act
        value = 2;

        // Assert
        Assert.AreEqual("2", result.FailureReasonArgs()[0]);
        Assert.AreEqual(2, reads);
    }

    [Test]
    public void Labels_HaveUniqueKeysAndThreeLanguages()
    {
        // Arrange
        var keys = new HashSet<string>();
        foreach (var field in typeof(ActionLabels).GetFields())
        {
            // Arrange
            var provider = (ILocalizationProvider)field.GetValue(null);

            // Act
            var actual = keys.Add(provider.LocalizationKey);

            // Assert
            Assert.IsTrue(actual);
            foreach (LangType language in new[] { LangType.English, LangType.Russian, LangType.Turkey })
            {
                // Act
                var actual2 = provider.LocalizationValues.TryGetValue(language, out string text);

                // Assert
                Assert.IsTrue(actual2);
                Assert.IsFalse(string.IsNullOrWhiteSpace(text));
            }
        }
    }

    [Test]
    public void Container_PreservesNestedExecutionFailure()
    {
        // Arrange
        var container = UnityEngine.ScriptableObject.CreateInstance<ActionResultTestContainer>();
        try
        {
            // Arrange
            var nested = new ProbeAction { Outcome = ActionResult.Fail(ActionLabels.InvalidUrl) };
            typeof(InlineActionContainer).GetField("action",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(container, nested);

            // Act
            ActionResult result = container.Execute();

            // Assert
            Assert.IsTrue(result.IsFailed);
            Assert.AreSame(ActionLabels.InvalidUrl, result.FailureReason);
            Assert.AreEqual(1, nested.Executions);
        }
        finally { UnityEngine.Object.DestroyImmediate(container); }
    }

    [Test]
    public void Pipeline_ReportsNestedRefusalAndRejectedCheck()
    {
        // Arrange
        var pipeline = UnityEngine.ScriptableObject.CreateInstance<ActionResultTestPipeline>();
        try
        {
            // Arrange
            var nested = new ProbeAction { Outcome = ActionResult.Fail(ActionLabels.InvalidUrl) };
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(InlineActionPipeline).GetField("actions", flags).SetValue(pipeline, new List<IAction> { nested });

            // Act
            ActionResult refused = pipeline.Execute();

            // Assert
            Assert.IsTrue(refused.IsFailed);
            Assert.IsFalse(refused.HasApplied);
            Assert.AreSame(ActionLabels.InvalidUrl, refused.FailureReason);

            // Act
            nested.Outcome = ActionResult.Success;
            var actual = pipeline.Execute().IsSuccess;

            // Assert
            Assert.IsTrue(actual);
            Assert.AreEqual(2, nested.Executions);

            // Act
            pipeline.Availability = ActionResult.Fail(ActionLabels.GameNotReady);
            var actual2 = pipeline.Execute().IsFailed;

            // Assert
            Assert.IsTrue(actual2);
            Assert.AreEqual(2, nested.Executions);
        }
        finally { UnityEngine.Object.DestroyImmediate(pipeline); }
    }

    private class ProbeAction : InlineActionBase
    {
        public ActionResult Availability = ActionResult.Success;
        public ActionResult Outcome = ActionResult.Success;
        public int Executions;
        public override ActionResult CanExecute() => Availability;
        protected override ActionResult Action() { Executions++; return Outcome; }
    }
}
#endif
