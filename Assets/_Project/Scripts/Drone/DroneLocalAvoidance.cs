using UnityEngine;

public enum DroneLocalAvoidanceState
{
    NormalFollowing,
    ApproachingObstacle,
    SlowingDown,
    AvoidingLeft,
    AvoidingRight,
    WaitingForClearance,
    RejoiningRoute,
    RequestingReplan
}

public class DroneLocalAvoidance : MonoBehaviour
{
    [Header("Avoidance")]
    [SerializeField, Min(0.1f)] private float avoidanceActivationDistance = 6f;
    [SerializeField, Min(0.25f)] private float minimumSafetyClearance = 2f;
    [SerializeField, Min(0.1f)] private float avoidanceMovementSpeed = 0.55f;
    [SerializeField, Min(0.5f)] private float maximumAvoidanceDuration = 8f;
    [SerializeField, Min(0.1f)] private float rejoinDistance = 1.2f;
    [SerializeField, Min(0.01f)] private float sensorUpdateTolerance = 0.35f;
    [SerializeField, Min(0.1f)] private float avoidanceCooldown = 1.25f;
    [SerializeField, Min(0.5f)] private float lateralAvoidanceDistance = 3f;

    [Header("Visualization")]
    [SerializeField] private bool visualizationEnabled;
    [SerializeField, Min(0.005f)] private float trajectoryWidth = 0.04f;
    [SerializeField] private Color leftColor = new Color(0.2f, 0.65f, 1f, 0.9f);
    [SerializeField] private Color rightColor = new Color(1f, 0.7f, 0.1f, 0.9f);

    private PathFollower pathFollower;
    private DroneSensorSystem sensors;
    private GridManager gridManager;
    private PathfindingManager pathfindingManager;
    private LineRenderer trajectoryLine;
    private readonly RaycastHit[] safetyHits = new RaycastHit[16];
    private readonly Collider[] overlapHits = new Collider[16];
    private DroneLocalAvoidanceState state = DroneLocalAvoidanceState.NormalFollowing;
    private Transform currentObstacle;
    private Vector3 avoidanceTarget;
    private Vector3 lastRoutePoint;
    private float stateStartedTime;
    private float nextAvoidanceTime;
    private int lastSide;
    private bool maneuverInProgress;
    private bool referencesResolved;

    public DroneLocalAvoidanceState State => state;
    public string Status => GetStatus(state);
    public int SuccessfulAvoidanceCount { get; private set; }
    public bool VisualizationEnabled => visualizationEnabled;
    public Vector3 AvoidanceTarget => avoidanceTarget;
    public Transform CurrentObstacle => currentObstacle;

    private void Awake()
    {
        ResolveReferences();
        CreateTrajectoryLine();
    }

    private void Update()
    {
        ResolveReferences();
        if (pathFollower == null || sensors == null)
        {
            return;
        }

        if (!pathFollower.IsFlying)
        {
            ClearTemporaryAvoidance();
            SetState(DroneLocalAvoidanceState.NormalFollowing);
            return;
        }

        if (pathFollower.IsPaused)
        {
            UpdateTrajectoryVisibility();
            return;
        }

        if (state == DroneLocalAvoidanceState.RequestingReplan)
        {
            if (!pathFollower.IsLocalSteeringActive &&
                pathfindingManager != null &&
                (pathfindingManager.ReplanningStatus == "AUTONOMOUS FLIGHT RESUMED" ||
                 pathfindingManager.ReplanningStatus == "AUTONOMOUS FLIGHT"))
            {
                currentObstacle = null;
                maneuverInProgress = false;
                nextAvoidanceTime = Time.time + avoidanceCooldown;
                SetState(DroneLocalAvoidanceState.NormalFollowing);
            }
            UpdateTrajectoryVisibility();
            return;
        }

        if (state == DroneLocalAvoidanceState.AvoidingLeft ||
            state == DroneLocalAvoidanceState.AvoidingRight)
        {
            UpdateAvoidance();
            return;
        }

        if (state == DroneLocalAvoidanceState.RejoiningRoute)
        {
            UpdateRejoining();
            return;
        }

        if (Time.time < nextAvoidanceTime)
        {
            return;
        }

        if (!TryGetThreat(out float distance, out Transform obstacle))
        {
            pathFollower.ClearLocalSteering();
            SetState(DroneLocalAvoidanceState.NormalFollowing);
            return;
        }

        currentObstacle = obstacle;
        if (distance <= minimumSafetyClearance)
        {
            SetState(DroneLocalAvoidanceState.WaitingForClearance);
            StopAtCurrentPosition();
            RequestGlobalReplan();
            return;
        }

        if (distance <= avoidanceActivationDistance)
        {
            SetState(DroneLocalAvoidanceState.ApproachingObstacle);
            float slowdown = Mathf.Clamp01(
                (distance - minimumSafetyClearance) /
                Mathf.Max(0.1f, avoidanceActivationDistance - minimumSafetyClearance));

            if (distance > minimumSafetyClearance * 1.35f)
            {
                SetState(DroneLocalAvoidanceState.SlowingDown);
                ApplyRouteSlowdown(Mathf.Lerp(0.25f, 0.7f, slowdown));
            }
            else if (!BeginLateralAvoidance())
            {
                SetState(DroneLocalAvoidanceState.WaitingForClearance);
                StopAtCurrentPosition();
                RequestGlobalReplan();
            }
        }
    }

