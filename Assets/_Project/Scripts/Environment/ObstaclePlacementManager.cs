using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

public enum ObstacleType
{
    Building,
    Tree,
    Pole,
    TemporaryStructure
}

public class ObstaclePlacementManager : MonoBehaviour
{
    [Header("Placement")]
    [SerializeField] private ObstacleType selectedObstacleType = ObstacleType.Building;
    [SerializeField, Min(0.25f)] private float obstacleHeight = 4f;
    [SerializeField] private Vector3 obstacleSize = new Vector3(2f, 4f, 2f);
    [SerializeField, Min(0f)] private float placementRotationDegrees;
    [SerializeField] private LayerMask placementMask = ~0;
    [SerializeField] private Transform obstacleParent;

    private GridManager gridManager;
    private PathfindingManager pathfindingManager;
    private Transform drone;
    private Transform startPad;
    private Transform destinationPad;
    private Material obstacleMaterial;
    private bool placementMode;
    private bool removeMode;
    private int obstacleCounter;

    public bool PlacementMode => placementMode;
    public bool RemoveMode => removeMode;
    public ObstacleType SelectedObstacleType => selectedObstacleType;
    public float PlacementRotationDegrees => placementRotationDegrees;

    private void Awake()
    {
        gridManager = FindFirstObjectByType<GridManager>();
        pathfindingManager = FindFirstObjectByType<PathfindingManager>();

        GameObject droneObject = GameObject.Find("Drone");
        GameObject startObject = GameObject.Find("StartLandingPad");
        GameObject destinationObject = GameObject.Find("DestinationLandingPad");
        GameObject obstacleGroup = GameObject.Find("Obstacles");

        drone = droneObject != null ? droneObject.transform : null;
        startPad = startObject != null ? startObject.transform : null;
        destinationPad = destinationObject != null ? destinationObject.transform : null;
        obstacleParent = obstacleParent != null
            ? obstacleParent
            : obstacleGroup != null ? obstacleGroup.transform : transform;

        GameObject existingObstacle = GameObject.Find("Obstacle_01");
        if (existingObstacle != null)
        {
            Renderer renderer = existingObstacle.GetComponent<Renderer>();
            if (renderer != null)
            {
                obstacleMaterial = renderer.sharedMaterial;
            }
        }
    }

    private void Update()
    {
        if (!placementMode || Mouse.current == null)
        {
            return;
        }

        if (!Mouse.current.leftButton.wasPressedThisFrame)
        {
            return;
        }

        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
        {
            return;
        }

        Camera activeCamera = GetActiveCamera();
        if (activeCamera == null)
        {
            return;
        }

        Ray ray = activeCamera.ScreenPointToRay(Mouse.current.position.ReadValue());
        if (removeMode)
        {
            RemoveObstacle(ray);
        }
        else
        {
            PlaceObstacle(ray);
        }
    }

    public void EnableAddMode()
    {
        placementMode = true;
        removeMode = false;
    }

    public void EnableRemoveMode()
    {
        placementMode = true;
        removeMode = true;
    }

    public void DisableMode()
    {
        placementMode = false;
        removeMode = false;
    }

    public void ToggleAddMode()
    {
        if (placementMode && !removeMode)
        {
            DisableMode();
        }
        else
        {
            EnableAddMode();
        }
    }

    public void ToggleRemoveMode()
    {
        if (placementMode && removeMode)
        {
            DisableMode();
        }
        else
        {
            EnableRemoveMode();
        }
    }

    public void SelectObstacleType(ObstacleType type)
    {
        selectedObstacleType = type;
        ApplySelectedDefaults();
    }

    public void SelectObstacleType(string typeName)
    {
        if (string.IsNullOrEmpty(typeName))
        {
            return;
        }

        string normalized = typeName.Replace(" ", string.Empty).ToLowerInvariant();
        if (normalized.Contains("tree"))
        {
            SelectObstacleType(ObstacleType.Tree);
        }
        else if (normalized.Contains("pole"))
        {
            SelectObstacleType(ObstacleType.Pole);
        }
        else if (normalized.Contains("temporary"))
        {
            SelectObstacleType(ObstacleType.TemporaryStructure);
        }
        else
        {
            SelectObstacleType(ObstacleType.Building);
        }
    }

    public void CycleObstacleType()
    {
        selectedObstacleType = (ObstacleType)(((int)selectedObstacleType + 1) %
                                              System.Enum.GetValues(typeof(ObstacleType)).Length);
        ApplySelectedDefaults();
    }

