using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

public enum SimulationFlightMode
{
    Manual,
    Autonomous
}

public enum AutonomousPointSelectionMode
{
    Start,
    Destination
}

public class SimulationManager : MonoBehaviour
{
    [Header("Existing Systems")]
    [SerializeField] private PathfindingManager pathfindingManager;
    [SerializeField] private GridManager gridManager;
    [SerializeField] private PathFollower pathFollower;
    [SerializeField] private DroneController droneController;
    [SerializeField] private CameraManager cameraManager;
    [SerializeField] private ObstaclePlacementManager obstaclePlacementManager;
    [SerializeField] private CollisionManager collisionManager;
    [SerializeField] private EnvironmentLightingController lightingController;
    [SerializeField] private DroneSensorSystem sensorSystem;
    [SerializeField] private DroneLocalAvoidance localAvoidance;
    [SerializeField] private MissionManager missionManager;

    [Header("Simulation")]
    [SerializeField] private SimulationFlightMode flightMode = SimulationFlightMode.Manual;
    [SerializeField, Range(0.5f, 3f)] private float simulationSpeed = 1f;

    [Header("Interactive Route Selection")]
    [SerializeField] private AutonomousPointSelectionMode pointSelectionMode =
        AutonomousPointSelectionMode.Start;
    [SerializeField] private bool pointSelectionEnabled;
    [SerializeField] private Transform ground;
    [SerializeField, Min(10f)] private float pointSelectionRayDistance = 1000f;

    private Vector3 lastDronePosition;
    private float distanceTravelled;
    private float flightDuration;
    private string flightStatus = "READY";
    private bool hasSelectedStart;
    private bool hasSelectedDestination;
    private Vector3 selectedStartPosition;
    private Vector3 selectedDestinationPosition;
    private string selectionStatus = "Select a start point.";
    private bool selectionCameraStored;
    private CameraManager.CameraMode cameraModeBeforePointSelection;
    private bool initialized;
    private bool wasFollowerFlying;

    public PathfindingManager PathfindingManager => pathfindingManager;
    public PathFollower PathFollower => pathFollower;
    public DroneController DroneController => droneController;
    public SimulationFlightMode FlightMode => flightMode;
    public float SimulationSpeed => simulationSpeed;
    public float DistanceTravelled => distanceTravelled;
    public float FlightDuration => flightDuration;
    public string FlightStatus => flightStatus;
    public int CollisionCount => collisionManager != null ? collisionManager.CollisionCount : 0;
    public bool CollisionActive => collisionManager != null && collisionManager.HasCollision;
    public int ReplanCount => pathfindingManager != null ? pathfindingManager.ReplanCount : 0;
    public ObstacleType SelectedObstacleType =>
        obstaclePlacementManager != null
            ? obstaclePlacementManager.SelectedObstacleType
            : ObstacleType.Building;
    public DroneSensorSystem SensorSystem => sensorSystem;
    public DroneLocalAvoidance LocalAvoidance => localAvoidance;
    public int SuccessfulLocalAvoidances =>
        localAvoidance != null ? localAvoidance.SuccessfulAvoidanceCount : 0;
    public MissionManager Mission => missionManager;
    public AutonomousPointSelectionMode PointSelectionMode => pointSelectionMode;
    public bool PointSelectionEnabled => pointSelectionEnabled;
    public bool HasSelectedStart => hasSelectedStart;
    public bool HasSelectedDestination => hasSelectedDestination;
    public bool HasCompletePointSelection => hasSelectedStart && hasSelectedDestination;
    public Vector3 SelectedStartPosition => selectedStartPosition;
    public Vector3 SelectedDestinationPosition => selectedDestinationPosition;
    public string SelectionStatus => selectionStatus;
    public string SelectionModeLabel =>
        pointSelectionMode == AutonomousPointSelectionMode.Start
            ? "SELECT START"
            : "SELECT DESTINATION";
    public bool CanReturnToPreviousCamera => selectionCameraStored;

    private void Awake()
    {
        ResolveReferences();

        if (collisionManager != null && !initialized)
        {
            collisionManager.CollisionDetected += HandleCollision;
        }

        initialized = true;
        Time.timeScale = simulationSpeed;
    }

