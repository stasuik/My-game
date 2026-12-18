using System.Collections.Generic;
using UnityEngine;

public enum SnapConnectionType { Roadway }

// Forward points outwards from the segment, towards a connecting segment.
public class SnapPoint : MonoBehaviour
{
    private static readonly HashSet<SnapPoint> activePoints = new HashSet<SnapPoint>();
    internal static IEnumerable<SnapPoint> ActivePoints => activePoints;

    private void OnEnable()
    {
        activePoints.Add(this);
    }

    internal RoadCarriageway JunctionHost { get; set; }
    internal float JunctionDistance { get; set; }
    internal float JunctionHalfSpan { get; set; }
    internal int JunctionSide { get; set; }
    internal int RequiredLanes { get; set; }

    public SnapConnectionType connectionType = SnapConnectionType.Roadway;
    public SnapPoint ConnectedTo { get; private set; }
    public Vector3 Position => transform.position;
    public Vector3 Forward => transform.forward;
    public bool Available => isActiveAndEnabled && ConnectedTo == null;
    public bool AcceptsLanes(int lanes) => RequiredLanes == 0 || RequiredLanes == lanes;

    private const float PositionTolerance = 0.001f;
    private const float AxisTolerance = 0.001f;

    public static bool HasMatchingAxis(Vector3 first, Vector3 second)
    {
        return (first.normalized - second.normalized).sqrMagnitude <= AxisTolerance * AxisTolerance
            && first.sqrMagnitude > 0.000001f && second.sqrMagnitude > 0.000001f;
    }

    public bool MatchesEnd(Vector3 position, Vector3 segmentDirection)
    {
        return (Position - position).sqrMagnitude <= PositionTolerance * PositionTolerance &&
            HasMatchingAxis(Forward, segmentDirection);
    }

    public bool Connect(SnapPoint other)
    {
        if (other == null || other == this || !Available || !other.Available ||
            connectionType != other.connectionType || !MatchesEnd(other.Position, -other.Forward)) return false;
        if (RequiredLanes != 0 && !AcceptsLanes(other.GetComponentInParent<RoadSegment>()?.LanesCount ?? 0) ||
            other.RequiredLanes != 0 && !other.AcceptsLanes(GetComponentInParent<RoadSegment>()?.LanesCount ?? 0))
            return false;
        if (JunctionHost != null && !JunctionHost.CanConnectJunction(this) ||
            other.JunctionHost != null && !other.JunctionHost.CanConnectJunction(other)) return false;
        ConnectedTo = other;
        other.ConnectedTo = this;
        JunctionHost?.RefreshJunctions();
        other.JunctionHost?.RefreshJunctions();
        return true;
    }

    private void OnDisable()
    {
        activePoints.Remove(this);
        if (ConnectedTo != null)
        {
            SnapPoint other = ConnectedTo;
            other.ConnectedTo = null;
            ConnectedTo = null;
            JunctionHost?.RefreshJunctions();
            other.JunctionHost?.RefreshJunctions();
        }
    }
}
