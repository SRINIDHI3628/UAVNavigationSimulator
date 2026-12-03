using System;
using System.Collections.Generic;
using UnityEngine;

public enum PathFollowerState
{
    Idle,
    TakingOff,
    Flying,
    Turning,
    Paused,
    DestinationReached,
    Landing,
    Stopped
}

public class PathFollower : MonoBehaviour
{
    [Header("Flight")]
    [SerializeField, Min(0.1f)] private float flightSpeed = 7f;
    [SerializeField, Min(0.1f)] private float acceleration = 10f;
    [SerializeField, Min(0.1f)] private float deceleration = 14f;
    [SerializeField, Min(1f)] private float rotationSpeed = 120f;
    [SerializeField, Min(0.05f)] private float waypointArrivalThreshold = 0.6f;
    [SerializeField, Min(0f)] private float lookAheadDistance = 1.2f;
    [SerializeField] private bool useLookAheadSteering = true;

    [Header("Altitude Stability")]
    [SerializeField] private bool maintainAltitude = true;
    [SerializeField] private bool useRouteAltitude = true;
    [SerializeField] private float targetAltitude = 5f;
    [SerializeField, Min(0.1f)] private float altitudeCorrectionSpeed = 4f;

    private DroneController droneController;
    private Rigidbody droneRigidbody;
    private readonly List<Vector3> waypoints = new List<Vector3>();
    private int currentWaypointIndex;
    private bool isFlying;
    private bool isPaused;
    private bool originalManualControl;
    private bool originalKinematic;
    private Vector3 currentVelocity;
    private bool destinationEventRaised;
    private PathFollowerState state = PathFollowerState.Idle;
    private bool localSteeringActive;
    private Vector3 localSteeringTarget;
    private float localSpeedMultiplier = 1f;
    private bool missionHolding;
    private bool missionHoldKinematicState;
    private bool missionLanding;
    private float missionLandingTargetY;
    private float missionLandingSpeed;
    private bool autoLandAtDestination;
    private bool destinationLandingActive;
    private Vector3 destinationLandingTarget;
    private float destinationLandingSpeed = 2.5f;

    public event Action<PathFollower> DestinationReached;
    public bool IsFlying => isFlying;
    public bool IsPaused => isPaused;
    public int CurrentWaypointIndex => currentWaypointIndex;
    public Vector3 CurrentVelocity => currentVelocity;
    public float TargetAltitude => targetAltitude;
    public PathFollowerState State => state;
    public bool IsLocalSteeringActive => localSteeringActive;
    public Vector3 LocalSteeringTarget => localSteeringTarget;
    public float LocalSpeedMultiplier => localSpeedMultiplier;
    public bool IsMissionHolding => missionHolding;
    public bool IsMissionLanding => missionLanding;
    public bool IsDestinationLanding => destinationLandingActive;
    public event Action<PathFollower> LandingCompleted;
    public float RemainingRouteDistance
    {
        get
        {
            if (droneRigidbody == null || currentWaypointIndex < 0 ||
                currentWaypointIndex >= waypoints.Count)
            {
                return 0f;
            }

            float distance = Vector3.Distance(
                droneRigidbody.position,
                waypoints[currentWaypointIndex]);
            for (int i = currentWaypointIndex + 1; i < waypoints.Count; i++)
            {
                distance += Vector3.Distance(waypoints[i - 1], waypoints[i]);
            }
            return distance;
        }
    }

    private void Awake()
    {
        droneController = GetComponent<DroneController>();
        droneRigidbody = GetComponent<Rigidbody>();
    }

    public void BeginFlight(IList<Vector3> path)
    {
        BeginFlight(path, false, Vector3.zero, 0f);
    }

    /// <summary>
    /// Starts a route. When <paramref name="autoLand"/> is true the drone
    /// descends to <paramref name="landingTarget"/> after the final waypoint
    /// instead of stopping in mid-air.
    /// </summary>
    public void BeginFlight(
        IList<Vector3> path,
        bool autoLand,
        Vector3 landingTarget,
        float landingSpeed)
    {
        SetMissionHold(false);
        if (isFlying)
        {
            StopFlight();
        }

        autoLandAtDestination = autoLand;
        destinationLandingActive = false;
        destinationLandingTarget = landingTarget;
        destinationLandingSpeed = Mathf.Max(0.1f, landingSpeed);

        waypoints.Clear();
        currentWaypointIndex = 0;
        currentVelocity = Vector3.zero;
        destinationEventRaised = false;
        ClearLocalSteering();

        if (path == null || path.Count == 0 || droneController == null)
        {
            state = PathFollowerState.Idle;
            return;
        }

        waypoints.AddRange(path);
        if (useRouteAltitude)
        {
            targetAltitude = waypoints[waypoints.Count - 1].y;
        }

        isFlying = true;
        isPaused = false;
        state = PathFollowerState.TakingOff;
        originalManualControl = droneController.ManualControlEnabled;
        droneController.ManualControlEnabled = false;

        if (droneRigidbody != null)
        {
            originalKinematic = droneRigidbody.isKinematic;
            if (!droneRigidbody.isKinematic)
            {
                droneRigidbody.linearVelocity = Vector3.zero;
                droneRigidbody.angularVelocity = Vector3.zero;
            }
            droneRigidbody.isKinematic = true;
        }
    }