    private void Start()
    {
        if (droneController != null)
        {
            lastDronePosition = droneController.transform.position;
            droneController.ManualControlEnabled = true;
        }

        flightMode = SimulationFlightMode.Manual;
        flightStatus = "READY";
        wasFollowerFlying = false;
    }

    private void Update()
    {
        HandlePointSelectionInput();

        if (droneController != null)
        {
            distanceTravelled += Vector3.Distance(
                droneController.transform.position,
                lastDronePosition);
            lastDronePosition = droneController.transform.position;
        }

        if (flightMode == SimulationFlightMode.Autonomous &&
            pathFollower != null &&
            pathFollower.IsFlying &&
            !pathFollower.IsPaused)
        {
            flightDuration += Time.deltaTime;
            if (localAvoidance != null &&
                localAvoidance.State != DroneLocalAvoidanceState.NormalFollowing)
            {
                flightStatus = localAvoidance.Status;
            }
            else if (pathfindingManager == null ||
                     string.IsNullOrEmpty(pathfindingManager.ReplanningStatus))
            {
                flightStatus = "AUTONOMOUS FLIGHT";
            }
            else
            {
                flightStatus = pathfindingManager.ReplanningStatus;
            }
        }

        if (wasFollowerFlying &&
            pathFollower != null &&
            !pathFollower.IsFlying &&
            flightMode == SimulationFlightMode.Autonomous &&
            pathFollower.State == PathFollowerState.DestinationReached)
        {
            flightStatus = "DESTINATION REACHED";
        }

        wasFollowerFlying = pathFollower != null && pathFollower.IsFlying;

        if (missionManager != null &&
            missionManager.State != MissionState.Idle)
        {
            flightStatus = missionManager.DisplayStatus;
        }
    }

    private void OnDisable()
    {
        if (collisionManager != null)
        {
            collisionManager.CollisionDetected -= HandleCollision;
        }

        Time.timeScale = 1f;
    }

    public void SetManualMode()
    {
        if (missionManager != null && missionManager.IsActive)
        {
            missionManager.AbortMission();
        }
        StopAutonomousFlight();
        flightMode = SimulationFlightMode.Manual;
        if (droneController != null)
        {
            droneController.ManualControlEnabled = true;
        }

        flightStatus = "MANUAL CONTROL";
    }

    public void SetAutonomousMode()
    {
        flightMode = SimulationFlightMode.Autonomous;
        if (droneController != null)
        {
            droneController.ManualControlEnabled = false;
        }

        flightStatus = "AUTONOMOUS READY";
    }

    public void PlanRoute()
    {
        ResolveReferences();
        if (HasCompletePointSelection)
        {
            GenerateSelectedPath();
            return;
        }

        pathfindingManager?.PlanPath();
        flightStatus = "ROUTE PLANNED";
    }

    public void StartAutonomousFlight()
    {
        if (HasCompletePointSelection)
        {
            StartSelectedAutonomousFlight();
            return;
        }

        ResolveReferences();
        SetAutonomousMode();
        ResetFlightMetrics();
        localAvoidance?.ResetAvoidance();
        pathfindingManager?.StartAutonomousFlight();

        if (pathFollower == null || !pathFollower.IsFlying)
        {
            flightStatus = "NO VALID ROUTE";
        }
        else
        {
            flightStatus = "AUTONOMOUS FLIGHT";
        }
    }

    public void SelectStartPointMode()
    {
        if (!BeginPointSelectionCamera())
        {
            return;
        }

        pointSelectionEnabled = true;
        pointSelectionMode = AutonomousPointSelectionMode.Start;
        DisableObstaclePlacement();
        selectionStatus = "Click a valid ground cell for START.";
        flightStatus = "START SELECTION";
    }

    public void SelectDestinationPointMode()
    {
        if (!BeginPointSelectionCamera())
        {
            return;
        }

        pointSelectionEnabled = true;
        pointSelectionMode = AutonomousPointSelectionMode.Destination;
        DisableObstaclePlacement();
        selectionStatus = "Click a valid ground cell for DESTINATION.";
        flightStatus = "DESTINATION SELECTION";
    }