    public void ToggleVisualization()
    {
        visualizationEnabled = !visualizationEnabled;
        UpdateTrajectoryVisibility();
    }

    public void SetVisualizationEnabled(bool enabled)
    {
        visualizationEnabled = enabled;
        UpdateTrajectoryVisibility();
    }

    public void ResetAvoidance()
    {
        ClearTemporaryAvoidance();
        currentObstacle = null;
        lastSide = 0;
        maneuverInProgress = false;
        nextAvoidanceTime = 0f;
        SuccessfulAvoidanceCount = 0;
        SetState(DroneLocalAvoidanceState.NormalFollowing);
    }

    private void UpdateAvoidance()
    {
        if (Time.time - stateStartedTime > maximumAvoidanceDuration)
        {
            StopAtCurrentPosition();
            RequestGlobalReplan();
            return;
        }

        if (!IsSafeLateralMove(avoidanceTarget))
        {
            StopAtCurrentPosition();
            RequestGlobalReplan();
            return;
        }

        pathFollower.SetLocalSteeringTarget(
            avoidanceTarget,
            Mathf.Clamp01(avoidanceMovementSpeed));
        UpdateTrajectoryVisibility();

        if (Vector3.Distance(transform.position, avoidanceTarget) <= rejoinDistance)
        {
            ClearTemporaryAvoidance();
            SetState(DroneLocalAvoidanceState.RejoiningRoute);
        }
    }

    private void UpdateRejoining()
    {
        if (TryGetThreat(out _, out Transform obstacle))
        {
            currentObstacle = obstacle;
            if (!BeginLateralAvoidance())
            {
                RequestGlobalReplan();
            }
            return;
        }

        pathFollower.ClearLocalSteering();
        if (pathFollower.TryGetCurrentWaypoint(out Vector3 routePoint))
        {
            lastRoutePoint = routePoint;
            if (Vector3.Distance(transform.position, routePoint) <= rejoinDistance * 2f)
            {
                SuccessfulAvoidanceCount++;
                maneuverInProgress = false;
                nextAvoidanceTime = Time.time + avoidanceCooldown;
                currentObstacle = null;
                SetState(DroneLocalAvoidanceState.NormalFollowing);
            }
        }
        else
        {
            SuccessfulAvoidanceCount++;
            maneuverInProgress = false;
            nextAvoidanceTime = Time.time + avoidanceCooldown;
            SetState(DroneLocalAvoidanceState.NormalFollowing);
        }

        UpdateTrajectoryVisibility();
    }

    private bool BeginLateralAvoidance()
    {
        if (Time.time < nextAvoidanceTime)
        {
            return false;
        }

        int preferredSide = ChooseSafeSide();
        if (preferredSide == 0)
        {
            return false;
        }

        Vector3 sideDirection = preferredSide < 0
            ? -transform.right
            : transform.right;
        avoidanceTarget = transform.position +
                          sideDirection * lateralAvoidanceDistance;
        avoidanceTarget.y = pathFollower.TargetAltitude;

        if (!IsSafeLateralMove(avoidanceTarget))
        {
            return false;
        }

        lastSide = preferredSide;
        maneuverInProgress = true;
        SetState(preferredSide < 0
            ? DroneLocalAvoidanceState.AvoidingLeft
            : DroneLocalAvoidanceState.AvoidingRight);
        pathFollower.SetLocalSteeringTarget(
            avoidanceTarget,
            Mathf.Clamp01(avoidanceMovementSpeed));
        return true;
    }

