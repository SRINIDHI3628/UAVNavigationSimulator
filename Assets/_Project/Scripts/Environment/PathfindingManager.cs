using System.Collections.Generic;
using UnityEngine;

public enum PathfindingAlgorithm
{
    AStar,
    Dijkstra
}

[System.Serializable]
public sealed class PathfindingComparisonResult
{
    public string algorithmName;
    public PathfindingResult pathResult;
    public bool success;
    public float pathLength;
    public int exploredNodeCount;
    public int generatedNodeCount;
    public float executionMilliseconds;
    public int waypointCount;

    public PathfindingComparisonResult(string name, PathfindingResult result)
    {
        algorithmName = name;
        pathResult = result;
        success = result != null && result.success;
        pathLength = result != null ? result.pathLength : 0f;
        exploredNodeCount = result != null ? result.exploredNodeCount : 0;
        generatedNodeCount = result != null ? result.generatedNodeCount : 0;
        executionMilliseconds = result != null ? result.executionMilliseconds : 0f;
        waypointCount = result != null ? result.waypoints.Count : 0;
    }
}

[System.Serializable]
public sealed class PathfindingComparisonReport
{
    public PathfindingComparisonResult aStar;
    public PathfindingComparisonResult dijkstra;
    public Vector3 startPosition;
    public Vector3 destinationPosition;
    public bool usedIdenticalGrid;
    public bool equalOptimalPathCost;
    public float pathLengthDifference;

    public PathfindingComparisonReport(
        PathfindingComparisonResult aStarResult,
        PathfindingComparisonResult dijkstraResult,
        Vector3 start,
        Vector3 destination)
    {
        aStar = aStarResult;
        dijkstra = dijkstraResult;
        startPosition = start;
        destinationPosition = destination;
        usedIdenticalGrid = true;
        pathLengthDifference = Mathf.Abs(aStar.pathLength - dijkstra.pathLength);
        equalOptimalPathCost =
            aStar.success &&
            dijkstra.success &&
            pathLengthDifference <= 0.001f;
    }
}

public class PathfindingManager : MonoBehaviour
{
    [Header("Systems")]
    [SerializeField] private GridManager gridManager;
    [SerializeField] private AStarPathfinder aStarPathfinder;
    [SerializeField] private DijkstraPathfinder dijkstraPathfinder;
    [SerializeField] private PathVisualizer pathVisualizer;
    [SerializeField] private PathFollower pathFollower;

    [Header("Scene References")]
    [SerializeField] private DroneController drone;
    [SerializeField] private Transform startMarker;
    [SerializeField] private Transform destinationMarker;

    [Header("Planning")]
    [SerializeField] private PathfindingAlgorithm selectedAlgorithm = PathfindingAlgorithm.AStar;
    [SerializeField] private bool planOnStart = true;
    [SerializeField, Min(0.1f)] private float landingDescentSpeed = 2.5f;

    [Header("Dynamic Obstacle Avoidance")]
    [SerializeField] private bool automaticReplanning = true;
    [SerializeField, Min(0.1f)] private float forwardDetectionDistance = 5f;
    [SerializeField, Min(0.05f)] private float detectionSphereRadius = 0.85f;
    [SerializeField, Min(0f)] private float droneSafetyMargin = 0.35f;
    [SerializeField] private LayerMask obstacleMask = ~0;
    [SerializeField, Min(0.1f)] private float replanCooldown = 1.25f;
    [SerializeField, Min(0.05f)] private float obstacleCheckInterval = 0.15f;
    [SerializeField, Min(0)] private int maximumReplans = 20;

    private PathfindingResult lastResult;
    private Vector3 lastStart;
    private Vector3 lastDestination;
    private PathfindingComparisonReport lastComparison;
    private float nextObstacleCheckTime;
    private float nextReplanTime;
    private bool obstacleRefreshPending;
    private bool replanInProgress;
    private int replanCount;
    private Collider lastDetectedObstacle;
    private float lastDetectedObstacleTime = -10f;
    private readonly RaycastHit[] detectionHits = new RaycastHit[32];
    private string replanningStatus = string.Empty;