    public void DisablePointSelection()
    {
        pointSelectionEnabled = false;
        if (selectionCameraStored)
        {
            cameraManager?.EndTopDownSelectionFrame();
            cameraManager?.SetCameraMode(cameraModeBeforePointSelection);
            selectionCameraStored = false;
        }
    }

    public void ReturnToPreviousCamera()
    {
        if (!selectionCameraStored || pointSelectionEnabled)
        {
            return;
        }

        pointSelectionEnabled = false;
        cameraManager?.EndTopDownSelectionFrame();
        cameraManager?.SetCameraMode(cameraModeBeforePointSelection);
        selectionCameraStored = false;
        selectionStatus = HasCompletePointSelection
            ? "Points selected. Generate a route when ready."
            : "Point selection paused.";
    }

    public void ClearPointSelection()
    {
        if (missionManager != null && missionManager.IsActive)
        {
            selectionStatus = "Stop the active mission before clearing route points.";
            return;
        }

        if (pathFollower != null && pathFollower.IsFlying)
        {
            StopAutonomousFlight();
        }

        hasSelectedStart = false;
        hasSelectedDestination = false;
        selectedStartPosition = Vector3.zero;
        selectedDestinationPosition = Vector3.zero;
        selectionStatus = "Select a start point.";
        pathfindingManager?.PathVisualizer?.ClearVisualization();
        UpdateSelectionMarkers();
        flightStatus = "SELECTION CLEARED";
    }

    public void GenerateSelectedPath()
    {
        if (!ValidateSelectedPoints(out string validationMessage))
        {
            selectionStatus = validationMessage;
            flightStatus = "INVALID ROUTE";
            return;
        }

        PathfindingResult result = pathfindingManager != null
            ? pathfindingManager.PlanPath(
                selectedStartPosition,
                selectedDestinationPosition,
                true)
            : null;

        if (result == null || !result.success || result.waypoints.Count == 0)
        {
            selectionStatus = "No valid route exists between the selected cells.";
            flightStatus = "NO VALID ROUTE";
            UpdateSelectionMarkers();
            return;
        }

        selectionStatus = "Route valid: " + result.waypoints.Count + " cells.";
        flightStatus = "ROUTE GENERATED";
        UpdateSelectionMarkers();
    }

    public void StartSelectedAutonomousFlight()
    {
        if (missionManager != null && missionManager.IsActive)
        {
            selectionStatus = "Stop the active mission before starting a selected route.";
            return;
        }

        if (!ValidateSelectedPoints(out string validationMessage))
        {
            selectionStatus = validationMessage;
            flightStatus = "INVALID ROUTE";
            return;
        }

        bool routeMatchesSelection =
            pathfindingManager != null &&
            pathfindingManager.LastResult != null &&
            pathfindingManager.LastResult.success &&
            Vector3.Distance(pathfindingManager.StartPosition, selectedStartPosition) < 0.01f &&
            Vector3.Distance(pathfindingManager.DestinationPosition, selectedDestinationPosition) < 0.01f;

        if (!routeMatchesSelection)
        {
            GenerateSelectedPath();
        }

        if (pathfindingManager == null ||
            pathfindingManager.LastResult == null ||
            !pathfindingManager.LastResult.success)
        {
            return;
        }

        ResolveReferences();
        pathfindingManager.StopAutonomousFlight();
        SetAutonomousMode();
        droneController?.SetAutonomousStartPosition(selectedStartPosition);
        ResetFlightMetrics();
        localAvoidance?.ResetAvoidance();
        pathfindingManager.StartAutonomousFlight();

        if (pathFollower == null || !pathFollower.IsFlying)
        {
            flightStatus = "NO VALID ROUTE";
        }
        else
        {
            flightStatus = "AUTONOMOUS FLIGHT";
            selectionStatus = "Flying from selected START to DESTINATION.";
        }
    }

    public void PauseAutonomousFlight()
    {
        pathFollower?.PauseFlight();
        if (pathFollower != null && pathFollower.IsFlying)
        {
            flightStatus = "PAUSED";
        }
    }

    public void ResumeAutonomousFlight()
    {
        pathFollower?.ResumeFlight();
        if (pathFollower != null && pathFollower.IsFlying)
        {
            flightStatus = "AUTONOMOUS FLIGHT";
        }
    }

