using System;
using UnityEngine;

public enum DroneSensorDirection
{
    Forward,
    Backward,
    Left,
    Right,
    Upward,
    Downward
}

[Serializable]
public sealed class DroneSensorReading
{
    public DroneSensorDirection direction;
    public bool isDetected;
    public float distance;
    public float maxRange;
    public Vector3 detectionDirection;
    public string detectedObjectName = string.Empty;
    public Transform detectedObject;
    public float lastUpdateTime;

    public bool IsClear => !isDetected;
}

public class DroneSensorSystem : MonoBehaviour
{
    [Header("Sensor Configuration")]
    [SerializeField, Min(0.1f)] private float sensorRange = 12f;
    [SerializeField, Min(0f)] private float sphereCastRadius = 0.18f;
    [SerializeField, Min(0.01f)] private float detectionInterval = 0.1f;
    [SerializeField, Min(0f)] private float minimumDetectionDistance = 0.05f;
    [SerializeField] private LayerMask obstacleMask = ~0;
    [SerializeField] private bool inheritPathfindingObstacleMask = true;
    [SerializeField] private Transform[] ignoredObjects;

    [Header("Visualization")]
    [SerializeField] private bool visualizationEnabled;
    [SerializeField] private bool showDetectionRange = true;
    [SerializeField] private Color clearColor = new Color(0.2f, 1f, 0.45f, 0.75f);
    [SerializeField] private Color detectedColor = new Color(1f, 0.18f, 0.12f, 1f);
    [SerializeField, Min(0.005f)] private float visualizationWidth = 0.025f;

    private readonly DroneSensorReading[] readings =
    {
        new DroneSensorReading { direction = DroneSensorDirection.Forward },
        new DroneSensorReading { direction = DroneSensorDirection.Backward },
        new DroneSensorReading { direction = DroneSensorDirection.Left },
        new DroneSensorReading { direction = DroneSensorDirection.Right },
        new DroneSensorReading { direction = DroneSensorDirection.Upward },
        new DroneSensorReading { direction = DroneSensorDirection.Downward }
    };

    private readonly RaycastHit[] hitBuffer = new RaycastHit[16];
    private readonly LineRenderer[] visualizationLines = new LineRenderer[6];
    private PathfindingManager pathfindingManager;
    private Material visualizationMaterial;
    private float nextUpdateTime;
    private bool referencesResolved;

    public float SensorRange => sensorRange;
    public float DetectionInterval => detectionInterval;
    public bool VisualizationEnabled => visualizationEnabled;
    public DroneSensorReading Forward => readings[0];
    public DroneSensorReading Backward => readings[1];
    public DroneSensorReading Left => readings[2];
    public DroneSensorReading Right => readings[3];
    public DroneSensorReading Upward => readings[4];
    public DroneSensorReading Downward => readings[5];

    private void Awake()
    {
        ResolveReferences();
        CreateVisualizationLines();
        UpdateReadings(true);
    }

    private void Update()
    {
        if (Time.time >= nextUpdateTime)
        {
            nextUpdateTime = Time.time + detectionInterval;
            UpdateReadings(false);
        }
    }

    public DroneSensorReading GetReading(DroneSensorDirection direction)
    {
        return readings[(int)direction];
    }

    public void SetVisualizationEnabled(bool enabled)
    {
        visualizationEnabled = enabled;
        UpdateVisualizationVisibility();
    }

    public void ToggleVisualization()
    {
        SetVisualizationEnabled(!visualizationEnabled);
    }

    public void SetSensorRange(float range)
    {
        sensorRange = Mathf.Max(0.1f, range);
        UpdateReadings(true);
    }

    private void UpdateReadings(bool force)
    {
        ResolveReferences();
        if (!force && detectionInterval <= 0f)
        {
            return;
        }

        for (int i = 0; i < readings.Length; i++)
        {
            DroneSensorReading reading = readings[i];
            Vector3 direction = GetWorldDirection(reading.direction);
            reading.detectionDirection = direction;
            reading.maxRange = sensorRange;
            reading.lastUpdateTime = Time.time;
            reading.isDetected = false;
            reading.distance = sensorRange;
            reading.detectedObject = null;
            reading.detectedObjectName = string.Empty;

            int hitCount = Physics.SphereCastNonAlloc(
                transform.position,
                sphereCastRadius,
                direction,
                hitBuffer,
                sensorRange,
                obstacleMask,
                QueryTriggerInteraction.Ignore);

            float nearestDistance = sensorRange;
            Collider nearestCollider = null;
            for (int hitIndex = 0; hitIndex < hitCount; hitIndex++)
            {
                RaycastHit hit = hitBuffer[hitIndex];
                Collider collider = hit.collider;
                if (collider == null ||
                    IsOwnCollider(collider) ||
                    IsExplicitlyIgnored(collider.transform) ||
                    !IsNavigationObstacle(collider.transform) ||
                    hit.distance < minimumDetectionDistance ||
                    hit.distance >= nearestDistance)
                {
                    continue;
                }

                nearestDistance = hit.distance;
                nearestCollider = collider;
            }

            if (nearestCollider != null)
            {
                reading.isDetected = true;
                reading.distance = nearestDistance;
                reading.detectedObject = GetNavigationObject(nearestCollider.transform);
                reading.detectedObjectName = reading.detectedObject != null
                    ? reading.detectedObject.name
                    : nearestCollider.transform.name;
            }

            UpdateVisualizationLine(i, reading);
        }
    }

