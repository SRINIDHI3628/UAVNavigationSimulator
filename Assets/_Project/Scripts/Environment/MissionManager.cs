using System;
using System.Collections.Generic;
using UnityEngine;

public enum MissionState
{
    Idle,
    Preparing,
    TakingOff,
    Navigating,
    Hovering,
    Landing,
    Completed,
    Paused,
    Aborted,
    Failed
}

[Serializable]
public sealed class MissionWaypoint
{
    public string id;
    public Vector3 position;
    public int order;
    public float hoverDuration;
    public bool completed;

    public MissionWaypoint(string waypointId, Vector3 waypointPosition, int waypointOrder)
    {
        id = waypointId;
        position = waypointPosition;
        order = waypointOrder;
        hoverDuration = 1f;
        completed = false;
    }
}

public class MissionManager : MonoBehaviour
{
    [Header("Systems")]
    [SerializeField] private PathfindingManager pathfindingManager;
    [SerializeField] private GridManager gridManager;
    [SerializeField] private PathFollower pathFollower;
    [SerializeField] private DroneController droneController;
    [SerializeField] private PathVisualizer pathVisualizer;

    [Header("Mission")]
    [SerializeField] private List<MissionWaypoint> waypoints = new List<MissionWaypoint>();
    [SerializeField] private bool missionVisualizationEnabled = true;
    [SerializeField, Min(0.1f)] private float arrivalDistance = 1f;

    private readonly Collider[] validationHits = new Collider[16];
    private readonly List<float> plannedLegDistances = new List<float>();
    private MissionState state = MissionState.Idle;
    private MissionState stateBeforePause = MissionState.Idle;
    private int currentWaypointIndex = -1;
    private int selectedWaypointIndex = -1;
    private float hoverRemaining;
    private float missionElapsedTime;
    private float totalMissionDistance;
    private string statusMessage = string.Empty;
    private int nextWaypointId = 1;
    private bool referencesResolved;
    private bool followerEventsSubscribed;