    public void StopAutonomousFlight()
    {
        pathfindingManager?.StopAutonomousFlight();
        localAvoidance?.ResetAvoidance();
        if (droneController != null)
        {
            droneController.ManualControlEnabled = true;
        }

        if (flightMode == SimulationFlightMode.Autonomous)
        {
            flightStatus = "STOPPED";
        }
    }

    public void ResetSimulation()
    {
        missionManager?.ResetMission();
        pathfindingManager?.ResetSimulation();
        pathFollower?.ResetFlight();
        localAvoidance?.ResetAvoidance();
        collisionManager?.ResetCollisionState();

        if (droneController != null)
        {
            droneController.ManualControlEnabled = true;
            lastDronePosition = droneController.transform.position;
        }

        flightMode = SimulationFlightMode.Manual;
        ResetFlightMetrics();
        DisablePointSelection();
        hasSelectedStart = false;
        hasSelectedDestination = false;
        selectedStartPosition = Vector3.zero;
        selectedDestinationPosition = Vector3.zero;
        selectionStatus = "Select a start point.";
        UpdateSelectionMarkers();
        flightStatus = "RESET";
    }

    public void SelectAStar()
    {
        pathfindingManager?.SelectAlgorithm(PathfindingAlgorithm.AStar);
        if (HasCompletePointSelection)
        {
            GenerateSelectedPath();
        }
        flightStatus = "A* SELECTED";
    }

    public void SelectDijkstra()
    {
        pathfindingManager?.SelectAlgorithm(PathfindingAlgorithm.Dijkstra);
        if (HasCompletePointSelection)
        {
            GenerateSelectedPath();
        }
        flightStatus = "DIJKSTRA SELECTED";
    }

    public void SelectAlgorithm()
    {
        pathfindingManager?.SelectAlgorithm();
    }

    public void SetFirstPersonCamera()
    {
        cameraManager?.SetCameraMode(CameraManager.CameraMode.FirstPerson);
    }

    public void SetThirdPersonCamera()
    {
        cameraManager?.SetCameraMode(CameraManager.CameraMode.ThirdPerson);
    }

    public void SetTopDownCamera()
    {
        cameraManager?.SetCameraMode(CameraManager.CameraMode.TopDown);
    }

    public void ToggleDayNight()
    {
        lightingController?.ToggleDayNight();
    }

    public void AddObstacleMode()
    {
        DisablePointSelection();
        obstaclePlacementManager?.EnableAddMode();
        flightStatus = "ADD OBSTACLE MODE";
    }

    public void RemoveObstacleMode()
    {
        DisablePointSelection();
        obstaclePlacementManager?.EnableRemoveMode();
        flightStatus = "REMOVE OBSTACLE MODE";
    }

    public void DisableObstacleMode()
    {
        obstaclePlacementManager?.DisableMode();
    }

    public void RegenerateGrid()
    {
        if (HasCompletePointSelection)
        {
            GenerateSelectedPath();
        }
        else
        {
            pathfindingManager?.PlanPath();
        }
        flightStatus = "GRID REGENERATED";
    }

    public void SelectBuildingObstacle() =>
        obstaclePlacementManager?.SelectObstacleType(ObstacleType.Building);

    public void SelectTreeObstacle() =>
        obstaclePlacementManager?.SelectObstacleType(ObstacleType.Tree);

    public void SelectPoleObstacle() =>
        obstaclePlacementManager?.SelectObstacleType(ObstacleType.Pole);

    public void SelectTemporaryObstacle() =>
        obstaclePlacementManager?.SelectObstacleType(ObstacleType.TemporaryStructure);

    public void CycleObstacleType() =>
        obstaclePlacementManager?.CycleObstacleType();

    public void RotateObstaclePlacement() =>
        obstaclePlacementManager?.RotatePlacement(15f);

    public void ToggleSensorVisualization() =>
        sensorSystem?.ToggleVisualization();

    public void AddMissionWaypointAtDrone()
    {
        missionManager?.AddWaypointAtDrone();
    }

    public void AddMissionWaypointAtDestination()
    {
        missionManager?.AddWaypointAtDestination();
    }

    public void RemoveLastMissionWaypoint()
    {
        missionManager?.RemoveLastWaypoint();
    }