    private void ResolveReferences()
    {
        if (referencesResolved)
        {
            return;
        }

        pathfindingManager = FindFirstObjectByType<PathfindingManager>();
        if (inheritPathfindingObstacleMask && pathfindingManager != null)
        {
            obstacleMask = pathfindingManager.ObstacleLayerMask;
        }
        referencesResolved = true;
    }

    private Vector3 GetWorldDirection(DroneSensorDirection direction)
    {
        switch (direction)
        {
            case DroneSensorDirection.Backward:
                return -transform.forward;
            case DroneSensorDirection.Left:
                return -transform.right;
            case DroneSensorDirection.Right:
                return transform.right;
            case DroneSensorDirection.Upward:
                return transform.up;
            case DroneSensorDirection.Downward:
                return -transform.up;
            default:
                return transform.forward;
        }
    }

    private bool IsOwnCollider(Collider collider)
    {
        return collider.transform == transform ||
               collider.transform.IsChildOf(transform);
    }

    private bool IsExplicitlyIgnored(Transform candidate)
    {
        if (ignoredObjects == null)
        {
            return false;
        }

        for (int i = 0; i < ignoredObjects.Length; i++)
        {
            Transform ignored = ignoredObjects[i];
            if (ignored != null &&
                (candidate == ignored || candidate.IsChildOf(ignored)))
            {
                return true;
            }
        }

        return false;
    }

    private static Transform GetNavigationObject(Transform candidate)
    {
        Transform current = candidate;
        while (current != null)
        {
            if (current.name.StartsWith("UserObstacle_"))
            {
                return current;
            }

            if (current.parent != null &&
                (current.parent.name == "Buildings" || current.parent.name == "Obstacles"))
            {
                return current;
            }

            current = current.parent;
        }

        return candidate;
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

    private void CreateVisualizationLines()
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null)
        {
            shader = Shader.Find("Unlit/Color");
        }

        visualizationMaterial = new Material(shader)
        {
            name = "DroneSensorVisualizationMaterial",
            color = clearColor,
            renderQueue = 3000
        };

        for (int i = 0; i < visualizationLines.Length; i++)
        {
            GameObject lineObject = new GameObject("Sensor_" + readings[i].direction);
            lineObject.transform.SetParent(transform, false);
            LineRenderer line = lineObject.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.positionCount = 2;
            line.widthMultiplier = visualizationWidth;
            line.sharedMaterial = visualizationMaterial;
            line.numCapVertices = 2;
            visualizationLines[i] = line;
        }

        UpdateVisualizationVisibility();
    }

    private void UpdateVisualizationLine(int index, DroneSensorReading reading)
    {
        LineRenderer line = visualizationLines[index];
        if (line == null)
        {
            return;
        }

        Vector3 start = transform.position;
        Vector3 end = start + reading.detectionDirection *
            (reading.isDetected ? reading.distance : reading.maxRange);
        line.SetPosition(0, start);
        line.SetPosition(1, end);
        line.startColor = reading.isDetected ? detectedColor : clearColor;
        line.endColor = line.startColor;
    }

    private void UpdateVisualizationVisibility()
    {
        for (int i = 0; i < visualizationLines.Length; i++)
        {
            if (visualizationLines[i] != null)
            {
                visualizationLines[i].enabled = visualizationEnabled &&
                    (showDetectionRange || readings[i].isDetected);
            }
        }
    }

    private void OnDrawGizmosSelected()
    {
        if (!showDetectionRange)
        {
            return;
        }

        Gizmos.color = visualizationEnabled ? clearColor : new Color(clearColor.r, clearColor.g, clearColor.b, 0.3f);
        Gizmos.DrawRay(transform.position, transform.forward * sensorRange);
        Gizmos.DrawRay(transform.position, -transform.forward * sensorRange);
        Gizmos.DrawRay(transform.position, transform.right * sensorRange);
        Gizmos.DrawRay(transform.position, -transform.right * sensorRange);
        Gizmos.DrawRay(transform.position, transform.up * sensorRange);
        Gizmos.DrawRay(transform.position, -transform.up * sensorRange);
    }

    private void OnDestroy()
    {
        if (visualizationMaterial != null)
        {
            Destroy(visualizationMaterial);
        }
    }
}
