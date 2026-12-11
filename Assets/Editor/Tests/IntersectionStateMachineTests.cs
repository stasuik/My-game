using NUnit.Framework;
using RoadBuilder.Core;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tests.Editor
{
    public class IntersectionStateMachineTests
    {
        private GameObject _intersection;
        private IntersectionStateMachine _machine;

        [SetUp]
        public void SetUp()
        {
            _intersection = new GameObject("Intersection under test");
            _machine = _intersection.AddComponent<IntersectionStateMachine>();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_intersection);
        }

        [TestCase(IntersectionLayout.TJunction, false)]
        [TestCase(IntersectionLayout.FourWay, true)]
        public void ActivePhaseGrantsAccessToTheCorrectLanes(IntersectionLayout layout, bool allowsOppositeApproach)
        {
            using (var settings = new SerializedObject(_machine))
            {
                settings.FindProperty("layout").enumValueIndex = (int)layout;
                settings.ApplyModifiedPropertiesWithoutUndo();
            }

            AssertLanes(true, false, true, false);

            _machine.AdvanceTime(10);

            AssertLanes(false, true, false, allowsOppositeApproach);

            _machine.AdvanceTime(6);

            AssertLanes(true, false, true, false);
        }

        [Test]
        public void ConfiguredDurationsSwitchExactlyAtPhaseBoundaries()
        {
            using (var settings = new SerializedObject(_machine))
            {
                settings.FindProperty("mainRoadSeconds").floatValue = 3;
                settings.FindProperty("crossRoadSeconds").floatValue = 2;
                settings.ApplyModifiedPropertiesWithoutUndo();
            }

            _machine.AdvanceTime(2.75);
            Assert.That(_machine.CurrentPhase, Is.EqualTo(IntersectionPhase.MainRoad));

            _machine.AdvanceTime(0.25);
            Assert.That(_machine.CurrentPhase, Is.EqualTo(IntersectionPhase.CrossRoad));

            _machine.AdvanceTime(1.75);
            Assert.That(_machine.CurrentPhase, Is.EqualTo(IntersectionPhase.CrossRoad));

            _machine.AdvanceTime(0.25);
            Assert.That(_machine.CurrentPhase, Is.EqualTo(IntersectionPhase.MainRoad));
        }

        [Test]
        public void LargeTimeStepPreservesTheRemainderAcrossCycles()
        {
            _machine.AdvanceTime(3 * 16 + 10.5);
            Assert.That(_machine.CurrentPhase, Is.EqualTo(IntersectionPhase.CrossRoad));

            _machine.AdvanceTime(5.5);
            Assert.That(_machine.CurrentPhase, Is.EqualTo(IntersectionPhase.MainRoad));
        }

        [TestCase(-1.0)]
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        public void InvalidTimeStepLeavesPhaseAndTimerIntact(double elapsedSeconds)
        {
            _machine.AdvanceTime(9.75);
            _machine.AdvanceTime(elapsedSeconds);
            Assert.That(_machine.CurrentPhase, Is.EqualTo(IntersectionPhase.MainRoad));

            _machine.AdvanceTime(0.25);
            Assert.That(_machine.CurrentPhase, Is.EqualTo(IntersectionPhase.CrossRoad));
        }

        [Test]
        public void EnabledLoggingReportsBothPhaseChanges()
        {
            using (var settings = new SerializedObject(_machine))
            {
                settings.FindProperty("logPhaseChanges").boolValue = true;
                settings.ApplyModifiedPropertiesWithoutUndo();
            }

            LogAssert.Expect(LogType.Log, "Intersection phase: CrossRoad (TJunction)");
            _machine.AdvanceTime(10);

            LogAssert.Expect(LogType.Log, "Intersection phase: MainRoad (TJunction)");
            _machine.AdvanceTime(6);
        }

        private void AssertLanes(params bool[] expected)
        {
            for (int laneIndex = 0; laneIndex < expected.Length; laneIndex++)
                Assert.That(_machine.CanLaneProceed(laneIndex), Is.EqualTo(expected[laneIndex]), "Lane " + laneIndex);

            Assert.That(_machine.CanLaneProceed(-1), Is.False);
            Assert.That(_machine.CanLaneProceed(99), Is.False);
        }
    }
}