    public PathfindingAlgorithm SelectedAlgorithm => selectedAlgorithm;
    public PathfindingResult LastResult => lastResult;
    public PathfindingComparisonReport LastComparison => lastComparison;
    public PathVisualizer PathVisualizer => pathVisualizer;
    public LayerMask ObstacleLayerMask => obstacleMask;
    public int ReplanCount => replanCount;
    public bool ReplanningInProgress => replanInProgress;
    public string ReplanningStatus => replanningStatus;

    private void Awake()
    {
        ResolveReferences();
    }

    private void Start()
    {
        if (planOnStart)
        {
            PlanPath();
        }
    }

    private void Update()
    {
        if (!automaticReplanning || pathFollower == null || !pathFollower.IsFlying)
        {
            return;
        }

        if (Time.time >= nextObstacleCheckTime)
        {
            nextObstacleCheckTime = Time.time + obstacleCheckInterval;
            DetectForwardObstacle();
        }

        if (obstacleRefreshPending && Time.time >= nextReplanTime)
        {
            TryReplan();
        }
    }

    public void PlanPath()
    {
        ResolveReferences();

        if (gridManager == null)
        {
            return;
        }

        gridManager.RegenerateGrid();

        Vector3 start = GetMarkerPosition(startMarker, drone != null ? drone.transform.position : transform.position);
        Vector3 destination = GetMarkerPosition(
            destinationMarker,
            start + Vector3.forward * gridManager.CellSize * 10f);

        lastStart = start;
        lastDestination = destination;

        if (selectedAlgorithm == PathfindingAlgorithm.Dijkstra)
        {
            lastResult = dijkstraPathfinder != null
                ? dijkstraPathfinder.FindPath(start, destination)
                : null;
        }
        else
        {
            lastResult = aStarPathfinder != null
                ? aStarPathfinder.FindPath(start, destination)
                : null;
        }

        if (pathVisualizer != null)
        {
            pathVisualizer.SetAlgorithm(selectedAlgorithm);
            pathVisualizer.Visualize(lastResult, start, destination);
        }
    }

    public PathfindingResult PlanPath(Vector3 start, Vector3 destination)
    {
        return PlanPath(start, destination, true);
    }

    public PathfindingResult PlanPath(
        Vector3 start,
        Vector3 destination,
        bool visualize)
    {
        ResolveReferences();
        if (gridManager == null)
        {
            return null;
        }

        gridManager.RefreshObstacleStates();
        lastStart = start;
        lastDestination = destination;
        lastResult = FindPathUsingSelectedAlgorithm(start, destination);

        if (visualize && pathVisualizer != null)
        {
            pathVisualizer.SetAlgorithm(selectedAlgorithm);
            pathVisualizer.Visualize(lastResult, start, destination);
        }

        return lastResult;
    }

    private PathfindingResult FindPathUsingSelectedAlgorithm(Vector3 start, Vector3 destination)
    {
        return selectedAlgorithm == PathfindingAlgorithm.Dijkstra
            ? dijkstraPathfinder != null
                ? dijkstraPathfinder.FindPath(start, destination)
                : null
            : aStarPathfinder != null
                ? aStarPathfinder.FindPath(start, destination)
                : null;
    }

    public PathfindingComparisonReport CompareAlgorithms()
    {
        ResolveReferences();
        if (gridManager == null || aStarPathfinder == null || dijkstraPathfinder == null)
        {
            lastComparison = null;
            return null;
        }

        if (gridManager.Nodes == null)
        {
            gridManager.RegenerateGrid();
        }
        else
        {
            gridManager.RefreshObstacleStates();
        }

        Vector3 start = GetMarkerPosition(
            startMarker,
            drone != null ? drone.transform.position : transform.position);
        Vector3 destination = GetMarkerPosition(
            destinationMarker,
            start + Vector3.forward * gridManager.CellSize * 10f);

        lastStart = start;
        lastDestination = destination;

        // Both searches run against the same already-generated node occupancy.
        PathfindingResult aStarResult = aStarPathfinder.FindPath(start, destination);
        PathfindingResult dijkstraResult = dijkstraPathfinder.FindPath(start, destination);
        lastComparison = new PathfindingComparisonReport(
            new PathfindingComparisonResult("A*", aStarResult),
            new PathfindingComparisonResult("Dijkstra", dijkstraResult),
            start,
            destination);
        return lastComparison;
    }