    public void SelectNextMissionWaypoint() => missionManager?.SelectNextWaypoint();
    public void SelectPreviousMissionWaypoint() => missionManager?.SelectPreviousWaypoint();
    public void RemoveSelectedMissionWaypoint() => missionManager?.RemoveSelectedWaypoint();

    public void ClearMission() => missionManager?.ClearMission();
    public void StartMission() => missionManager?.StartMission();
    public void PauseMission() => missionManager?.PauseMission();
    public void ResumeMission() => missionManager?.ResumeMission();
    public void AbortMission() => missionManager?.AbortMission();
    public void ResetMission() => missionManager?.ResetMission();
    public void ToggleMissionVisualization() => missionManager?.ToggleMissionVisualization();

    public void ToggleGridVisualization() => pathfindingManager?.PathVisualizer?.ToggleGridVisibility();
    public void ToggleObstacleVisualization() => pathfindingManager?.PathVisualizer?.ToggleObstaclesVisibility();
    public void ToggleExploredVisualization() => pathfindingManager?.PathVisualizer?.ToggleExploredVisibility();
    public void ToggleRouteVisualization() => pathfindingManager?.PathVisualizer?.ToggleRouteVisibility();
    public void ToggleWaypointVisualization() => pathfindingManager?.PathVisualizer?.ToggleWaypointMarkers();
    public void ToggleSearchAnimation() => pathfindingManager?.PathVisualizer?.ToggleSearchAnimation();
    public void PlaySearchVisualization() => pathfindingManager?.PathVisualizer?.PlaySearchAnimation();
    public void PauseSearchVisualization() => pathfindingManager?.PathVisualizer?.PauseSearchAnimation();
    public void ResumeSearchVisualization() => pathfindingManager?.PathVisualizer?.ResumeSearchAnimation();
    public void SkipSearchVisualization() => pathfindingManager?.PathVisualizer?.SkipSearchAnimation();
    public void ClearVisualization() => pathfindingManager?.PathVisualizer?.ClearVisualization();
    public void CompareAStarVisualization() => pathfindingManager?.VisualizeComparisonAStar();
    public void CompareDijkstraVisualization() => pathfindingManager?.VisualizeComparisonDijkstra();
    public void SetSearchAnimationSpeed(float speed) => pathfindingManager?.PathVisualizer?.SetAnimationSpeed(speed);

    public void SetSimulationSpeed(float speed)
    {
        simulationSpeed = Mathf.Clamp(speed, 0.5f, 3f);
        Time.timeScale = simulationSpeed;
    }

    public string SelectedAlgorithmName =>
        pathfindingManager == null
            ? "A*"
            : pathfindingManager.SelectedAlgorithm == PathfindingAlgorithm.AStar
                ? "A*"
                : "Dijkstra";

    public float PathLength =>
        pathfindingManager?.LastResult != null
            ? pathfindingManager.LastResult.pathLength
            : 0f;

    public int ExploredNodes =>
        pathfindingManager?.LastResult != null
            ? pathfindingManager.LastResult.exploredNodeCount
            : 0;

    public float PathfindingMilliseconds =>
        pathfindingManager?.LastResult != null
            ? pathfindingManager.LastResult.executionMilliseconds
            : 0f;

    public int GeneratedNodes =>
        pathfindingManager?.LastResult != null
            ? pathfindingManager.LastResult.generatedNodeCount
            : 0;

    public int WaypointCount =>
        pathfindingManager?.LastResult != null
            ? pathfindingManager.LastResult.waypoints.Count
            : 0;

    public float RouteCompletionPercent =>
        pathfindingManager?.PathVisualizer != null
            ? pathfindingManager.PathVisualizer.RouteCompletionPercent
            : 0f;

    public float RemainingRouteDistance =>
        pathfindingManager?.PathVisualizer != null
            ? pathfindingManager.PathVisualizer.RemainingRouteDistance
            : 0f;

    private bool BeginPointSelectionCamera()
    {
        ResolveReferences();
        if (pathFollower != null && pathFollower.IsFlying)
        {
            selectionStatus = "Stop the current flight before entering point selection.";
            flightStatus = "AUTONOMOUS FLIGHT";
            return false;
        }

        if (!selectionCameraStored)
        {
            cameraModeBeforePointSelection = cameraManager != null
                ? cameraManager.CurrentMode
                : CameraManager.CameraMode.ThirdPerson;
            selectionCameraStored = true;
        }

        if (cameraManager != null)
        {
            Vector3 center = gridManager != null
                ? gridManager.transform.position
                : Vector3.zero;
            cameraManager.BeginTopDownSelectionFrame(center);
        }

        return true;
    }