    /// <summary>
    /// Replaces only the remaining route. The Rigidbody stays where it is and
    /// the current pause/manual-control state is preserved.
    /// </summary>
    public bool ReplaceRoute(IList<Vector3> replacementPath)
    {
        if (!isFlying || replacementPath == null || replacementPath.Count == 0)
        {
            return false;
        }

        waypoints.Clear();
        waypoints.AddRange(replacementPath);
        currentWaypointIndex = 0;
        currentVelocity = Vector3.zero;
        destinationEventRaised = false;
        ClearLocalSteering();

        if (useRouteAltitude && waypoints.Count > 0)
        {
            targetAltitude = waypoints[waypoints.Count - 1].y;
        }

        state = isPaused ? PathFollowerState.Paused : PathFollowerState.Flying;
        return true;
    }

    /// <summary>
    /// Provides a temporary steering target for local avoidance. Rigidbody
    /// movement remains owned by this follower.
    /// </summary>
    public bool SetLocalSteeringTarget(Vector3 target, float speedMultiplier)
    {
        if (!isFlying)
        {
            return false;
        }

        localSteeringActive = true;
        localSteeringTarget = target;
        localSpeedMultiplier = Mathf.Clamp01(speedMultiplier);
        return true;
    }

    public void SetMissionHold(bool hold)
    {
        if (hold)
        {
            if (missionHolding || droneRigidbody == null)
            {
                missionHolding = true;
                return;
            }

            missionHoldKinematicState = droneRigidbody.isKinematic;
            missionHolding = true;
            droneRigidbody.isKinematic = true;
            if (droneController != null)
            {
                droneController.ManualControlEnabled = false;
            }
            currentVelocity = Vector3.zero;
            ClearLocalSteering();
            return;
        }

        if (!missionHolding)
        {
            return;
        }

        missionHolding = false;
        if (droneRigidbody != null)
        {
            droneRigidbody.isKinematic = missionHoldKinematicState;
        }
        if (droneController != null)
        {
            droneController.ManualControlEnabled = originalManualControl;
        }
    }

    public bool BeginMissionLanding(float targetY, float descentSpeed)
    {
        if (droneRigidbody == null || !missionHolding)
        {
            return false;
        }

        missionLanding = true;
        missionLandingTargetY = targetY;
        missionLandingSpeed = Mathf.Max(0.1f, descentSpeed);
        isFlying = true;
        isPaused = false;
        state = PathFollowerState.Landing;
        currentVelocity = Vector3.zero;
        if (droneController != null)
        {
            droneController.ManualControlEnabled = false;
        }
        return true;
    }

    public void ClearLocalSteering()
    {
        localSteeringActive = false;
        localSteeringTarget = Vector3.zero;
        localSpeedMultiplier = 1f;
    }

    public bool TryGetCurrentWaypoint(out Vector3 waypoint)
    {
        if (currentWaypointIndex >= 0 && currentWaypointIndex < waypoints.Count)
        {
            waypoint = waypoints[currentWaypointIndex];
            return true;
        }

        waypoint = default;
        return false;
    }

    public void PauseFlight()
    {
        if (isFlying)
        {
            isPaused = true;
            state = PathFollowerState.Paused;
        }
    }

    public void ResumeFlight()
    {
        if (isFlying)
        {
            isPaused = false;
            state = destinationLandingActive
                ? PathFollowerState.Landing
                : PathFollowerState.Flying;
        }
    }