    public IReadOnlyList<MissionWaypoint> Waypoints => waypoints;
    public MissionState State => state;
    public string StatusMessage => statusMessage;
    public bool IsActive =>
        state == MissionState.Preparing ||
        state == MissionState.TakingOff ||
        state == MissionState.Navigating ||
        state == MissionState.Hovering ||
        state == MissionState.Landing ||
        state == MissionState.Paused;
    public string DisplayStatus
    {
        get
        {
            if (state == MissionState.Failed && !string.IsNullOrEmpty(statusMessage))
            {
                return statusMessage;
            }
            if (state == MissionState.Paused)
            {
                return "MISSION PAUSED";
            }
            if (state == MissionState.Hovering)
            {
                return "MISSION HOVERING";
            }
            if (state == MissionState.Completed)
            {
                return "MISSION COMPLETED";
            }
            if (state == MissionState.Aborted)
            {
                return "MISSION ABORTED";
            }
            return state == MissionState.Idle ? "NORMAL FLIGHT" : "MISSION " + state.ToString().ToUpperInvariant();
        }
    }
    public int TotalWaypointCount => waypoints.Count;
    public int CompletedWaypointCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < waypoints.Count; i++)
            {
                if (waypoints[i].completed)
                {
                    count++;
                }
            }
            return count;
        }
    }
    public int CurrentWaypointIndex => currentWaypointIndex;
    public int SelectedWaypointIndex => selectedWaypointIndex;
    public MissionWaypoint CurrentWaypoint =>
        currentWaypointIndex >= 0 && currentWaypointIndex < waypoints.Count
            ? waypoints[currentWaypointIndex]
            : null;
    public float CurrentWaypointDistance
    {
        get
        {
            MissionWaypoint current = CurrentWaypoint;
            return current == null || droneController == null
                ? 0f
                : Vector3.Distance(droneController.transform.position, current.position);
        }
    }
    public float TotalMissionDistance => totalMissionDistance;
    public float RemainingMissionDistance
    {
        get
        {
            if (droneController == null || currentWaypointIndex < 0 ||
                currentWaypointIndex >= waypoints.Count)
            {
                return 0f;
            }

            float distance = pathFollower != null && pathFollower.IsFlying
                ? pathFollower.RemainingRouteDistance
                : GetLegDistance(currentWaypointIndex);
            for (int i = currentWaypointIndex + 1; i < waypoints.Count; i++)
            {
                distance += GetLegDistance(i);
            }
            return distance;
        }
    }
    public float MissionElapsedTime => missionElapsedTime;
    public float HoverRemaining => hoverRemaining;
    public bool MissionVisualizationEnabled => missionVisualizationEnabled;

    private void Awake()
    {
        ResolveReferences();
        SubscribeToFollowerEvents();
        RecalculateMissionDistance();
        RefreshMissionVisualization();
    }

    private void Update()
    {
        ResolveReferences();

        if (state == MissionState.Navigating)
        {
            if (pathFollower != null && pathFollower.IsFlying)
            {
                missionElapsedTime += Time.deltaTime;
            }
            else if (pathFollower != null &&
                     pathFollower.State == PathFollowerState.DestinationReached)
            {
                // Keep mission progression reliable even if a route completes
                // during a scene/domain transition where the event subscription
                // was not active for that frame.
                HandleWaypointReached(pathFollower);
            }
            else if (pathFollower == null ||
                     pathFollower.State == PathFollowerState.Stopped)
            {
                FailMission("Active waypoint became unreachable.");
            }
        }
        else if (state == MissionState.Hovering || state == MissionState.Landing)
        {
            missionElapsedTime += Time.deltaTime;
            if (state == MissionState.Landing)
            {
                return;
            }
            if (pathFollower != null && pathFollower.IsPaused)
            {
                return;
            }

            hoverRemaining = Mathf.Max(0f, hoverRemaining - Time.deltaTime);
            if (hoverRemaining <= 0f)
            {
                ContinueAfterHover();
            }
        }

        if (state == MissionState.Navigating &&
            CurrentWaypointDistance <= arrivalDistance &&
            pathFollower != null &&
            pathFollower.IsFlying)
        {
            // PathFollower remains the authoritative movement/completion system.
            // This check only provides a forgiving mission-side arrival guard.
            return;
        }
    }

    public bool AddWaypoint(Vector3 requestedPosition)
    {
        ResolveReferences();
        if (!TryValidateWaypoint(requestedPosition, out Vector3 validPosition, out string reason))
        {
            statusMessage = reason;
            return false;
        }

        MissionWaypoint waypoint = new MissionWaypoint(
            "WP_" + nextWaypointId.ToString("00"),
            validPosition,
            waypoints.Count);
        nextWaypointId++;
        waypoints.Add(waypoint);
        selectedWaypointIndex = waypoints.Count - 1;
        ResetPlannedDistances();
        RecalculateMissionDistance();
        statusMessage = "Waypoint added.";
        RefreshMissionVisualization();
        return true;
    }

    public bool AddWaypointAtDrone()
    {
        return droneController != null &&
               AddWaypoint(droneController.transform.position);
    }

    public bool AddWaypointAtDestination()
    {
        return pathfindingManager != null &&
               AddWaypoint(pathfindingManager.DestinationPosition);
    }

    public bool RemoveWaypoint(int index)
    {
        if (state != MissionState.Idle && state != MissionState.Aborted &&
            state != MissionState.Completed)
        {
            statusMessage = "Stop the mission before editing waypoints.";
            return false;
        }

        if (index < 0 || index >= waypoints.Count)
        {
            statusMessage = "No waypoint selected.";
            return false;
        }

        waypoints.RemoveAt(index);
        selectedWaypointIndex = Mathf.Clamp(selectedWaypointIndex, -1, waypoints.Count - 1);
        ResetPlannedDistances();
        NormalizeOrders();
        RecalculateMissionDistance();
        currentWaypointIndex = -1;
        statusMessage = "Waypoint removed.";
        RefreshMissionVisualization();
        return true;
    }

    public bool RemoveLastWaypoint()
    {
        return RemoveWaypoint(waypoints.Count - 1);
    }

    public void ClearMission()
    {
        if (state == MissionState.Navigating ||
            state == MissionState.Hovering ||
            state == MissionState.Paused ||
            state == MissionState.Landing)
        {
            AbortMission();
        }

        waypoints.Clear();
        plannedLegDistances.Clear();
        currentWaypointIndex = -1;
        selectedWaypointIndex = -1;
        totalMissionDistance = 0f;
        missionElapsedTime = 0f;
        hoverRemaining = 0f;
        statusMessage = "Mission cleared.";
        state = MissionState.Idle;
        RefreshMissionVisualization();
    }

    public bool MoveWaypoint(int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || fromIndex >= waypoints.Count ||
            toIndex < 0 || toIndex >= waypoints.Count)
        {
            return false;
        }

        MissionWaypoint moved = waypoints[fromIndex];
        waypoints.RemoveAt(fromIndex);
        waypoints.Insert(toIndex, moved);
        ResetPlannedDistances();
        NormalizeOrders();
        RecalculateMissionDistance();
        RefreshMissionVisualization();
        return true;
    }

    public bool SelectWaypoint(int index)
    {
        if (index < 0 || index >= waypoints.Count)
        {
            return false;
        }

        selectedWaypointIndex = index;
        RefreshMissionVisualization();
        return true;
    }

    public void SelectNextWaypoint()
    {
        if (waypoints.Count == 0)
        {
            return;
        }

        SelectWaypoint((selectedWaypointIndex + 1 + waypoints.Count) % waypoints.Count);
    }

    public void SelectPreviousWaypoint()
    {
        if (waypoints.Count == 0)
        {
            return;
        }

        SelectWaypoint((selectedWaypointIndex - 1 + waypoints.Count) % waypoints.Count);
    }

    public bool RemoveSelectedWaypoint()
    {
        return RemoveWaypoint(selectedWaypointIndex);
    }

    public void SetWaypointHoverDuration(int index, float seconds)
    {
        if (index >= 0 && index < waypoints.Count)
        {
            waypoints[index].hoverDuration = Mathf.Max(0f, seconds);
        }
    }

    public bool StartMission()
    {
        ResolveReferences();
        if (state == MissionState.Navigating ||
            state == MissionState.Hovering ||
            state == MissionState.Landing ||
            state == MissionState.Paused)
        {
            return false;
        }

        if (waypoints.Count == 0)
        {
            FailMission("Add at least one valid waypoint.");
            return false;
        }

        for (int i = 0; i < waypoints.Count; i++)
        {
            if (!TryValidateWaypoint(
                    waypoints[i].position,
                    out Vector3 validPosition,
                    out string reason))
            {
                FailMission("Waypoint " + waypoints[i].id + ": " + reason);
                return false;
            }

            waypoints[i].position = validPosition;
            waypoints[i].completed = false;
        }

        missionElapsedTime = 0f;
        currentWaypointIndex = 0;
        selectedWaypointIndex = 0;
        if (!PreparePlannedRoutes())
        {
            return false;
        }
        state = MissionState.Preparing;
        statusMessage = "Preparing mission.";
        RefreshMissionVisualization();
        StartCurrentWaypoint();
        return state == MissionState.Navigating;
    }

    public void PauseMission()
    {
        if (state != MissionState.Navigating &&
            state != MissionState.Hovering &&
            state != MissionState.Landing)
        {
            return;
        }

        stateBeforePause = state;
        pathFollower?.PauseFlight();
        state = MissionState.Paused;
        statusMessage = "Mission paused.";
    }

    public void ResumeMission()
    {
        if (state != MissionState.Paused)
        {
            return;
        }

        state = stateBeforePause;
        if (state == MissionState.Navigating ||
            state == MissionState.Landing)
        {
            pathFollower?.ResumeFlight();
        }
        statusMessage = "Mission resumed.";
    }

    public void AbortMission()
    {
        if (!IsActive)
        {
            return;
        }

        pathFollower?.StopFlight();
        pathFollower?.SetMissionHold(false);
        if (droneController != null)
        {
            droneController.ManualControlEnabled = true;
        }

        state = MissionState.Aborted;
        statusMessage = "Mission aborted.";
        hoverRemaining = 0f;
        currentWaypointIndex = Mathf.Clamp(currentWaypointIndex, -1, waypoints.Count - 1);
        RefreshMissionVisualization();
    }

    public void ResetMission()
    {
        AbortMission();
        for (int i = 0; i < waypoints.Count; i++)
        {
            waypoints[i].completed = false;
        }
        currentWaypointIndex = -1;
        selectedWaypointIndex = -1;
        missionElapsedTime = 0f;
        hoverRemaining = 0f;
        state = MissionState.Idle;
        statusMessage = "Mission reset.";
        RefreshMissionVisualization();
    }

    public void ToggleMissionVisualization()
    {
        missionVisualizationEnabled = !missionVisualizationEnabled;
        RefreshMissionVisualization();
    }

    private void StartCurrentWaypoint()
    {
        if (currentWaypointIndex < 0 || currentWaypointIndex >= waypoints.Count)
        {
            CompleteMission();
            return;
        }

        MissionWaypoint waypoint = waypoints[currentWaypointIndex];
        Vector3 start = droneController != null
            ? droneController.transform.position
            : pathfindingManager.StartPosition;
        state = MissionState.TakingOff;
        PathfindingResult result = pathfindingManager != null
            ? pathfindingManager.PlanPath(start, waypoint.position, true)
            : null;

        if (result == null || !result.success || result.waypoints.Count == 0)
        {
            FailMission("Waypoint " + waypoint.id + " is unreachable.");
            return;
        }

        EnsurePlannedDistanceCapacity();
        plannedLegDistances[currentWaypointIndex] = result.pathLength;
        RecalculateMissionDistance();

        pathFollower.SetMissionHold(false);
        if (!pathFollower.ReplaceRoute(result.waypoints))
        {
            pathFollower.BeginFlight(result.waypoints);
        }

        if (!pathFollower.IsFlying)
        {
            FailMission("Unable to start route to waypoint " + waypoint.id + ".");
            return;
        }

        state = MissionState.Navigating;
        statusMessage = "Navigating to " + waypoint.id + ".";
        RefreshMissionVisualization();
    }

    private void HandleWaypointReached(PathFollower follower)
    {
        if (state != MissionState.Navigating ||
            currentWaypointIndex < 0 ||
            currentWaypointIndex >= waypoints.Count)
        {
            return;
        }

        MissionWaypoint waypoint = waypoints[currentWaypointIndex];
        waypoint.completed = true;
        hoverRemaining = waypoint.hoverDuration;
        follower.SetMissionHold(true);
        state = MissionState.Hovering;
        statusMessage = "Hovering at " + waypoint.id + ".";
        RefreshMissionVisualization();
    }

    private void ContinueAfterHover()
    {
        if (currentWaypointIndex >= waypoints.Count - 1)
        {
            state = MissionState.Landing;
            statusMessage = "Landing.";
            if (pathFollower == null ||
                !pathFollower.BeginMissionLanding(GetLandingTargetY(), 2f))
            {
                CompleteMission();
            }
            return;
        }

        currentWaypointIndex++;
        state = MissionState.Preparing;
        StartCurrentWaypoint();
    }

    private void CompleteMission()
    {
        state = MissionState.Completed;
        statusMessage = "Mission completed.";
        if (droneController != null)
        {
            droneController.ManualControlEnabled = true;
        }
        RefreshMissionVisualization();
    }

    private void HandleLandingCompleted(PathFollower follower)
    {
        if (state != MissionState.Landing)
        {
            return;
        }

        follower.SetMissionHold(false);
        if (droneController != null)
        {
            droneController.ManualControlEnabled = true;
        }
        state = MissionState.Completed;
        statusMessage = "Mission completed.";
        RefreshMissionVisualization();
    }

    private void FailMission(string message)
    {
        pathFollower?.StopFlight();
        pathFollower?.SetMissionHold(false);
        if (droneController != null)
        {
            droneController.ManualControlEnabled = true;
        }
        state = MissionState.Failed;
        statusMessage = message;
        RefreshMissionVisualization();
    }

    private bool TryValidateWaypoint(
        Vector3 requested,
        out Vector3 validPosition,
        out string reason)
    {
        validPosition = requested;
        reason = string.Empty;
        if (gridManager == null)
        {
            reason = "Grid system unavailable.";
            return false;
        }

        validPosition.y = gridManager.FlightAltitude;
        GridNode node = gridManager.GetNodeFromWorldPosition(validPosition);
        if (node == null)
        {
            reason = "Position is outside the navigation grid.";
            return false;
        }
        if (!node.walkable)
        {
            reason = "Position is occupied or outside UAV clearance.";
            return false;
        }

        int hitCount = Physics.OverlapSphereNonAlloc(
            validPosition,
            gridManager.CellSize * 0.35f,
            validationHits,
            pathfindingManager != null ? pathfindingManager.ObstacleLayerMask : ~0,
            QueryTriggerInteraction.Ignore);
        for (int i = 0; i < hitCount; i++)
        {
            Collider collider = validationHits[i];
            if (collider != null && droneController != null &&
                (collider.transform == droneController.transform ||
                 collider.transform.IsChildOf(droneController.transform)))
            {
                continue;
            }

            if (collider != null && IsNavigationObstacle(collider.transform))
            {
                reason = "Position is too close to an obstacle.";
                return false;
            }
        }

        validPosition = node.worldPosition;
        return true;
    }

    private void NormalizeOrders()
    {
        for (int i = 0; i < waypoints.Count; i++)
        {
            waypoints[i].order = i;
        }
    }

    private void RecalculateMissionDistance()
    {
        totalMissionDistance = 0f;
        for (int i = 0; i < waypoints.Count; i++)
        {
            totalMissionDistance += GetLegDistance(i);
        }
    }

    private bool PreparePlannedRoutes()
    {
        if (pathfindingManager == null || droneController == null)
        {
            FailMission("Mission navigation systems are unavailable.");
            return false;
        }

        plannedLegDistances.Clear();
        Vector3 start = droneController.transform.position;
        for (int i = 0; i < waypoints.Count; i++)
        {
            PathfindingResult result = pathfindingManager.PlanPath(
                start,
                waypoints[i].position,
                false);
            if (result == null || !result.success || result.waypoints.Count == 0)
            {
                FailMission("Waypoint " + waypoints[i].id + " is unreachable.");
                return false;
            }

            plannedLegDistances.Add(result.pathLength);
            start = waypoints[i].position;
        }

        RecalculateMissionDistance();
        return true;
    }

    private void EnsurePlannedDistanceCapacity()
    {
        while (plannedLegDistances.Count < waypoints.Count)
        {
            plannedLegDistances.Add(-1f);
        }
    }

    private void ResetPlannedDistances()
    {
        plannedLegDistances.Clear();
        for (int i = 0; i < waypoints.Count; i++)
        {
            plannedLegDistances.Add(-1f);
        }
    }

    private float GetLegDistance(int index)
    {
        if (index < 0 || index >= waypoints.Count)
        {
            return 0f;
        }

        if (index < plannedLegDistances.Count && plannedLegDistances[index] >= 0f)
        {
            return plannedLegDistances[index];
        }

        Vector3 start = index == 0 && droneController != null
            ? droneController.transform.position
            : waypoints[index - 1].position;
        return Vector3.Distance(start, waypoints[index].position);
    }

    private void RefreshMissionVisualization()
    {
        if (pathVisualizer != null)
        {
            pathVisualizer.SetMissionWaypoints(
                waypoints,
                currentWaypointIndex,
                missionVisualizationEnabled);
        }
    }

    private void ResolveReferences()
    {
        if (referencesResolved &&
            pathfindingManager != null &&
            gridManager != null &&
            pathFollower != null &&
            droneController != null &&
            pathVisualizer != null)
        {
            return;
        }

        if (pathfindingManager == null)
            pathfindingManager = FindFirstObjectByType<PathfindingManager>();
        if (gridManager == null)
            gridManager = FindFirstObjectByType<GridManager>();
        if (pathFollower == null)
            pathFollower = FindFirstObjectByType<PathFollower>();
        if (droneController == null)
            droneController = FindFirstObjectByType<DroneController>();
        if (pathVisualizer == null)
            pathVisualizer = FindFirstObjectByType<PathVisualizer>();
        SubscribeToFollowerEvents();
        referencesResolved = true;
    }

    private void SubscribeToFollowerEvents()
    {
        if (followerEventsSubscribed || pathFollower == null)
        {
            return;
        }

        pathFollower.DestinationReached += HandleWaypointReached;
        pathFollower.LandingCompleted += HandleLandingCompleted;
        followerEventsSubscribed = true;
    }

    private float GetLandingTargetY()
    {
        float halfHeight = 0.5f;
        if (droneController != null)
        {
            Collider collider = droneController.GetComponent<Collider>();
            if (collider != null)
            {
                halfHeight = Mathf.Max(0.1f, collider.bounds.extents.y);
            }

            RaycastHit[] hits = Physics.RaycastAll(
                droneController.transform.position,
                Vector3.down,
                100f,
                ~0,
                QueryTriggerInteraction.Ignore);
            float highestSurface = float.NegativeInfinity;
            for (int i = 0; i < hits.Length; i++)
            {
                Transform hitTransform = hits[i].collider != null
                    ? hits[i].collider.transform
                    : null;
                if (hitTransform != null &&
                    IsLandingSurface(hitTransform) &&
                    hits[i].point.y > highestSurface)
                {
                    highestSurface = hits[i].point.y;
                }
            }

            if (!float.IsNegativeInfinity(highestSurface))
            {
                return highestSurface + halfHeight;
            }
        }

        return (gridManager != null ? gridManager.transform.position.y : 0f) + halfHeight;
    }

    private static bool IsNavigationObstacle(Transform candidate)
    {
        Transform current = candidate;
        while (current != null)
        {
            if (current.name == "Buildings" ||
                current.name == "Obstacles" ||
                current.name.StartsWith("UserObstacle_"))
            {
                return true;
            }
            current = current.parent;
        }
        return false;
    }

    private static bool IsLandingSurface(Transform candidate)
    {
        Transform current = candidate;
        while (current != null)
        {
            if (current.name == "Ground" || current.name == "LandingPads")
            {
                return true;
            }
            current = current.parent;
        }
        return false;
    }

    private void OnDestroy()
    {
        if (followerEventsSubscribed && pathFollower != null)
        {
            pathFollower.DestinationReached -= HandleWaypointReached;
            pathFollower.LandingCompleted -= HandleLandingCompleted;
            followerEventsSubscribed = false;
        }
    }
}