    private void HandlePointSelectionInput()
    {
        if (!pointSelectionEnabled ||
            Mouse.current == null ||
            !Mouse.current.leftButton.wasPressedThisFrame)
        {
            return;
        }

        if (EventSystem.current != null &&
            EventSystem.current.IsPointerOverGameObject())
        {
            return;
        }

        TrySelectScreenPoint(Mouse.current.position.ReadValue());
    }

    /// <summary>
    /// Resolves a screen-space click to the closest ground/landing-pad surface.
    /// Non-ground objects (drone, route markers, buildings) are skipped so a
    /// click near them still selects the surface underneath.
    /// </summary>
    public bool TrySelectScreenPoint(Vector2 screenPosition)
    {
        Camera activeCamera = GetActiveCamera();
        if (activeCamera == null)
        {
            selectionStatus = "No active camera is available for ground selection.";
            return false;
        }

        Ray ray = activeCamera.ScreenPointToRay(screenPosition);
        RaycastHit[] hits = Physics.RaycastAll(
            ray,
            pointSelectionRayDistance,
            ~0,
            QueryTriggerInteraction.Ignore);

        bool hasGroundHit = false;
        RaycastHit groundHit = default;
        float closestDistance = float.MaxValue;
        for (int i = 0; i < hits.Length; i++)
        {
            if (!IsGround(hits[i].transform) || hits[i].distance >= closestDistance)
            {
                continue;
            }

            closestDistance = hits[i].distance;
            groundHit = hits[i];
            hasGroundHit = true;
        }

        if (!hasGroundHit)
        {
            selectionStatus = "Click a visible ground cell.";
            return false;
        }

        return TrySelectWorldPosition(groundHit.point);
    }

    public bool TrySelectWorldPosition(Vector3 requestedPosition)
    {
        ResolveReferences();
        if (gridManager == null)
        {
            selectionStatus = "Grid system unavailable.";
            return false;
        }

        if (pathFollower != null && pathFollower.IsFlying)
        {
            selectionStatus = "Stop the current flight before changing route points.";
            return false;
        }

        if (gridManager.Nodes == null)
        {
            gridManager.RegenerateGrid();
        }

        GridNode node = gridManager.GetNodeFromWorldPosition(requestedPosition);
        if (node == null)
        {
            selectionStatus = "That location is outside the navigation grid.";
            return false;
        }

        if (!node.walkable)
        {
            selectionStatus = "That cell is occupied or outside UAV clearance.";
            return false;
        }

        if (pointSelectionMode == AutonomousPointSelectionMode.Start)
        {
            if (hasSelectedDestination &&
                node == gridManager.GetNodeFromWorldPosition(selectedDestinationPosition))
            {
                selectionStatus = "START and DESTINATION must use different cells.";
                return false;
            }

            hasSelectedStart = true;
            selectedStartPosition = node.worldPosition;
            selectionStatus = "START selected at " + FormatPoint(selectedStartPosition) + ".";
        }
        else
        {
            if (hasSelectedStart &&
                node == gridManager.GetNodeFromWorldPosition(selectedStartPosition))
            {
                selectionStatus = "START and DESTINATION must use different cells.";
                return false;
            }

            hasSelectedDestination = true;
            selectedDestinationPosition = node.worldPosition;
            selectionStatus = "DESTINATION selected at " + FormatPoint(selectedDestinationPosition) + ".";
        }

        // Point selection is a single click per point. Keep the top-down
        // selection frame alive after the first pick so the player can zoom
        // freely and pick the second point; once both points exist, return to
        // the third-person view automatically.
        pointSelectionEnabled = false;
        pathfindingManager?.PathVisualizer?.ClearVisualization();
        UpdateSelectionMarkers();

        if (hasSelectedStart && hasSelectedDestination)
        {
            cameraManager?.EndTopDownSelectionFrame();
            cameraManager?.SetCameraMode(CameraManager.CameraMode.ThirdPerson);
            selectionCameraStored = false;
            selectionStatus += " Both points selected. Returned to third-person view.";
        }
        else
        {
            selectionStatus += hasSelectedStart
                ? " Select the destination point."
                : " Select the start point.";
        }

        return true;
    }