    public void RotatePlacement(float degrees)
    {
        placementRotationDegrees = Mathf.Repeat(placementRotationDegrees + degrees, 360f);
    }

    public void RegenerateAfterObstacleChange()
    {
        if (gridManager != null)
        {
            gridManager.RefreshObstacleStates();
        }

        if (pathfindingManager != null)
        {
            pathfindingManager.NotifyObstacleChanged();
        }
    }

    private void PlaceObstacle(Ray ray)
    {
        if (!Physics.Raycast(ray, out RaycastHit hit, 500f, placementMask, QueryTriggerInteraction.Ignore))
        {
            return;
        }

        if (!IsGround(hit.collider))
        {
            return;
        }

        ObstacleProfile profile = GetProfile();
        Vector3 position = hit.point + Vector3.up * profile.height * 0.5f;
        if (IsOnLandingPad(position) || IsTooCloseToDrone(position))
        {
            return;
        }

        GameObject obstacle = CreateObstacle(profile);
        obstacle.name = "UserObstacle_" + selectedObstacleType + "_" +
                        (++obstacleCounter).ToString("00");
        obstacle.transform.SetParent(obstacleParent);
        obstacle.transform.position = position;
        obstacle.transform.rotation = Quaternion.Euler(0f, placementRotationDegrees, 0f);

        RegenerateAfterObstacleChange();
    }

    private GameObject CreateObstacle(ObstacleProfile profile)
    {
        GameObject root = new GameObject("UserObstacle");
        BoxCollider box = root.AddComponent<BoxCollider>();
        box.size = profile.colliderSize;
        box.center = Vector3.zero;

        switch (selectedObstacleType)
        {
            case ObstacleType.Tree:
                AddTreeVisuals(root, profile);
                break;
            case ObstacleType.Pole:
                AddPoleVisuals(root, profile);
                break;
            case ObstacleType.TemporaryStructure:
                AddTemporaryStructureVisuals(root, profile);
                break;
            default:
                AddBuildingVisuals(root, profile);
                break;
        }

        return root;
    }

    private void AddBuildingVisuals(GameObject root, ObstacleProfile profile)
    {
        GameObject body = CreateVisualPrimitive(
            PrimitiveType.Cube,
            "BuildingBody",
            root.transform,
            profile.visualSize,
            Vector3.zero,
            GetObstacleMaterial());
        AddRoofDetail(root.transform, profile.visualSize);
    }

    private void AddTreeVisuals(GameObject root, ObstacleProfile profile)
    {
        float trunkHeight = profile.height * 0.55f;
        GameObject trunk = CreateVisualPrimitive(
            PrimitiveType.Cylinder,
            "TreeTrunk",
            root.transform,
            new Vector3(profile.width * 0.22f, trunkHeight * 0.5f, profile.depth * 0.22f),
            new Vector3(0f, -profile.height * 0.5f + trunkHeight * 0.5f, 0f),
            GetObstacleMaterial());
        CreateVisualPrimitive(
            PrimitiveType.Sphere,
            "TreeCrown",
            root.transform,
            new Vector3(profile.width, profile.height * 0.55f, profile.depth),
            new Vector3(0f, profile.height * 0.12f, 0f),
            GetObstacleMaterial());
    }

    private void AddPoleVisuals(GameObject root, ObstacleProfile profile)
    {
        CreateVisualPrimitive(
            PrimitiveType.Cylinder,
            "PoleBody",
            root.transform,
            new Vector3(profile.width, profile.height * 0.5f, profile.depth),
            Vector3.zero,
            GetObstacleMaterial());
        CreateVisualPrimitive(
            PrimitiveType.Sphere,
            "PoleCap",
            root.transform,
            Vector3.one * profile.width * 2.5f,
            new Vector3(0f, profile.height * 0.48f, 0f),
            GetObstacleMaterial());
    }

    private void AddTemporaryStructureVisuals(GameObject root, ObstacleProfile profile)
    {
        CreateVisualPrimitive(
            PrimitiveType.Cube,
            "TemporaryBody",
            root.transform,
            profile.visualSize,
            Vector3.zero,
            GetObstacleMaterial());
        AddRoofDetail(root.transform, profile.visualSize);
    }