    public void StopFlight()
    {
        SetMissionHold(false);
        missionLanding = false;
        destinationLandingActive = false;
        autoLandAtDestination = false;
        if (droneController != null)
        {
            droneController.ManualControlEnabled = originalManualControl;
        }

        if (droneRigidbody != null)
        {
            // Clear motion while dynamic. This avoids Unity warnings about assigning
            // velocity to a kinematic Rigidbody.
            if (droneRigidbody.isKinematic)
            {
                droneRigidbody.isKinematic = false;
                droneRigidbody.linearVelocity = Vector3.zero;
                droneRigidbody.angularVelocity = Vector3.zero;
                droneRigidbody.isKinematic = originalKinematic;
            }
            else
            {
                droneRigidbody.linearVelocity = Vector3.zero;
                droneRigidbody.angularVelocity = Vector3.zero;
                droneRigidbody.isKinematic = originalKinematic;
            }
        }

        waypoints.Clear();
        currentWaypointIndex = 0;
        currentVelocity = Vector3.zero;
        ClearLocalSteering();
        isFlying = false;
        isPaused = false;
        if (state != PathFollowerState.DestinationReached)
        {
            state = PathFollowerState.Stopped;
        }
    }

    public void ResetFlight()
    {
        StopFlight();
        state = PathFollowerState.Idle;
        if (droneController != null)
        {
            droneController.ResetDrone();
        }
    }

    private void FixedUpdate()
    {
        if (missionLanding)
        {
            if (isPaused)
            {
                return;
            }

            Vector3 landingPosition = droneRigidbody.position;
            landingPosition.y = Mathf.MoveTowards(
                landingPosition.y,
                missionLandingTargetY,
                missionLandingSpeed * Time.fixedDeltaTime);
            droneRigidbody.MovePosition(landingPosition);

            if (Mathf.Abs(landingPosition.y - missionLandingTargetY) <= 0.02f)
            {
                missionLanding = false;
                isFlying = false;
                state = PathFollowerState.DestinationReached;
                currentVelocity = Vector3.zero;
                LandingCompleted?.Invoke(this);
            }
            return;
        }

        if (destinationLandingActive)
        {
            if (isPaused)
            {
                return;
            }

            Vector3 landingPosition = Vector3.MoveTowards(
                droneRigidbody.position,
                destinationLandingTarget,
                destinationLandingSpeed * Time.fixedDeltaTime);
            droneRigidbody.MovePosition(landingPosition);

            if (Vector3.Distance(landingPosition, destinationLandingTarget) <= 0.02f)
            {
                destinationLandingActive = false;
                CompleteFlight(destinationLandingTarget);
            }
            return;
        }

        if (missionHolding)
        {
            currentVelocity = Vector3.zero;
            return;
        }

        if (!isFlying || droneRigidbody == null)
        {
            return;
        }

        if (isPaused)
        {
            currentVelocity = Vector3.MoveTowards(
                currentVelocity,
                Vector3.zero,
                deceleration * Time.fixedDeltaTime);
            MoveBody(currentVelocity);
            return;
        }

        AdvanceReachedWaypoints();
        if (!isFlying || currentWaypointIndex >= waypoints.Count)
        {
            return;
        }

        Vector3 steeringTarget = GetSteeringTarget();
        Vector3 movement = steeringTarget - droneRigidbody.position;
        Vector3 horizontalMovement = Vector3.ProjectOnPlane(movement, Vector3.up);
        float altitudeError = maintainAltitude
            ? targetAltitude - droneRigidbody.position.y
            : movement.y;
        Vector3 desiredDirection = horizontalMovement.sqrMagnitude > 0.0001f
            ? horizontalMovement.normalized
            : Vector3.zero;

        float distanceToFinal = Vector3.Distance(
            droneRigidbody.position,
            waypoints[waypoints.Count - 1]);
        float desiredSpeed = flightSpeed *
            (localSteeringActive ? localSpeedMultiplier : 1f);
        if (currentWaypointIndex == waypoints.Count - 1)
        {
            desiredSpeed *= Mathf.Clamp01(
                distanceToFinal / Mathf.Max(waypointArrivalThreshold * 3f, 1f));
        }

        Vector3 desiredVelocity = desiredDirection * desiredSpeed;
        if (maintainAltitude)
        {
            desiredVelocity.y = Mathf.Clamp(
                altitudeError * altitudeCorrectionSpeed,
                -altitudeCorrectionSpeed,
                altitudeCorrectionSpeed);
        }
        else
        {
            desiredVelocity.y = Mathf.Clamp(
                movement.y * altitudeCorrectionSpeed,
                -altitudeCorrectionSpeed,
                altitudeCorrectionSpeed);
        }

        float response = desiredVelocity.sqrMagnitude < currentVelocity.sqrMagnitude
            ? deceleration
            : acceleration;
        currentVelocity = Vector3.MoveTowards(
            currentVelocity,
            desiredVelocity,
            response * Time.fixedDeltaTime);

        MoveBody(currentVelocity);
        RotateBody(currentVelocity.sqrMagnitude > 0.01f
            ? currentVelocity
            : desiredDirection);

        if (currentWaypointIndex == waypoints.Count - 1 &&
            Vector3.Distance(droneRigidbody.position, waypoints[currentWaypointIndex]) <= waypointArrivalThreshold &&
            currentVelocity.magnitude <= 0.35f)
        {
            if (autoLandAtDestination &&
                Vector3.Distance(droneRigidbody.position, destinationLandingTarget) > 0.02f)
            {
                BeginDestinationLanding();
            }
            else
            {
                CompleteFlight();
            }
        }
    }

