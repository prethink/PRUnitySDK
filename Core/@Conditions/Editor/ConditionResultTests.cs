#if PRSDK_TESTS
using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

public class ConditionResultTests
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;

    [Test]
    public void DefaultResult_IsFailedAndEmptyConfigurationsRemainSuccessful()
    {
        // Act
        var actual = default(ConditionResult).IsFailed;

        // Assert
        Assert.IsTrue(actual);
        Assert.IsNull(default(ConditionResult).FailureDescription);

        // Act
        var actual2 = ((ICondition)new AllCondition()).Evaluate().IsSuccess;

        // Assert
        Assert.IsTrue(actual2);

        // Act
        var actual3 = ((ICondition)new AnyCondition()).Evaluate().IsSuccess;

        // Assert
        Assert.IsTrue(actual3);

        // Act
        var actual4 = ((ICondition)new NotCondition()).Evaluate().IsSuccess;

        // Assert
        Assert.IsTrue(actual4);

        // Act
        var actual5 = ((ICondition)new AssetCondition()).Evaluate().IsSuccess;

        // Assert
        Assert.IsTrue(actual5);

        // Act
        var actual6 = ((ICondition)new ResourceInlineCondition()).Evaluate().IsSuccess;

        // Assert
        Assert.IsTrue(actual6);
    }

    [Test]
    public void All_StopsAtFirstFailureAndKeepsReasonAndContext()
    {
        // Arrange
        ConditionContextBase context = ConditionContextEmpty.Instance;
        Func<string[]> args = () => new[] { "5" };
        var first = new ProbeCondition { Result = ConditionResult.Fail(ConditionLabels.Unavailable, args) };
        var second = new ProbeCondition();
        var all = new AllCondition();
        Set(all, "conditions", new List<ICondition> { null, first, second });

        // Act
        ConditionResult result = all.Evaluate(context);

        // Assert
        Assert.IsTrue(result.IsFailed);
        Assert.AreSame(ConditionLabels.Unavailable, result.FailureReason);
        Assert.AreSame(args, result.FailureReasonArgs);
        Assert.AreSame(context, first.Context);
        Assert.AreEqual(1, first.Calls);
        Assert.AreEqual(0, second.Calls);
    }

    [Test]
    public void Any_StopsOnSuccessAndPreservesFirstReasonWhenAllFail()
    {
        // Arrange
        var first = new ProbeCondition { Result = ConditionResult.Fail(ConditionLabels.Requirement(ConditionComparison.Greater)) };
        var success = new ProbeCondition();
        var last = new ProbeCondition();
        var any = new AnyCondition();
        Set(any, "conditions", new List<ICondition> { null, first, success, last });

        // Act
        var actual = any.Evaluate(ConditionContextEmpty.Instance).IsSuccess;

        // Assert
        Assert.IsTrue(actual);
        Assert.AreEqual(0, last.Calls);

        // Act
        success.Result = ConditionResult.Fail(ConditionLabels.Unavailable);
        last.Result = ConditionResult.Fail();
        ConditionResult failed = any.Evaluate(ConditionContextEmpty.Instance);

        // Assert
        Assert.IsTrue(failed.IsFailed);
        Assert.AreSame(first.Result.FailureReason, failed.FailureReason);

        // Act
        Set(any, "conditions", new List<ICondition> { null });
        var actual2 = any.Evaluate(ConditionContextEmpty.Instance).IsSuccess;

        // Assert
        Assert.IsTrue(actual2);
    }

    [Test]
    public void Not_DoesNotReuseInnerRequirementWhenInnerIsSatisfied()
    {
        // Arrange
        var inner = new ProbeCondition();
        var inverse = new NotCondition();
        Set(inverse, "condition", inner);

        // Act
        ConditionResult failure = inverse.Evaluate(ConditionContextEmpty.Instance);

        // Assert
        Assert.IsTrue(failure.IsFailed);
        Assert.AreSame(ConditionLabels.Unavailable, failure.FailureReason);

        // Act
        inner.Result = ConditionResult.Fail();
        var actual = inverse.Evaluate(ConditionContextEmpty.Instance).IsSuccess;

        // Assert
        Assert.IsTrue(actual);
    }

    [Test]
    public void Description_AndNumberArgumentsAreResolvedOnlyWhenRead()
    {
        // Arrange
        int descriptions = 0, values = 0, amount = 5;
        var condition = new ProbeCondition();
        ConditionDescriptions.Register<ProbeCondition>(_ =>
        {
            descriptions++;
            return new ConditionDescription(ConditionLabels.Unavailable,
                () => { values++; return new[] { amount.ToString() }; });
        });
        try
        {
            // Arrange
            condition.Result = ConditionResult.Fail(condition, ConditionContextEmpty.Instance);

            // Act
            ConditionResult result = condition.Evaluate(ConditionContextEmpty.Instance);

            // Assert
            Assert.AreEqual(0, descriptions);
            Assert.AreEqual(0, values);

            // Act
            ConditionDescription description = result.FailureDescription;

            // Assert
            Assert.AreEqual(1, descriptions);
            Assert.AreEqual("5", description.Args()[0]);

            // Act
            amount = 6;

            // Assert
            Assert.AreEqual("6", description.Args()[0]);
            Assert.AreEqual(2, values);
        }
        finally { ConditionDescriptions.Unregister<ProbeCondition>(); }
    }

    [Test]
    public void Registry_PreservesTypedFailureAndSupportsBoolRules()
    {
        // Arrange
        var registry = new ConditionRegistry();
        var key = new Enumeration("condition_result_test");
        ConditionContextBase received = null;
        var reason = ConditionLabels.Requirement(ConditionComparison.Less);
        registry.Register(key, context =>
        {
            received = context;
            return ConditionResult.Fail(reason);
        });

        // Act
        ConditionResult result = registry.Evaluate(key, null);

        // Assert
        Assert.IsTrue(result.IsFailed);
        Assert.AreSame(reason, result.FailureReason);
        Assert.AreSame(ConditionContextEmpty.Instance, received);

        // Act
        registry.Register(key, () => false);
        var actual = registry.Evaluate(key, null).IsFailed;

        // Assert
        Assert.IsTrue(actual);

        // Act
        registry.Register(key, () => true);
        var actual2 = registry.Evaluate(key, null).IsSuccess;

        // Assert
        Assert.IsTrue(actual2);

        // Act
        var actual3 = registry.Evaluate(null, null).IsSuccess;

        // Assert
        Assert.IsTrue(actual3);

        // Act
        registry.Unregister(key);

        // Assert
        Assert.IsFalse(registry.IsRegistered(key));
    }

    [TestCase(ConditionComparison.GreaterOrEqual, false)]
    [TestCase(ConditionComparison.Greater, false)]
    [TestCase(ConditionComparison.Equal, false)]
    [TestCase(ConditionComparison.NotEqual, true)]
    [TestCase(ConditionComparison.LessOrEqual, true)]
    [TestCase(ConditionComparison.Less, true)]
    public void Resource_AssetInlineAndStaticChecksAgree(ConditionComparison comparison, bool expected)
    {
        // Arrange
        var resource = ScriptableObject.CreateInstance<ResourceItemDefinition>();
        var asset = ScriptableObject.CreateInstance<ResourceCondition>();
        try
        {
            // Arrange
            var inline = new ResourceInlineCondition();
            foreach (object condition in new object[] { asset, inline })
            {
                Set(condition, "resource", resource);
                Set(condition, "comparison", comparison);
                Set(condition, "amount", 1L);
                ConditionResult result = ((ICondition)condition).Evaluate();
                Assert.AreEqual(expected, result.IsSuccess);
                if (!expected)
                {
                    ConditionDescription description = result.FailureDescription;
                    Assert.AreSame(ConditionLabels.Requirement(comparison), description.Text);
                    Assert.AreEqual(NumberConverter.FormatNumber(1L), description.Args()[0]);
                }
            }

            // Act
            var actual = ResourceCondition.Evaluate(resource, comparison, 1).IsSuccess;

            // Assert
            Assert.AreEqual(expected, actual);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(asset);
            UnityEngine.Object.DestroyImmediate(resource);
        }
    }

    [Test]
    public void AssetAndCollection_PreserveNestedFailure()
    {
        // Arrange
        var resource = ScriptableObject.CreateInstance<ResourceItemDefinition>();
        var asset = ScriptableObject.CreateInstance<ResourceCondition>();
        var collection = ScriptableObject.CreateInstance<ConditionCollection>();
        try
        {
            // Arrange
            Set(asset, "resource", resource);
            Set(asset, "amount", 10L);
            var wrapper = new AssetCondition();
            Set(wrapper, "condition", asset);
            Set(collection, "conditions", new List<ConditionBase> { null, asset });
            foreach (ICondition condition in new ICondition[] { wrapper, collection })
            {
                ConditionResult result = condition.Evaluate();
                Assert.IsTrue(result.IsFailed);
                Assert.AreSame(ConditionLabels.Requirement(ConditionComparison.GreaterOrEqual), result.FailureReason);
            }
            Set(collection, "match", ConditionMatch.Any);

            // Act
            var actual = collection.Evaluate().IsFailed;

            // Assert
            Assert.IsTrue(actual);

            // Act
            Set(collection, "conditions", new List<ConditionBase> { null });
            var actual2 = collection.Evaluate().IsSuccess;

            // Assert
            Assert.IsTrue(actual2);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(collection);
            UnityEngine.Object.DestroyImmediate(asset);
            UnityEngine.Object.DestroyImmediate(resource);
        }
    }

    [Test]
    public void RequirementLabels_AreCachedAndTranslated()
    {
        foreach (ConditionComparison comparison in Enum.GetValues(typeof(ConditionComparison)))
        {
            // Act
            ILocalizationProvider provider = ConditionLabels.Requirement(comparison);

            // Assert
            Assert.AreSame(provider, ConditionLabels.Requirement(comparison));
            foreach (LangType language in new[] { LangType.English, LangType.Russian, LangType.Turkey })
                Assert.IsFalse(string.IsNullOrWhiteSpace(provider.LocalizationValues[language]));
        }
    }

    private static void Set(object target, string field, object value)
    {
        target.GetType().GetField(field, Fields).SetValue(target, value);
    }

    private class ProbeCondition : ICondition
    {
        public ConditionResult Result = ConditionResult.Success;
        public int Calls;
        public ConditionContextBase Context;
        public ConditionResult Evaluate(ConditionContextBase context)
        {
            Calls++;
            Context = context;
            return Result;
        }
    }
}
#endif