    public void VisualizeComparisonAStar()
    {
        if (lastComparison == null)
        {
            CompareAlgorithms();
        }
        pathVisualizer?.VisualizeComparison(lastComparison, true);
    }

    public void VisualizeComparisonDijkstra()
    {
        if (lastComparison == null)
        {
            CompareAlgorithms();
        }
        pathVisualizer?.VisualizeComparison(lastComparison, false);
    }

    public void StartAutonomousFlight()
    {
        if (lastResult == null)
        {
            PlanPath();
        }

        if (pathFollower != null && lastResult != null && lastResult.success)
        {
            // Land on the surface under the final route point instead of
            // stopping the route at flight altitude.
            Vector3 finalWaypoint = lastResult.waypoints[lastResult.waypoints.Count - 1];
            Vector3 landingTarget = drone != null
                ? drone.GetGroundHoverPosition(finalWaypoint, finalWaypoint.y)
                : new Vector3(finalWaypoint.x, 0.5f, finalWaypoint.z);

            pathFollower.BeginFlight(
                lastResult.waypoints,
                true,
                landingTarget,
                landingDescentSpeed);
        }
    }

    /// <summary>
    /// Called by obstacle placement/removal. A route is only replaced if the
    /// refreshed occupancy or forward safety check shows it is affected.
    /// </summary>
    public void NotifyObstacleChanged()
    {
        obstacleRefreshPending = true;
        replanningStatus = "OBSTACLE DETECTED";

        if (pathFollower == null || !pathFollower.IsFlying)
        {
            PlanPath();
            replanningStatus = string.Empty;
        }
    }

    public void ForceReplan()
    {
        obstacleRefreshPending = true;
        nextReplanTime = 0f;
    }

    public void StopAutonomousFlight()
    {
        if (pathFollower != null)
        {
            pathFollower.StopFlight();
        }
    }

    public void ResetSimulation()
    {
        StopAutonomousFlight();

        if (pathFollower != null)
        {
            pathFollower.ResetFlight();
        }
        else if (drone != null)
        {
            drone.ResetDrone();
        }

        if (pathVisualizer != null)
        {
            pathVisualizer.ClearVisualization();
        }

        PlanPath();
        replanCount = 0;
        obstacleRefreshPending = false;
        replanningStatus = string.Empty;
    }

    public void SelectAlgorithm()
    {
        selectedAlgorithm = selectedAlgorithm == PathfindingAlgorithm.AStar
            ? PathfindingAlgorithm.Dijkstra
            : PathfindingAlgorithm.AStar;
        PlanPath();
    }

    public void SelectAlgorithm(PathfindingAlgorithm algorithm)
    {
        selectedAlgorithm = algorithm;
        PlanPath();
    }

    public void SelectAlgorithm(string algorithmName)
    {
        if (!string.IsNullOrEmpty(algorithmName) &&
            algorithmName.ToLowerInvariant().Contains("dijkstra"))
        {
            SelectAlgorithm(PathfindingAlgorithm.Dijkstra);
        }
        else
        {
            SelectAlgorithm(PathfindingAlgorithm.AStar);
        }
    }

    public Vector3 StartPosition => lastStart;
    public Vector3 DestinationPosition => lastDestination;

