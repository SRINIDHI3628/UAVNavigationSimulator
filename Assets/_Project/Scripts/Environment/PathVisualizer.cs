using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

[RequireComponent(typeof(LineRenderer))]
public class PathVisualizer : MonoBehaviour
{
    [Header("Colors")]
    [SerializeField] private Color walkableColor = new Color(0.18f, 0.8f, 0.35f, 0.10f);
    [SerializeField] private Color blockedColor = new Color(1f, 0.12f, 0.08f, 0.42f);
    [SerializeField] private Color startColor = new Color(0.2f, 1f, 0.35f, 1f);
    [SerializeField] private Color destinationColor = new Color(1f, 0.65f, 0.05f, 1f);
    [SerializeField] private Color currentCellColor = new Color(0.1f, 1f, 1f, 0.78f);
    [SerializeField] private Color aStarExploredColor = new Color(0.12f, 0.38f, 1f, 0.28f);
    [SerializeField] private Color dijkstraExploredColor = new Color(0.05f, 0.85f, 1f, 0.28f);
    [SerializeField] private Color pathColor = new Color(1f, 0.82f, 0.05f, 1f);
    [SerializeField] private Color completedPathColor = new Color(0.2f, 1f, 0.9f, 1f);

    [Header("Visibility")]
    [SerializeField] private bool gridVisible = true;
    [SerializeField] private bool obstaclesVisible = true;
    [SerializeField] private bool exploredVisible = true;
    [SerializeField] private bool routeVisible = true;
    [SerializeField] private bool markersVisible = true;
    [SerializeField] private bool waypointMarkersVisible = true;

    [Header("Search Animation")]
    [SerializeField] private bool animateSearch;
    [SerializeField, Min(1f)] private float exploredNodesPerSecond = 180f;

    [Header("Route Display")]
    [SerializeField] private bool drawGizmos = true;
    [SerializeField] private float waypointMarkerSize = 0.45f;
    [SerializeField] private float lineWidth = 0.22f;
    [SerializeField] private float overlayHeight = 0.06f;

    [Header("Selection Markers")]
    [SerializeField] private float selectionMarkerSize = 2.2f;
    [SerializeField, Min(1f)] private float selectionMarkerBeaconHeight = 9f;
    [SerializeField, Min(0.02f)] private float selectionMarkerBeamRadius = 0.12f;

    [SerializeField] private GridManager gridManager;
    private PathFollower pathFollower;
    private Transform drone;
    private LineRenderer lineRenderer;
    private LineRenderer completedLineRenderer;
    private LineRenderer missionRouteRenderer;
    private PathfindingResult result;
    private Vector3 startPosition;
    private Vector3 destinationPosition;
    private readonly List<GameObject> waypointMarkers = new List<GameObject>();
    private readonly List<GameObject> missionMarkers = new List<GameObject>();
    private readonly List<Vector3> visibleExploredPositions = new List<Vector3>();
    private Coroutine searchCoroutine;
    private Mesh gridMesh;
    private Mesh obstacleMesh;
    private Mesh exploredMesh;
    private Mesh currentCellMesh;
    private GameObject gridObject;
    private GameObject obstacleObject;
    private GameObject exploredObject;
    private GameObject currentCellObject;
    private GameObject startMarker;
    private GameObject destinationMarker;
    private bool selectionStartVisible;
    private bool selectionDestinationVisible;
    private Material gridMaterial;
    private Material obstacleMaterial;
    private Material exploredMaterial;
    private Material currentCellMaterial;
    private Material markerMaterial;
    private Material destinationMaterial;
    private PathfindingAlgorithm visualizedAlgorithm = PathfindingAlgorithm.AStar;
    private int exploredVisibleCount;
    private GridNode lastCurrentNode;

