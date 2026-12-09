using System;
using UnityEngine;

namespace RoadBuilder.Core
{
    public enum IntersectionPhase
    {
        MainRoad,
        CrossRoad
    }

    public enum IntersectionLayout
    {
        TJunction,
        FourWay
    }

    [DisallowMultipleComponent]
    public sealed class IntersectionStateMachine : MonoBehaviour
    {
        private const float DefaultMainRoadSeconds = 10f;
        private const float DefaultCrossRoadSeconds = 6f;
        private const float MinimumPhaseSeconds = 0.01f;

        [SerializeField] private IntersectionLayout layout = IntersectionLayout.TJunction;

        [Header("Phase durations (seconds)")]
        [SerializeField, Min(MinimumPhaseSeconds)] private float mainRoadSeconds = DefaultMainRoadSeconds;
        [SerializeField, Min(MinimumPhaseSeconds)] private float crossRoadSeconds = DefaultCrossRoadSeconds;

        [Header("Incoming lane indices")]
        [SerializeField] private int[] mainRoadLanes = { 0, 2 };
        [SerializeField] private int[] crossRoadLanes = { 1 };
        [SerializeField, Tooltip("Used only by four-way intersections.")]
        private int[] oppositeCrossRoadLanes = { 3 };

        [SerializeField] private bool logPhaseChanges = false;

        private double _cycleElapsedSeconds;

        public IntersectionPhase CurrentPhase { get; private set; }

        private void Awake()
        {
            LogPhase();
        }

        private void Update()
        {
            AdvanceTime(Time.deltaTime);
        }

        /// <summary>
        /// Returns whether an incoming lane belongs exclusively to the active phase.
        /// Unknown or conflicting lane assignments deny access.
        /// </summary>
        public bool CanLaneProceed(int laneIndex)
        {
            if (laneIndex < 0)
                return false;

            bool isMainRoad = ContainsLane(mainRoadLanes, laneIndex);
            bool isCrossRoad = ContainsLane(crossRoadLanes, laneIndex)
                || (layout == IntersectionLayout.FourWay && ContainsLane(oppositeCrossRoadLanes, laneIndex));

            return CurrentPhase == IntersectionPhase.MainRoad
                ? isMainRoad && !isCrossRoad
                : isCrossRoad && !isMainRoad;
        }

        /// <summary>
        /// Advances the cycle by the supplied elapsed time, preserving any overshoot.
        /// </summary>
        public void AdvanceTime(double elapsedSeconds)
        {
            if (elapsedSeconds <= 0 || double.IsNaN(elapsedSeconds) || double.IsInfinity(elapsedSeconds))
                return;

            double mainDuration = GetPhaseDuration(mainRoadSeconds, DefaultMainRoadSeconds);
            double crossDuration = GetPhaseDuration(crossRoadSeconds, DefaultCrossRoadSeconds);
            double cycleDuration = mainDuration + crossDuration;
            _cycleElapsedSeconds = (_cycleElapsedSeconds + elapsedSeconds % cycleDuration) % cycleDuration;

            IntersectionPhase nextPhase = _cycleElapsedSeconds < mainDuration
                ? IntersectionPhase.MainRoad
                : IntersectionPhase.CrossRoad;

            if (nextPhase == CurrentPhase)
                return;

            CurrentPhase = nextPhase;
            LogPhase();
        }

        private static bool ContainsLane(int[] lanes, int laneIndex)
        {
            return lanes != null && Array.IndexOf(lanes, laneIndex) >= 0;
        }

        private static double GetPhaseDuration(float duration, float fallback)
        {
            if (float.IsNaN(duration) || float.IsInfinity(duration))
                return fallback;

            return Math.Max(MinimumPhaseSeconds, duration);
        }

        private void LogPhase()
        {
            if (logPhaseChanges)
                Debug.Log("Intersection phase: " + CurrentPhase + " (" + layout + ")", this);
        }
    }
}