    private void BeginDestinationLanding()
    {
        destinationLandingActive = true;
        isPaused = false;
        state = PathFollowerState.Landing;
        currentVelocity = Vector3.zero;
        ClearLocalSteering();
    }

    private void AdvanceReachedWaypoints()
    {
        while (currentWaypointIndex < waypoints.Count - 1 &&
               Vector3.Distance(
                   droneRigidbody.position,
                   waypoints[currentWaypointIndex]) <= waypointArrivalThreshold)
        {
            currentWaypointIndex++;
        }

        if (currentWaypointIndex < waypoints.Count - 1)
        {
            state = PathFollowerState.Flying;
        }
        else if (currentWaypointIndex == waypoints.Count - 1)
        {
            state = PathFollowerState.Turning;
        }
    }

    private Vector3 GetSteeringTarget()
    {
        if (localSteeringActive)
        {
            return localSteeringTarget;
        }

        Vector3 target = waypoints[currentWaypointIndex];
        if (!useLookAheadSteering ||
            lookAheadDistance <= 0f ||
            currentWaypointIndex >= waypoints.Count - 1)
        {
            return target;
        }

        float distance = Vector3.Distance(droneRigidbody.position, target);
        if (distance > lookAheadDistance)
        {
            return target;
        }

        Vector3 currentDirection = (target - droneRigidbody.position).normalized;
        Vector3 nextDirection = (
            waypoints[currentWaypointIndex + 1] - target).normalized;
        Vector3 blendedDirection = (currentDirection + nextDirection).normalized;
        return droneRigidbody.position + blendedDirection * Mathf.Max(distance, lookAheadDistance);
    }

    private void MoveBody(Vector3 velocity)
    {
        Vector3 nextPosition = droneRigidbody.position + velocity * Time.fixedDeltaTime;
        if (maintainAltitude)
        {
            nextPosition.y = Mathf.MoveTowards(
                droneRigidbody.position.y,
                targetAltitude,
                altitudeCorrectionSpeed * Time.fixedDeltaTime);
        }
        droneRigidbody.MovePosition(nextPosition);
    }

    private void RotateBody(Vector3 direction)
    {
        Vector3 horizontalDirection = Vector3.ProjectOnPlane(direction, Vector3.up);
        if (horizontalDirection.sqrMagnitude <= 0.0001f)
        {
            return;
        }

        Quaternion targetRotation = Quaternion.LookRotation(
            horizontalDirection.normalized,
            Vector3.up);
        Quaternion nextRotation = Quaternion.RotateTowards(
            droneRigidbody.rotation,
            targetRotation,
            rotationSpeed * Time.fixedDeltaTime);
        droneRigidbody.MoveRotation(nextRotation);
    }

    private void CompleteFlight()
    {
        Vector3 finalPosition = waypoints.Count > 0
            ? waypoints[waypoints.Count - 1]
            : droneRigidbody.position;
        CompleteFlight(finalPosition);
    }

    private void CompleteFlight(Vector3 finalPosition)
    {
        if (destinationEventRaised)
        {
            return;
        }

        destinationEventRaised = true;
        state = PathFollowerState.DestinationReached;
        currentVelocity = Vector3.zero;
        isFlying = false;
        isPaused = false;
        if (droneController != null)
        {
            droneController.ManualControlEnabled = originalManualControl;
        }
        if (droneRigidbody != null)
        {
            // Snap the completed flight to the exact ground-hover target.
            // MovePosition alone may leave the rendered Transform one physics
            // step behind, making the drone appear to float or settle late.
            droneRigidbody.position = finalPosition;
            droneRigidbody.transform.position = finalPosition;
            Physics.SyncTransforms();
            if (droneRigidbody.isKinematic && !originalKinematic)
            {
                droneRigidbody.isKinematic = false;
            }
            if (!droneRigidbody.isKinematic)
            {
                droneRigidbody.linearVelocity = Vector3.zero;
                droneRigidbody.angularVelocity = Vector3.zero;
            }
            droneRigidbody.isKinematic = originalKinematic;
        }
        DestinationReached?.Invoke(this);
    }

    private void OnDisable()
    {
        if (isFlying)
        {
            StopFlight();
        }
    }
}