    private bool ValidateSelectedPoints(out string message)
    {
        message = string.Empty;
        if (!hasSelectedStart || !hasSelectedDestination)
        {
            message = "Select both START and DESTINATION first.";
            return false;
        }

        if (gridManager == null)
        {
            message = "Grid system unavailable.";
            return false;
        }

        GridNode startNode = gridManager.GetNodeFromWorldPosition(selectedStartPosition);
        GridNode destinationNode = gridManager.GetNodeFromWorldPosition(selectedDestinationPosition);
        if (startNode == null || destinationNode == null)
        {
            message = "Both selected points must be inside the navigation grid.";
            return false;
        }
        if (!startNode.walkable || !destinationNode.walkable)
        {
            message = "Both selected cells must be walkable.";
            return false;
        }
        if (startNode == destinationNode)
        {
            message = "START and DESTINATION must use different cells.";
            return false;
        }

        return true;
    }

    private void UpdateSelectionMarkers()
    {
        pathfindingManager?.PathVisualizer?.SetSelectionMarkers(
            hasSelectedStart,
            selectedStartPosition,
            hasSelectedDestination,
            selectedDestinationPosition);
    }

    private void DisableObstaclePlacement()
    {
        obstaclePlacementManager?.DisableMode();
    }

    private static Camera GetActiveCamera()
    {
        Camera main = Camera.main;
        if (main != null && main.isActiveAndEnabled)
        {
            return main;
        }

        Camera[] cameras = Camera.allCameras;
        for (int i = 0; i < cameras.Length; i++)
        {
            if (cameras[i] != null && cameras[i].isActiveAndEnabled)
            {
                return cameras[i];
            }
        }

        return null;
    }

    private bool IsGround(Transform candidate)
    {
        Transform current = candidate;
        while (current != null)
        {
            if (current == ground ||
                current.name == "Ground" ||
                current.name == "LandingPads")
            {
                return true;
            }
            current = current.parent;
        }

        return false;
    }

    private static string FormatPoint(Vector3 point)
    {
        return "(" + point.x.ToString("F0") + ", " +
               point.z.ToString("F0") + ")";
    }

    private void HandleCollision(CollisionManager source)
    {
        StopAutonomousFlight();
        flightStatus = "COLLISION DETECTED";
    }

    private void ResetFlightMetrics()
    {
        distanceTravelled = 0f;
        flightDuration = 0f;
    }

    private void ResolveReferences()
    {
        if (pathfindingManager == null)
        {
            pathfindingManager = FindFirstObjectByType<PathfindingManager>();
        }
        if (gridManager == null)
        {
            gridManager = FindFirstObjectByType<GridManager>();
        }
        if (pathFollower == null)
        {
            pathFollower = FindFirstObjectByType<PathFollower>();
        }
        if (droneController == null)
        {
            droneController = FindFirstObjectByType<DroneController>();
        }
        if (cameraManager == null)
        {
            cameraManager = FindFirstObjectByType<CameraManager>();
        }
        if (obstaclePlacementManager == null)
        {
            obstaclePlacementManager = FindFirstObjectByType<ObstaclePlacementManager>();
        }
        if (lightingController == null)
        {
            lightingController = FindFirstObjectByType<EnvironmentLightingController>();
        }
        if (collisionManager == null && droneController != null)
        {
            collisionManager = droneController.GetComponent<CollisionManager>();
        }
        if (sensorSystem == null && droneController != null)
        {
            sensorSystem = droneController.GetComponent<DroneSensorSystem>();
        }
        if (localAvoidance == null && droneController != null)
        {
            localAvoidance = droneController.GetComponent<DroneLocalAvoidance>();
        }
        if (missionManager == null)
        {
            missionManager = FindFirstObjectByType<MissionManager>();
        }
        if (ground == null)
        {
            GameObject groundObject = GameObject.Find("Ground");
            if (groundObject != null)
            {
                ground = groundObject.transform;
            }
        }
    }
}