    public PathfindingResult Result => result;
    public float RouteCompletionPercent { get; private set; }
    public float RemainingRouteDistance { get; private set; }
    public int CurrentWaypointIndex { get; private set; }
    public bool IsSearchAnimating => searchCoroutine != null;
    public bool IsSearchPaused { get; private set; }
    public bool SearchAnimationEnabled => animateSearch;
    public bool GridVisible => gridVisible;
    public bool ExploredVisible => exploredVisible;
    public bool RouteVisible => routeVisible;
    public bool WaypointMarkersVisible => waypointMarkersVisible;
    public bool MissionVisible { get; private set; }

    private void Awake()
    {
        ResolveReferences();
        startMarker = FindExistingMarker("StartMarker");
        destinationMarker = FindExistingMarker("DestinationMarker");
        DisableDuplicateMarkers("StartMarker", startMarker);
        DisableDuplicateMarkers("DestinationMarker", destinationMarker);
        lineRenderer = GetComponent<LineRenderer>();
        ConfigureLine(lineRenderer, pathColor);

        GameObject completed = new GameObject("CompletedRouteRenderer");
        completed.transform.SetParent(transform, false);
        completedLineRenderer = completed.AddComponent<LineRenderer>();
        ConfigureLine(completedLineRenderer, completedPathColor);

        GameObject missionRoute = new GameObject("MissionRouteRenderer");
        missionRoute.transform.SetParent(transform, false);
        missionRouteRenderer = missionRoute.AddComponent<LineRenderer>();
        ConfigureLine(missionRouteRenderer, completedPathColor);

        CreateOverlayObjects();
        CreateOverlayMaterials();
        ClearVisualization();
    }

    private void Update()
    {
        RefreshDroneProgress();
        if (gridManager != null && gridManager.Nodes != null)
        {
            GridNode currentNode = GetCurrentDroneNode();
            if (currentNode != lastCurrentNode)
            {
                UpdateCurrentCellMesh();
            }
        }
    }

    public void SetAlgorithm(PathfindingAlgorithm algorithm)
    {
        visualizedAlgorithm = algorithm;
        if (result != null && exploredVisibleCount > 0)
        {
            RefreshExploredMesh();
        }
    }

    public void Visualize(PathfindingResult pathResult, Vector3 start, Vector3 destination)
    {
        ClearVisualization();
        result = pathResult;
        startPosition = start;
        destinationPosition = destination;
        RefreshGridMeshes();
        RefreshMarkers();

        if (result == null)
        {
            return;
        }

        if (animateSearch && result.exploredPositions.Count > 0)
        {
            searchCoroutine = StartCoroutine(AnimateExploration());
        }
        else
        {
            exploredVisibleCount = result.exploredPositions.Count;
            visibleExploredPositions.AddRange(result.exploredPositions);
            RefreshExploredMesh();
        }

        ConfigureRoute();
    }

    public void SetSelectionMarkers(
        bool hasStart,
        Vector3 start,
        bool hasDestination,
        Vector3 destination)
    {
        selectionStartVisible = hasStart;
        selectionDestinationVisible = hasDestination;

        startMarker = EnsureSelectionMarker(startMarker, "StartMarker", startColor);
        destinationMarker = EnsureSelectionMarker(
            destinationMarker,
            "DestinationMarker",
            Color.red);

        if (hasStart)
        {
            PositionSelectionMarker(startMarker, start);
        }
        if (hasDestination)
        {
            PositionSelectionMarker(destinationMarker, destination);
        }

        SetMarkerColor(startMarker, startColor);
        SetMarkerColor(destinationMarker, Color.red);

        SetActive(startMarker, hasStart && markersVisible);
        SetActive(destinationMarker, hasDestination && markersVisible);
    }

    public void VisualizeComparison(PathfindingComparisonReport comparison, bool showAStar)
    {
        if (comparison == null)
        {
            ClearVisualization();
            return;
        }

        SetAlgorithm(showAStar ? PathfindingAlgorithm.AStar : PathfindingAlgorithm.Dijkstra);
        PathfindingResult selected = showAStar
            ? comparison.aStar.pathResult
            : comparison.dijkstra.pathResult;
        Visualize(selected, comparison.startPosition, comparison.destinationPosition);
    }