    private void ResolveReferences()
    {
        if (gridManager == null)
        {
            gridManager = FindFirstObjectByType<GridManager>();
        }
        if (aStarPathfinder == null)
        {
            aStarPathfinder = FindFirstObjectByType<AStarPathfinder>();
        }
        if (dijkstraPathfinder == null)
        {
            dijkstraPathfinder = FindFirstObjectByType<DijkstraPathfinder>();
        }
        if (pathVisualizer == null)
        {
            pathVisualizer = FindFirstObjectByType<PathVisualizer>();
        }
        if (pathFollower == null)
        {
            pathFollower = FindFirstObjectByType<PathFollower>();
        }
        if (drone == null)
        {
            drone = FindFirstObjectByType<DroneController>();
        }
        if (startMarker == null)
        {
            GameObject startObject = GameObject.Find("StartLandingPad");
            if (startObject != null)
            {
                startMarker = startObject.transform;
            }
        }
        if (destinationMarker == null)
        {
            GameObject destinationObject = GameObject.Find("DestinationLandingPad");
            if (destinationObject != null)
            {
                destinationMarker = destinationObject.transform;
            }
        }
    }

    private void DetectForwardObstacle()
    {
        if (drone == null || pathFollower == null || replanInProgress ||
            pathFollower.IsDestinationLanding)
        {
            return;
        }

        Vector3 direction = pathFollower.CurrentVelocity;
        direction.y = 0f;
        if (direction.sqrMagnitude <= 0.01f)
        {
            direction = drone.transform.forward;
            direction.y = 0f;
        }
        if (direction.sqrMagnitude <= 0.01f)
        {
            return;
        }

        direction.Normalize();
        float radius = detectionSphereRadius + droneSafetyMargin;
        int hitCount = Physics.SphereCastNonAlloc(
            drone.transform.position,
            radius,
            direction,
            detectionHits,
            forwardDetectionDistance,
            obstacleMask,
            QueryTriggerInteraction.Ignore);

        for (int i = 0; i < hitCount; i++)
        {
            Collider hit = detectionHits[i].collider;
            if (hit == null || IsOwnCollider(hit) || !IsNavigationObstacle(hit.transform))
            {
                continue;
            }

            if (hit == lastDetectedObstacle &&
                Time.time - lastDetectedObstacleTime < replanCooldown)
            {
                return;
            }

            lastDetectedObstacle = hit;
            lastDetectedObstacleTime = Time.time;
            obstacleRefreshPending = true;
            replanningStatus = "OBSTACLE DETECTED";
            return;
        }
    }

    private void TryReplan()
    {
        if (replanInProgress || pathFollower == null || !pathFollower.IsFlying ||
            pathFollower.IsDestinationLanding)
        {
            return;
        }

        if (replanCount >= maximumReplans)
        {
            replanningStatus = "REPLAN LIMIT REACHED";
            pathFollower.StopFlight();
            obstacleRefreshPending = false;
            return;
        }

        replanInProgress = true;
        replanningStatus = "REPLANNING";
        nextReplanTime = Time.time + replanCooldown;

        if (gridManager != null)
        {
            gridManager.RefreshObstacleStates();
        }

        if (!RouteIsBlocked() && !ActiveRoutePhysicsBlocked())
        {
            obstacleRefreshPending = false;
            replanInProgress = false;
            replanningStatus = "AUTONOMOUS FLIGHT";
            return;
        }

        Vector3 currentPosition = drone != null ? drone.transform.position : lastStart;
        Vector3 destination = lastDestination;
        PathfindingResult replacement = FindPath(currentPosition, destination);
        if (replacement == null || !replacement.success || replacement.waypoints.Count == 0)
        {
            obstacleRefreshPending = false;
            replanInProgress = false;
            replanningStatus = "NO VALID ROUTE AVAILABLE";
            pathFollower.StopFlight();
            return;
        }

        List<Vector3> route = new List<Vector3>(replacement.waypoints.Count + 1);
        route.Add(currentPosition);
        route.AddRange(replacement.waypoints);

        bool wasPaused = pathFollower.IsPaused;
        if (!pathFollower.ReplaceRoute(route))
        {
            replanInProgress = false;
            replanningStatus = "NO VALID ROUTE AVAILABLE";
            pathFollower.StopFlight();
            return;
        }

        if (wasPaused)
        {
            pathFollower.PauseFlight();
        }

        lastStart = currentPosition;
        lastResult = replacement;
        replanCount++;
        obstacleRefreshPending = false;
        replanInProgress = false;
        replanningStatus = wasPaused ? "REPLANNED - PAUSED" : "AUTONOMOUS FLIGHT RESUMED";

        pathVisualizer?.SetAlgorithm(selectedAlgorithm);
        pathVisualizer?.Visualize(replacement, currentPosition, destination);
    }