    private int ChooseSafeSide()
    {
        DroneSensorReading left = sensors.Left;
        DroneSensorReading right = sensors.Right;
        if (!ReadingIsFresh(left) || !ReadingIsFresh(right))
        {
            return 0;
        }

        bool leftClear = ReadingHasClearance(left) &&
                         IsSafeLateralMove(transform.position - transform.right * lateralAvoidanceDistance);
        bool rightClear = ReadingHasClearance(right) &&
                          IsSafeLateralMove(transform.position + transform.right * lateralAvoidanceDistance);

        if (!leftClear && !rightClear)
        {
            return 0;
        }
        if (leftClear && !rightClear)
        {
            return -1;
        }
        if (rightClear && !leftClear)
        {
            return 1;
        }

        float leftDistance = left.isDetected ? left.distance : left.maxRange;
        float rightDistance = right.isDetected ? right.distance : right.maxRange;
        if (Mathf.Abs(leftDistance - rightDistance) <= 0.25f && lastSide != 0)
        {
            return lastSide;
        }

        return leftDistance >= rightDistance ? -1 : 1;
    }

    private bool TryGetThreat(out float distance, out Transform obstacle)
    {
        distance = sensors.Forward.isDetected
            ? sensors.Forward.distance
            : sensors.Forward.maxRange;
        obstacle = sensors.Forward.detectedObject;

        if (!sensors.Forward.isDetected ||
            !ReadingIsFresh(sensors.Forward) ||
            distance > avoidanceActivationDistance)
        {
            return false;
        }

        Vector3 routeDirection = transform.forward;
        if (pathFollower.TryGetCurrentWaypoint(out Vector3 waypoint))
        {
            routeDirection = waypoint - transform.position;
            routeDirection.y = 0f;
            if (routeDirection.sqrMagnitude > 0.01f)
            {
                routeDirection.Normalize();
            }
        }

        Vector3 forward = transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude <= 0.01f)
        {
            return false;
        }

