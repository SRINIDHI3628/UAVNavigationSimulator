using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Rigidbody))]
public class DroneController : MonoBehaviour
{
    [Header("Manual Control")]
    [SerializeField] private bool manualControlEnabled = true;
    [SerializeField] private float horizontalSpeed = 8f;
    [SerializeField] private float verticalSpeed = 4f;
    [SerializeField] private float acceleration = 18f;
    [SerializeField] private float rotationSpeed = 90f;
    [SerializeField] private float boostMultiplier = 2f;

    [Header("Propellers")]
    [SerializeField] private Transform[] propellers;
    [SerializeField] private float propellerRpm = 1200f;

    private Rigidbody droneRigidbody;
    private Vector3 resetPosition;
    private Quaternion resetRotation;

    public bool ManualControlEnabled
    {
        get => manualControlEnabled;
        set => manualControlEnabled = value;
    }

    private void Awake()
    {
        droneRigidbody = GetComponent<Rigidbody>();
        // A UAV holds its altitude instead of resting under gravity. Gravity
        // made the scaled-up collider settle into (and get ejected from) the
        // ground at the spawn point, which looked like vibration.
        droneRigidbody.useGravity = false;
        droneRigidbody.mass = 1.2f;
        droneRigidbody.linearDamping = 2.5f;
        droneRigidbody.angularDamping = 4f;
        droneRigidbody.interpolation = RigidbodyInterpolation.Interpolate;
        droneRigidbody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        droneRigidbody.linearVelocity = Vector3.zero;
        droneRigidbody.angularVelocity = Vector3.zero;
        SnapAboveSurface();
        resetPosition = transform.position;
        resetRotation = transform.rotation;

        if (propellers == null || propellers.Length == 0)
        {
            List<Transform> detectedPropellers = new List<Transform>();
            Transform[] allChildren = GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < allChildren.Length; i++)
            {
                if (allChildren[i] != transform && allChildren[i].name.StartsWith("Propeller_"))
                {
                    detectedPropellers.Add(allChildren[i]);
                }
            }
            propellers = detectedPropellers.ToArray();
        }
    }

    /// <summary>
    /// Lifts the drone just clear of the highest surface below it so its
    /// collider never spawns embedded in the pad or ground.
    /// </summary>
    private void SnapAboveSurface()
    {
        Physics.SyncTransforms();
        Collider bodyCollider = GetComponent<Collider>();
        float halfHeight = bodyCollider != null
            ? bodyCollider.bounds.extents.y
            : 0.5f;

        Vector3 origin = transform.position + Vector3.up * 100f;
        RaycastHit[] hits = Physics.RaycastAll(
            origin,
            Vector3.down,
            300f,
            ~0,
            QueryTriggerInteraction.Ignore);

        float surfaceY = float.NegativeInfinity;
        for (int i = 0; i < hits.Length; i++)
        {
            if (hits[i].collider == null ||
                hits[i].collider.transform.IsChildOf(transform) ||
                hits[i].point.y > transform.position.y + 0.01f)
            {
                continue;
            }

            surfaceY = Mathf.Max(surfaceY, hits[i].point.y);
        }

        if (float.IsNegativeInfinity(surfaceY))
        {
            return;
        }

        float minimumY = surfaceY + halfHeight + 0.02f;
        if (transform.position.y < minimumY)
        {
            transform.position = new Vector3(
                transform.position.x,
                minimumY,
                transform.position.z);
            if (droneRigidbody != null)
            {
                droneRigidbody.position = transform.position;
            }
        }
    }

    private void Update()
    {
        RotatePropellers();
        if (KeyDown(Key.R))
        {
            ResetDrone();
        }
    }

    private void FixedUpdate()
    {
        if (!manualControlEnabled)
        {
            return;
        }

        float boost = KeyHeld(Key.LeftShift) || KeyHeld(Key.RightShift) ? boostMultiplier : 1f;
        float forward = (KeyHeld(Key.W) ? 1f : 0f) - (KeyHeld(Key.S) ? 1f : 0f);
        float strafe = (KeyHeld(Key.D) ? 1f : 0f) - (KeyHeld(Key.A) ? 1f : 0f);
        float vertical = (KeyHeld(Key.Space) ? 1f : 0f) -
                         (KeyHeld(Key.LeftCtrl) || KeyHeld(Key.RightCtrl) ? 1f : 0f);

        Vector3 localInput = new Vector3(strafe, vertical, forward);
        if (localInput.sqrMagnitude > 1f)
        {
            localInput.Normalize();
        }

        Vector3 desiredVelocity = transform.TransformDirection(
            new Vector3(localInput.x * horizontalSpeed * boost,
                        localInput.y * verticalSpeed * boost,
                        localInput.z * horizontalSpeed * boost));

        droneRigidbody.linearVelocity = Vector3.MoveTowards(
            droneRigidbody.linearVelocity,
            desiredVelocity,
            acceleration * boost * Time.fixedDeltaTime);

        float yaw = 0f;
        if (KeyHeld(Key.Q))
        {
            yaw -= rotationSpeed * Time.fixedDeltaTime;
        }
        if (KeyHeld(Key.E))
        {
            yaw += rotationSpeed * Time.fixedDeltaTime;
        }

        if (!Mathf.Approximately(yaw, 0f))
        {
            droneRigidbody.MoveRotation(
                droneRigidbody.rotation * Quaternion.Euler(0f, yaw, 0f));
        }
    }

    private void RotatePropellers()
    {
        if (propellers == null)
        {
            return;
        }

        float degreesPerSecond = propellerRpm * 6f;
        for (int i = 0; i < propellers.Length; i++)
        {
            if (propellers[i] != null)
            {
                float direction = i % 2 == 0 ? 1f : -1f;
                propellers[i].Rotate(Vector3.up, direction * degreesPerSecond * Time.deltaTime, Space.Self);
            }
        }
    }

    public void ResetDrone()
    {
        droneRigidbody.position = resetPosition;
        droneRigidbody.rotation = resetRotation;
        droneRigidbody.linearVelocity = Vector3.zero;
        droneRigidbody.angularVelocity = Vector3.zero;
    }

    public void SetResetPoint(Vector3 position, Quaternion rotation)
    {
        resetPosition = position;
        resetRotation = rotation;
    }

    public void SetAutonomousStartPosition(Vector3 position)
    {
        if (droneRigidbody == null)
        {
            droneRigidbody = GetComponent<Rigidbody>();
        }

        // The selected route point is stored at flight altitude; place the
        // drone on the surface directly below it so the flight starts from
        // the ground instead of appearing in mid-air.
        Vector3 startPosition = GetGroundHoverPosition(position, position.y);

        if (droneRigidbody != null)
        {
            droneRigidbody.position = startPosition;
            droneRigidbody.linearVelocity = Vector3.zero;
            droneRigidbody.angularVelocity = Vector3.zero;
        }

        // Mirror the physics position onto the Transform in the same frame so
        // the drone is never rendered at its previous location.
        transform.position = startPosition;
        Physics.SyncTransforms();
    }

    /// <summary>
    /// Returns the position directly above the surface below <paramref name="worldPoint"/>
    /// at which the body collider rests on the ground.
    /// </summary>
    public Vector3 GetGroundHoverPosition(Vector3 worldPoint, float referenceY)
    {
        float surfaceY = GetSurfaceBelow(worldPoint, referenceY);
        Collider bodyCollider = GetComponent<Collider>();
        float halfHeight = bodyCollider != null
            ? Mathf.Max(0.1f, bodyCollider.bounds.extents.y)
            : 0.5f;

        return new Vector3(worldPoint.x, surfaceY + halfHeight + 0.02f, worldPoint.z);
    }

    public float GetGroundSurfaceY(Vector3 worldPoint, float referenceY)
    {
        return GetSurfaceBelow(worldPoint, referenceY);
    }

    private float GetSurfaceBelow(Vector3 worldPoint, float referenceY)
    {
        Physics.SyncTransforms();
        Vector3 origin = new Vector3(worldPoint.x, referenceY + 100f, worldPoint.z);
        RaycastHit[] hits = Physics.RaycastAll(
            origin,
            Vector3.down,
            300f,
            ~0,
            QueryTriggerInteraction.Ignore);

        float surfaceY = float.NegativeInfinity;
        for (int i = 0; i < hits.Length; i++)
        {
            if (hits[i].collider == null ||
                hits[i].collider.transform.IsChildOf(transform) ||
                hits[i].point.y > referenceY + 0.01f)
            {
                continue;
            }

            surfaceY = Mathf.Max(surfaceY, hits[i].point.y);
        }

        return float.IsNegativeInfinity(surfaceY) ? 0f : surfaceY;
    }

    private static bool KeyHeld(Key key)
    {
        return Keyboard.current != null && Keyboard.current[key].isPressed;
    }

    private static bool KeyDown(Key key)
    {
        return Keyboard.current != null && Keyboard.current[key].wasPressedThisFrame;
    }
}