    private PathfindingResult FindPath(Vector3 start, Vector3 destination)
    {
        if (selectedAlgorithm == PathfindingAlgorithm.Dijkstra)
        {
            return dijkstraPathfinder != null
                ? dijkstraPathfinder.FindPath(start, destination)
                : null;
        }

        return aStarPathfinder != null
            ? aStarPathfinder.FindPath(start, destination)
            : null;
    }

    private bool RouteIsBlocked()
    {
        if (lastResult == null || lastResult.waypoints == null || gridManager == null)
        {
            return true;
        }

        for (int i = 1; i < lastResult.waypoints.Count; i++)
        {
            GridNode node = gridManager.GetNodeFromWorldPosition(lastResult.waypoints[i]);
            if (node != null && !node.walkable)
            {
                return true;
            }
        }

        return false;
    }

    private bool ForwardSafetyCheck()
    {
        if (drone == null)
        {
            return false;
        }

        Vector3 direction = pathFollower != null ? pathFollower.CurrentVelocity : drone.transform.forward;
        direction.y = 0f;
        if (direction.sqrMagnitude <= 0.01f)
        {
            direction = drone.transform.forward;
            direction.y = 0f;
        }
        if (direction.sqrMagnitude <= 0.01f)
        {
            return false;
        }

        int hitCount = Physics.SphereCastNonAlloc(
            drone.transform.position,
            detectionSphereRadius + droneSafetyMargin,
            direction.normalized,
            detectionHits,
            forwardDetectionDistance,
            obstacleMask,
            QueryTriggerInteraction.Ignore);
        for (int i = 0; i < hitCount; i++)
        {
            Collider hit = detectionHits[i].collider;
            if (hit != null &&
                !IsOwnCollider(hit) &&
                IsNavigationObstacle(hit.transform))
            {
                return true;
            }
        }

        return false;
    }

    private bool ActiveRoutePhysicsBlocked()
    {
        if (drone == null || lastResult == null || lastResult.waypoints == null ||
            lastResult.waypoints.Count == 0)
        {
            return true;
        }

        Vector3 target = lastResult.waypoints[0];
        if (pathFollower != null &&
            pathFollower.CurrentWaypointIndex < lastResult.waypoints.Count)
        {
            target = lastResult.waypoints[pathFollower.CurrentWaypointIndex];
        }

        Vector3 direction = target - drone.transform.position;
        direction.y = 0f;
        float distance = direction.magnitude;
        if (distance <= 0.05f)
        {
            return false;
        }

        int hitCount = Physics.SphereCastNonAlloc(
            drone.transform.position,
            detectionSphereRadius + droneSafetyMargin,
            direction / distance,
            detectionHits,
            distance,
            obstacleMask,
            QueryTriggerInteraction.Ignore);

        for (int i = 0; i < hitCount; i++)
        {
            Collider hit = detectionHits[i].collider;
            if (hit != null &&
                !IsOwnCollider(hit) &&
                IsNavigationObstacle(hit.transform))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsOwnCollider(Collider hit)
    {
        return drone != null &&
               (hit.transform == drone.transform || hit.transform.IsChildOf(drone.transform));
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

    private Vector3 GetMarkerPosition(Transform marker, Vector3 fallback)
    {
        Vector3 result = marker != null ? marker.position : fallback;
        result.y = gridManager != null ? gridManager.FlightAltitude : result.y;
        return result;
    }
}