        return Vector3.Dot(forward.normalized, routeDirection) >= 0.35f;
    }

    private bool ReadingIsFresh(DroneSensorReading reading)
    {
        return reading != null &&
               Time.time - reading.lastUpdateTime <= sensorUpdateTolerance;
    }

    private bool ReadingHasClearance(DroneSensorReading reading)
    {
        return ReadingIsFresh(reading) &&
               (!reading.isDetected || reading.distance >= minimumSafetyClearance);
    }

    private bool IsSafeLateralMove(Vector3 candidate)
    {
        if (gridManager == null)
        {
            return false;
        }

        GridNode node = gridManager.GetNearestNodeFromWorldPosition(candidate);
        if (node == null || !node.walkable)
        {
            return false;
        }

        Vector3 movement = candidate - transform.position;
        movement.y = 0f;
        float distance = movement.magnitude;
        if (distance <= 0.05f)
        {
            return false;
        }

        int hitCount = Physics.SphereCastNonAlloc(
            transform.position,
            minimumSafetyClearance * 0.5f,
            movement / distance,
            safetyHits,
            distance,
            pathfindingManager != null ? pathfindingManager.ObstacleLayerMask : ~0,
            QueryTriggerInteraction.Ignore);

        for (int i = 0; i < hitCount; i++)
        {
            Collider collider = safetyHits[i].collider;
            if (collider != null &&
                !IsOwnCollider(collider) &&
                IsNavigationObstacle(collider.transform))
            {
                return false;
            }
        }

        int overlapCount = Physics.OverlapSphereNonAlloc(
            candidate,
            minimumSafetyClearance * 0.5f,
            overlapHits,
            pathfindingManager != null ? pathfindingManager.ObstacleLayerMask : ~0,
            QueryTriggerInteraction.Ignore);
        for (int i = 0; i < overlapCount; i++)
        {
            Collider collider = overlapHits[i];
            if (collider != null &&
                !IsOwnCollider(collider) &&
                IsNavigationObstacle(collider.transform))
            {
                return false;
            }
        }

        return true;
    }

    private void ApplyRouteSlowdown(float speedMultiplier)
    {
        if (pathFollower.TryGetCurrentWaypoint(out Vector3 waypoint))
        {
            pathFollower.SetLocalSteeringTarget(waypoint, speedMultiplier);
        }
    }

    private void StopAtCurrentPosition()
    {
        pathFollower.SetLocalSteeringTarget(transform.position, 0f);
    }

    private void RequestGlobalReplan()
    {
        SetState(DroneLocalAvoidanceState.RequestingReplan);
        nextAvoidanceTime = Time.time + avoidanceCooldown;
        pathfindingManager?.NotifyObstacleChanged();
    }

    private void ClearTemporaryAvoidance()
    {
        pathFollower?.ClearLocalSteering();
        avoidanceTarget = Vector3.zero;
        UpdateTrajectoryVisibility();
    }

    private void SetState(DroneLocalAvoidanceState nextState)
    {
        if (state == nextState)
        {
            return;
        }

        state = nextState;
        stateStartedTime = Time.time;
        UpdateTrajectoryVisibility();
    }

    private void ResolveReferences()
    {
        if (referencesResolved)
        {
            return;
        }

        pathFollower = GetComponent<PathFollower>();
        sensors = GetComponent<DroneSensorSystem>();
        gridManager = FindFirstObjectByType<GridManager>();
        pathfindingManager = FindFirstObjectByType<PathfindingManager>();
        referencesResolved = true;
    }

    private void CreateTrajectoryLine()
    {
        GameObject lineObject = new GameObject("LocalAvoidanceTrajectory");
        lineObject.transform.SetParent(transform, false);
        trajectoryLine = lineObject.AddComponent<LineRenderer>();
        trajectoryLine.useWorldSpace = true;
        trajectoryLine.positionCount = 2;
        trajectoryLine.widthMultiplier = trajectoryWidth;
        trajectoryLine.numCapVertices = 3;
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null)
        {
            shader = Shader.Find("Unlit/Color");
        }
        trajectoryLine.sharedMaterial = new Material(shader)
        {
            name = "LocalAvoidanceTrajectoryMaterial",
            color = leftColor
        };
        UpdateTrajectoryVisibility();
    }

    private void UpdateTrajectoryVisibility()
    {
        if (trajectoryLine == null)
        {
            return;
        }

        bool active = visualizationEnabled &&
                      maneuverInProgress &&
                      (state == DroneLocalAvoidanceState.AvoidingLeft ||
                       state == DroneLocalAvoidanceState.AvoidingRight ||
                       state == DroneLocalAvoidanceState.RejoiningRoute);
        trajectoryLine.enabled = active;
        if (!active)
        {
            return;
        }

        trajectoryLine.SetPosition(0, transform.position);
        trajectoryLine.SetPosition(1, avoidanceTarget);
        Color color = state == DroneLocalAvoidanceState.AvoidingLeft
            ? leftColor
            : rightColor;
        trajectoryLine.startColor = color;
        trajectoryLine.endColor = color;
    }

    private bool IsOwnCollider(Collider collider)
    {
        return collider.transform == transform ||
               collider.transform.IsChildOf(transform);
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

    private static string GetStatus(DroneLocalAvoidanceState avoidanceState)
    {
        switch (avoidanceState)
        {
            case DroneLocalAvoidanceState.ApproachingObstacle:
                return "OBSTACLE APPROACHING";
            case DroneLocalAvoidanceState.SlowingDown:
                return "SLOWING DOWN";
            case DroneLocalAvoidanceState.AvoidingLeft:
                return "AVOIDING LEFT";
            case DroneLocalAvoidanceState.AvoidingRight:
                return "AVOIDING RIGHT";
            case DroneLocalAvoidanceState.WaitingForClearance:
                return "NO SAFE PATH";
            case DroneLocalAvoidanceState.RejoiningRoute:
                return "REJOINING ROUTE";
            case DroneLocalAvoidanceState.RequestingReplan:
                return "REQUESTING REPLAN";
            default:
                return "NORMAL FLIGHT";
        }
    }

    private void OnDisable()
    {
        pathFollower?.ClearLocalSteering();
    }

    private void OnDestroy()
    {
        if (trajectoryLine != null && trajectoryLine.sharedMaterial != null)
        {
            Destroy(trajectoryLine.sharedMaterial);
        }
    }
}