    public void SetMissionWaypoints(
        IReadOnlyList<MissionWaypoint> missionWaypoints,
        int activeIndex,
        bool visible)
    {
        MissionVisible = visible;
        ClearMissionMarkers();

        if (missionWaypoints == null || missionWaypoints.Count == 0)
        {
            if (missionRouteRenderer != null)
            {
                missionRouteRenderer.positionCount = 0;
            }
            UpdateVisibility();
            return;
        }

        missionRouteRenderer.positionCount = missionWaypoints.Count;
        for (int i = 0; i < missionWaypoints.Count; i++)
        {
            MissionWaypoint waypoint = missionWaypoints[i];
            Vector3 position = waypoint.position + Vector3.up * (overlayHeight + 0.2f);
            missionRouteRenderer.SetPosition(i, position);

            GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            marker.name = "MissionWaypoint_" + waypoint.id;
            marker.transform.SetParent(transform, false);
            marker.transform.position = position;
            marker.transform.localScale = Vector3.one * waypointMarkerSize * 1.35f;
            Collider collider = marker.GetComponent<Collider>();
            if (collider != null)
            {
                collider.enabled = false;
            }

            Renderer renderer = marker.GetComponent<Renderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = markerMaterial;
                ApplyRendererColor(renderer, waypoint.completed
                    ? completedPathColor
                    : i == activeIndex
                        ? destinationColor
                        : currentCellColor);
            }
            missionMarkers.Add(marker);
        }