    private void AddRoofDetail(Transform parent, Vector3 bodySize)
    {
        CreateVisualPrimitive(
            PrimitiveType.Cube,
            "RoofUnit",
            parent,
            new Vector3(bodySize.x * 0.28f, 0.18f, bodySize.z * 0.28f),
            new Vector3(0f, bodySize.y * 0.53f, 0f),
            GetObstacleMaterial());
    }

    private GameObject CreateVisualPrimitive(
        PrimitiveType primitiveType,
        string objectName,
        Transform parent,
        Vector3 scale,
        Vector3 localPosition,
        Material material)
    {
        GameObject visual = GameObject.CreatePrimitive(primitiveType);
        visual.name = objectName;
        visual.transform.SetParent(parent, false);
        visual.transform.localPosition = localPosition;
        visual.transform.localScale = scale;
        Collider collider = visual.GetComponent<Collider>();
        if (collider != null)
        {
            // Decorative meshes remain children of the obstacle but never
            // participate in physics or grid occupancy. The root owns the
            // single navigation collider.
            collider.enabled = false;
        }

        Renderer renderer = visual.GetComponent<Renderer>();
        if (renderer != null && material != null)
        {
            renderer.sharedMaterial = material;
        }
        return visual;
    }

    private Material GetObstacleMaterial()
    {
        return obstacleMaterial;
    }

    private ObstacleProfile GetProfile()
    {
        switch (selectedObstacleType)
        {
            case ObstacleType.Tree:
                return new ObstacleProfile(1.8f, 1.8f, 7f);
            case ObstacleType.Pole:
                return new ObstacleProfile(0.7f, 0.7f, 8f);
            case ObstacleType.TemporaryStructure:
                return new ObstacleProfile(4f, 3f, 3.5f);
            default:
                return new ObstacleProfile(
                    Mathf.Max(0.25f, obstacleSize.x),
                    Mathf.Max(0.25f, obstacleSize.z),
                    Mathf.Max(0.25f, obstacleSize.y));
        }
    }

    private void ApplySelectedDefaults()
    {
        ObstacleProfile profile = GetProfile();
        obstacleSize = profile.visualSize;
        obstacleHeight = profile.height;
    }

    private readonly struct ObstacleProfile
    {
        public readonly float width;
        public readonly float depth;
        public readonly float height;
        public readonly Vector3 visualSize;
        public readonly Vector3 colliderSize;

        public ObstacleProfile(float width, float depth, float height)
        {
            this.width = width;
            this.depth = depth;
            this.height = height;
            visualSize = new Vector3(width, height, depth);
            colliderSize = visualSize;
        }
    }

    private void RemoveObstacle(Ray ray)
    {
        if (!Physics.Raycast(ray, out RaycastHit hit, 500f, placementMask, QueryTriggerInteraction.Ignore))
        {
            return;
        }

        Transform current = hit.collider.transform;
        while (current != null && current != obstacleParent)
        {
            if (current.name.StartsWith("UserObstacle_"))
            {
                Destroy(current.gameObject);
                RegenerateAfterObstacleChange();
                return;
            }

            current = current.parent;
        }
    }

    private bool IsGround(Collider collider)
    {
        if (collider == null)
        {
            return false;
        }

        Transform current = collider.transform;
        while (current != null)
        {
            if (current.name == "Ground")
            {
                return true;
            }

            current = current.parent;
        }

        return false;
    }

    private bool IsOnLandingPad(Vector3 position)
    {
        return IsInsideRendererBounds(startPad, position) ||
               IsInsideRendererBounds(destinationPad, position);
    }

    private static bool IsInsideRendererBounds(Transform target, Vector3 position)
    {
        if (target == null)
        {
            return false;
        }

        Renderer renderer = target.GetComponent<Renderer>();
        return renderer != null && renderer.bounds.Contains(position);
    }

    private bool IsTooCloseToDrone(Vector3 position)
    {
        return drone != null &&
               Vector3.Distance(
                   new Vector3(drone.position.x, 0f, drone.position.z),
                   new Vector3(position.x, 0f, position.z)) < 4f;
    }

    private static Camera GetActiveCamera()
    {
        Camera main = Camera.main;
        if (main != null && main.enabled)
        {
            return main;
        }

        Camera[] cameras = Camera.allCameras;
        for (int i = 0; i < cameras.Length; i++)
        {
            if (cameras[i] != null && cameras[i].enabled)
            {
                return cameras[i];
            }
        }

        return null;
    }
}