        UpdateVisibility();
    }

    public void ClearMissionVisualization()
    {
        MissionVisible = false;
        ClearMissionMarkers();
        if (missionRouteRenderer != null)
        {
            missionRouteRenderer.positionCount = 0;
        }
        UpdateVisibility();
    }

    public void PlaySearchAnimation()
    {
        if (result == null || result.exploredPositions.Count == 0)
        {
            return;
        }

        if (exploredVisibleCount >= result.exploredPositions.Count)
        {
            exploredVisibleCount = 0;
            visibleExploredPositions.Clear();
            RefreshExploredMesh();
        }

        if (searchCoroutine == null)
        {
            searchCoroutine = StartCoroutine(AnimateExploration());
        }
        IsSearchPaused = false;
    }

    public void ToggleSearchAnimation()
    {
        animateSearch = !animateSearch;
        if (!animateSearch)
        {
            SkipSearchAnimation();
        }
    }

    public void PauseSearchAnimation()
    {
        IsSearchPaused = true;
    }

    public void ResumeSearchAnimation()
    {
        if (searchCoroutine != null)
        {
            IsSearchPaused = false;
        }
    }

    public void SkipSearchAnimation()
    {
        StopSearchAnimation();
        if (result == null)
        {
            return;
        }

        exploredVisibleCount = result.exploredPositions.Count;
        visibleExploredPositions.Clear();
        visibleExploredPositions.AddRange(result.exploredPositions);
        RefreshExploredMesh();
    }

    public void StopSearchAnimation()
    {
        if (searchCoroutine != null)
        {
            StopCoroutine(searchCoroutine);
            searchCoroutine = null;
        }

        IsSearchPaused = false;
    }

    public void ClearVisualization()
    {
        StopSearchAnimation();
        result = null;
        exploredVisibleCount = 0;
        visibleExploredPositions.Clear();
        RouteCompletionPercent = 0f;
        RemainingRouteDistance = 0f;
        CurrentWaypointIndex = 0;

        if (lineRenderer != null)
        {
            lineRenderer.positionCount = 0;
        }
        if (completedLineRenderer != null)
        {
            completedLineRenderer.positionCount = 0;
        }

        ClearWaypointMarkers();
        selectionStartVisible = false;
        selectionDestinationVisible = false;
        SetActive(startMarker, false);
        SetActive(destinationMarker, false);
        RefreshExploredMesh();
        UpdateVisibility();
    }

    public void ToggleGridVisibility()
    {
        gridVisible = !gridVisible;
        UpdateVisibility();
    }

    public void ToggleObstaclesVisibility()
    {
        obstaclesVisible = !obstaclesVisible;
        UpdateVisibility();
    }

    public void ToggleExploredVisibility()
    {
        exploredVisible = !exploredVisible;
        UpdateVisibility();
    }

    public void ToggleRouteVisibility()
    {
        routeVisible = !routeVisible;
        UpdateVisibility();
    }

    public void ToggleMarkersVisibility()
    {
        markersVisible = !markersVisible;
        UpdateVisibility();
    }

    public void ToggleWaypointMarkers()
    {
        waypointMarkersVisible = !waypointMarkersVisible;
        SetWaypointMarkersActive(waypointMarkersVisible);
    }

    public void SetAnimationSpeed(float nodesPerSecond)
    {
        exploredNodesPerSecond = Mathf.Max(1f, nodesPerSecond);
    }

    private IEnumerator AnimateExploration()
    {
        float accumulator = 0f;
        while (result != null && exploredVisibleCount < result.exploredPositions.Count)
        {
            if (!IsSearchPaused)
            {
                accumulator += Mathf.Max(0.0001f, Time.unscaledDeltaTime) * exploredNodesPerSecond;
                int targetCount = Mathf.Min(
                    result.exploredPositions.Count,
                    exploredVisibleCount + Mathf.Max(1, Mathf.FloorToInt(accumulator)));
                int added = targetCount - exploredVisibleCount;
                if (added > 0)
                {
                    accumulator -= added;
                    for (int i = exploredVisibleCount; i < targetCount; i++)
                    {
                        visibleExploredPositions.Add(result.exploredPositions[i]);
                    }
                    exploredVisibleCount = targetCount;
                    RefreshExploredMesh();
                }
            }

            yield return null;
        }

        searchCoroutine = null;
        IsSearchPaused = false;
    }

    private void ConfigureRoute()
    {
        if (result == null || !result.success || result.waypoints.Count == 0)
        {
            return;
        }

        Vector3[] route = new Vector3[result.waypoints.Count];
        for (int i = 0; i < route.Length; i++)
        {
            route[i] = result.waypoints[i] + Vector3.up * overlayHeight;
        }

        lineRenderer.positionCount = route.Length;
        lineRenderer.SetPositions(route);
        completedLineRenderer.positionCount = 0;
        CreateWaypointMarkers();
        RefreshDroneProgress();
        UpdateVisibility();
    }

    private void RefreshDroneProgress()
    {
        if (result == null || !result.success || result.waypoints.Count == 0)
        {
            return;
        }

        CurrentWaypointIndex = pathFollower != null
            ? Mathf.Clamp(pathFollower.CurrentWaypointIndex, 0, result.waypoints.Count)
            : 0;

        if (drone != null && CurrentWaypointIndex == 0 &&
            Vector3.Distance(drone.position, result.waypoints[result.waypoints.Count - 1]) < gridManager.CellSize)
        {
            CurrentWaypointIndex = result.waypoints.Count;
        }

        RouteCompletionPercent = result.waypoints.Count <= 1
            ? 100f
            : Mathf.Clamp01((float)CurrentWaypointIndex / (result.waypoints.Count - 1)) * 100f;

        RemainingRouteDistance = 0f;
        if (drone != null && CurrentWaypointIndex < result.waypoints.Count)
        {
            RemainingRouteDistance += Vector3.Distance(
                drone.position,
                result.waypoints[CurrentWaypointIndex]);
        }
        for (int i = Mathf.Max(1, CurrentWaypointIndex + 1); i < result.waypoints.Count; i++)
        {
            RemainingRouteDistance += Vector3.Distance(
                result.waypoints[i - 1],
                result.waypoints[i]);
        }

        int completedCount = Mathf.Clamp(CurrentWaypointIndex + 1, 0, result.waypoints.Count);
        if (completedCount > 1)
        {
            completedLineRenderer.positionCount = completedCount;
            for (int i = 0; i < completedCount; i++)
            {
                completedLineRenderer.SetPosition(
                    i,
                    result.waypoints[i] + Vector3.up * (overlayHeight + 0.015f));
            }
        }
        else
        {
            completedLineRenderer.positionCount = 0;
        }
    }

    private void RefreshGridMeshes()
    {
        if (gridManager == null || gridManager.Nodes == null)
        {
            return;
        }

        List<Vector3> walkable = new List<Vector3>();
        List<Vector3> blocked = new List<Vector3>();
        for (int x = 0; x < gridManager.GridSizeX; x++)
        {
            for (int z = 0; z < gridManager.GridSizeZ; z++)
            {
                GridNode node = gridManager.Nodes[x, z];
                (node.walkable ? walkable : blocked).Add(node.worldPosition);
            }
        }

        BuildCellMesh(gridMesh, walkable);
        BuildCellMesh(obstacleMesh, blocked);
        RefreshExploredMesh();
        UpdateCurrentCellMesh();
        UpdateVisibility();
    }

    private void RefreshExploredMesh()
    {
        if (exploredMesh == null)
        {
            return;
        }

        BuildCellMesh(exploredMesh, visibleExploredPositions);
        if (exploredMaterial != null)
        {
            exploredMaterial.color = visualizedAlgorithm == PathfindingAlgorithm.AStar
                ? aStarExploredColor
                : dijkstraExploredColor;
        }
    }

    private void UpdateCurrentCellMesh()
    {
        if (gridManager == null || currentCellMesh == null)
        {
            return;
        }

        GridNode current = GetCurrentDroneNode();
        lastCurrentNode = current;
        BuildCellMesh(currentCellMesh, current == null
            ? new List<Vector3>()
            : new List<Vector3> { current.worldPosition });
    }

    private GridNode GetCurrentDroneNode()
    {
        return gridManager == null || drone == null
            ? null
            : gridManager.GetNearestNodeFromWorldPosition(drone.position);
    }

    private void RefreshMarkers()
    {
        startMarker = EnsureSelectionMarker(startMarker, "StartMarker", startColor);
        destinationMarker = EnsureSelectionMarker(
            destinationMarker,
            "DestinationMarker",
            Color.red);

        PositionSelectionMarker(startMarker, startPosition);
        PositionSelectionMarker(destinationMarker, destinationPosition);
        SetMarkerColor(startMarker, startColor);
        SetMarkerColor(destinationMarker, Color.red);

        selectionStartVisible = true;
        selectionDestinationVisible = true;
        SetActive(startMarker, markersVisible);
        SetActive(destinationMarker, markersVisible);
        UpdateVisibility();
    }

    private void CreateWaypointMarkers()
    {
        ClearWaypointMarkers();
        for (int i = 0; i < result.waypoints.Count; i++)
        {
            GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            marker.name = "WaypointMarker_" + i;
            marker.transform.SetParent(transform, false);
            marker.transform.position = result.waypoints[i] + Vector3.up * (overlayHeight + 0.08f);
            marker.transform.localScale = Vector3.one * waypointMarkerSize;
            Collider collider = marker.GetComponent<Collider>();
            if (collider != null)
            {
                // Disable immediately so a click in the same frame cannot be
                // intercepted by a route marker before Destroy takes effect.
                collider.enabled = false;
                Destroy(collider);
            }
            marker.GetComponent<Renderer>().sharedMaterial = markerMaterial;
            waypointMarkers.Add(marker);
        }
        SetWaypointMarkersActive(waypointMarkersVisible);
    }

    private void ClearWaypointMarkers()
    {
        for (int i = 0; i < waypointMarkers.Count; i++)
        {
            if (waypointMarkers[i] != null)
            {
                DestroyMarker(waypointMarkers[i]);
            }
        }
        waypointMarkers.Clear();
    }

    private void ClearMissionMarkers()
    {
        for (int i = 0; i < missionMarkers.Count; i++)
        {
            if (missionMarkers[i] != null)
            {
                DestroyMarker(missionMarkers[i]);
            }
        }
        missionMarkers.Clear();
    }

    private static void DestroyMarker(GameObject marker)
    {
        if (Application.isPlaying)
        {
            Destroy(marker);
        }
        else
        {
            DestroyImmediate(marker);
        }
    }

    private void SetWaypointMarkersActive(bool active)
    {
        for (int i = 0; i < waypointMarkers.Count; i++)
        {
            if (waypointMarkers[i] != null)
            {
                waypointMarkers[i].SetActive(active);
            }
        }
    }

    private void CreateOverlayObjects()
    {
        gridObject = CreateMeshObject("GridSurface", out gridMesh);
        obstacleObject = CreateMeshObject("ObstacleSurface", out obstacleMesh);
        exploredObject = CreateMeshObject("ExploredSurface", out exploredMesh);
        currentCellObject = CreateMeshObject("CurrentDroneCell", out currentCellMesh);
    }

    private GameObject CreateMeshObject(string objectName, out Mesh mesh)
    {
        GameObject go = new GameObject(objectName);
        go.transform.SetParent(transform, false);
        go.AddComponent<MeshFilter>();
        go.AddComponent<MeshRenderer>();
        mesh = new Mesh { name = objectName + "Mesh" };
        mesh.MarkDynamic();
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        return go;
    }

    private void CreateOverlayMaterials()
    {
        gridMaterial = CreateMaterial("GridMaterial", walkableColor);
        obstacleMaterial = CreateMaterial("ObstacleMaterial", blockedColor);
        exploredMaterial = CreateMaterial("ExploredMaterial", aStarExploredColor);
        currentCellMaterial = CreateMaterial("CurrentCellMaterial", currentCellColor);
        markerMaterial = CreateMaterial("WaypointMaterial", pathColor);
        destinationMaterial = CreateMaterial("DestinationMaterial", destinationColor);
        gridObject.GetComponent<MeshRenderer>().sharedMaterial = gridMaterial;
        obstacleObject.GetComponent<MeshRenderer>().sharedMaterial = obstacleMaterial;
        exploredObject.GetComponent<MeshRenderer>().sharedMaterial = exploredMaterial;
        currentCellObject.GetComponent<MeshRenderer>().sharedMaterial = currentCellMaterial;
    }

    private Material CreateMaterial(string materialName, Color color)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null)
        {
            shader = Shader.Find("Unlit/Color");
        }
        Material material = new Material(shader) { name = materialName };
        material.color = color;
        material.renderQueue = 3000;
        if (material.HasProperty("_Surface")) material.SetFloat("_Surface", 1f);
        if (material.HasProperty("_Blend")) material.SetFloat("_Blend", 0f);
        if (material.HasProperty("_SrcBlend")) material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        if (material.HasProperty("_DstBlend")) material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        if (material.HasProperty("_ZWrite")) material.SetFloat("_ZWrite", 0f);
        return material;
    }

    private void BuildCellMesh(Mesh mesh, IList<Vector3> positions)
    {
        if (mesh == null)
        {
            return;
        }

        mesh.Clear();
        float half = gridManager != null ? gridManager.CellSize * 0.44f : 0.44f;
        Vector3[] vertices = new Vector3[positions.Count * 4];
        int[] triangles = new int[positions.Count * 6];
        for (int i = 0; i < positions.Count; i++)
        {
            Vector3 p = positions[i] + Vector3.up * overlayHeight;
            int v = i * 4;
            vertices[v] = p + new Vector3(-half, 0f, -half);
            vertices[v + 1] = p + new Vector3(-half, 0f, half);
            vertices[v + 2] = p + new Vector3(half, 0f, half);
            vertices[v + 3] = p + new Vector3(half, 0f, -half);
            int t = i * 6;
            triangles[t] = v;
            triangles[t + 1] = v + 2;
            triangles[t + 2] = v + 1;
            triangles[t + 3] = v;
            triangles[t + 4] = v + 3;
            triangles[t + 5] = v + 2;
        }
        mesh.vertices = vertices;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();
    }

    private void ConfigureLine(LineRenderer renderer, Color color)
    {
        renderer.useWorldSpace = true;
        renderer.widthMultiplier = lineWidth;
        renderer.positionCount = 0;
        renderer.startColor = color;
        renderer.endColor = color;
        renderer.numCornerVertices = 4;
        renderer.numCapVertices = 4;
        renderer.sharedMaterial = CreateMaterial("RouteLineMaterial", color);
    }

    private GameObject CreateSelectionMarker(string markerName, Color color)
    {
        Material material = CreateMaterial(markerName + "Material", color);

        GameObject marker = new GameObject(markerName);
        marker.transform.SetParent(transform, false);

        GameObject head = CreateMarkerPrimitive(marker.transform, "Head", PrimitiveType.Sphere);
        head.transform.localPosition = Vector3.up * selectionMarkerBeaconHeight;
        head.transform.localScale = Vector3.one * selectionMarkerSize;
        head.GetComponent<Renderer>().sharedMaterial = material;

        GameObject beam = CreateMarkerPrimitive(marker.transform, "Beam", PrimitiveType.Cylinder);
        beam.transform.localPosition = Vector3.up * (selectionMarkerBeaconHeight * 0.5f);
        beam.transform.localScale = new Vector3(
            selectionMarkerBeamRadius * 2f,
            selectionMarkerBeaconHeight * 0.5f,
            selectionMarkerBeamRadius * 2f);
        beam.GetComponent<Renderer>().sharedMaterial = material;

        GameObject baseDisc = CreateMarkerPrimitive(marker.transform, "Base", PrimitiveType.Cylinder);
        baseDisc.transform.localPosition = Vector3.up * 0.08f;
        baseDisc.transform.localScale = new Vector3(
            selectionMarkerSize * 1.6f,
            0.08f,
            selectionMarkerSize * 1.6f);
        baseDisc.GetComponent<Renderer>().sharedMaterial = material;

        return marker;
    }

    private GameObject EnsureSelectionMarker(GameObject marker, string markerName, Color color)
    {
        if (marker != null && marker.transform.Find("Head") != null)
        {
            return marker;
        }

        if (marker != null)
        {
            DestroyMarker(marker);
        }

        return CreateSelectionMarker(markerName, color);
    }

    private static GameObject CreateMarkerPrimitive(
        Transform parent,
        string primitiveName,
        PrimitiveType type)
    {
        GameObject part = GameObject.CreatePrimitive(type);
        part.name = primitiveName;
        part.transform.SetParent(parent, false);

        Collider collider = part.GetComponent<Collider>();
        if (collider != null)
        {
            collider.enabled = false;
            if (Application.isPlaying)
            {
                Destroy(collider);
            }
            else
            {
                DestroyImmediate(collider);
            }
        }

        return part;
    }

    private void PositionSelectionMarker(GameObject marker, Vector3 point)
    {
        if (marker == null)
        {
            return;
        }

        marker.transform.position = GetSelectionMarkerGroundPosition(point);
        marker.transform.rotation = Quaternion.identity;
    }

    /// <summary>
    /// Finds the surface directly below the selected route point so the marker
    /// stands on the clicked ground cell instead of floating at flight altitude.
    /// </summary>
    private Vector3 GetSelectionMarkerGroundPosition(Vector3 point)
    {
        Vector3 origin = new Vector3(point.x, point.y + 50f, point.z);
        RaycastHit[] hits = Physics.RaycastAll(
            origin,
            Vector3.down,
            200f,
            ~0,
            QueryTriggerInteraction.Ignore);

        float groundY = float.NegativeInfinity;
        for (int i = 0; i < hits.Length; i++)
        {
            Collider hitCollider = hits[i].collider;
            if (hitCollider == null ||
                hits[i].point.y > point.y + 0.01f)
            {
                continue;
            }

            Transform hitTransform = hitCollider.transform;
            if (hitTransform.IsChildOf(transform) ||
                (drone != null && hitTransform.IsChildOf(drone)))
            {
                continue;
            }

            groundY = Mathf.Max(groundY, hits[i].point.y);
        }

        if (float.IsNegativeInfinity(groundY))
        {
            groundY = point.y - overlayHeight;
        }

        return new Vector3(point.x, groundY, point.z);
    }

    private GameObject FindExistingMarker(string markerName)
    {
        Transform existing = transform.Find(markerName);
        if (existing == null)
        {
            return null;
        }

        Collider collider = existing.GetComponent<Collider>();
        if (collider != null)
        {
            collider.enabled = false;
        }

        return existing.gameObject;
    }

    private static void SetMarkerColor(GameObject marker, Color color)
    {
        if (marker == null)
        {
            return;
        }

        Renderer[] renderers = marker.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            ApplyRendererColor(renderers[i], color);
        }
    }

    private static void ApplyRendererColor(Renderer renderer, Color color)
    {
        if (renderer == null)
        {
            return;
        }

        MaterialPropertyBlock block = new MaterialPropertyBlock();
        renderer.GetPropertyBlock(block);
        block.SetColor("_BaseColor", color);
        block.SetColor("_Color", color);
        renderer.SetPropertyBlock(block);
    }

    private void DisableDuplicateMarkers(string markerName, GameObject keep)
    {
        for (int i = 0; i < transform.childCount; i++)
        {
            Transform child = transform.GetChild(i);
            if (child.name == markerName && child.gameObject != keep)
            {
                child.gameObject.SetActive(false);
            }
        }
    }

    private void ResolveReferences()
    {
        if (gridManager == null) gridManager = FindFirstObjectByType<GridManager>();
        if (pathFollower == null) pathFollower = FindFirstObjectByType<PathFollower>();
        if (drone == null)
        {
            DroneController controller = FindFirstObjectByType<DroneController>();
            if (controller != null) drone = controller.transform;
        }
    }

    private void UpdateVisibility()
    {
        SetActive(gridObject, gridVisible);
        SetActive(obstacleObject, obstaclesVisible);
        SetActive(exploredObject, exploredVisible);
        SetActive(currentCellObject, gridVisible);
        SetActive(startMarker, markersVisible && selectionStartVisible);
        SetActive(destinationMarker, markersVisible && selectionDestinationVisible);
        if (lineRenderer != null) lineRenderer.enabled = routeVisible;
        if (completedLineRenderer != null) completedLineRenderer.enabled = routeVisible;
        SetWaypointMarkersActive(waypointMarkersVisible && markersVisible);
        if (missionRouteRenderer != null)
        {
            missionRouteRenderer.enabled = routeVisible && MissionVisible;
        }
        for (int i = 0; i < missionMarkers.Count; i++)
        {
            if (missionMarkers[i] != null)
            {
                missionMarkers[i].SetActive(MissionVisible && markersVisible);
            }
        }
    }

    private static void SetActive(GameObject target, bool active)
    {
        if (target != null) target.SetActive(active);
    }

    private void OnDrawGizmos()
    {
        if (!drawGizmos || gridManager == null || gridManager.Nodes == null)
        {
            return;
        }

        Vector3 cubeSize = new Vector3(gridManager.CellSize * 0.8f, 0.04f, gridManager.CellSize * 0.8f);
        for (int x = 0; x < gridManager.GridSizeX; x++)
        {
            for (int z = 0; z < gridManager.GridSizeZ; z++)
            {
                GridNode node = gridManager.Nodes[x, z];
                Gizmos.color = node.walkable ? walkableColor : blockedColor;
                Gizmos.DrawCube(node.worldPosition, cubeSize);
            }
        }

        if (result != null && exploredVisible)
        {
            Gizmos.color = visualizedAlgorithm == PathfindingAlgorithm.AStar
                ? aStarExploredColor
                : dijkstraExploredColor;
            for (int i = 0; i < visibleExploredPositions.Count; i++)
            {
                Gizmos.DrawCube(visibleExploredPositions[i], cubeSize);
            }
        }
    }
}
