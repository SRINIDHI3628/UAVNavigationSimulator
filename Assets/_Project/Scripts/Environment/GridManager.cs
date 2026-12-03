using System.Collections.Generic;
using UnityEngine;

public class GridManager : MonoBehaviour
{
    [Header("Grid Dimensions")]
    [SerializeField, Min(1)] private int gridWidth = 50;
    [SerializeField, Min(1)] private int gridDepth = 50;
    [SerializeField] private Vector2 gridWorldSize = new Vector2(100f, 100f);
    [SerializeField, Min(0.1f)] private float cellSize = 2f;
    [SerializeField, Min(0.1f)] private float flightAltitude = 5f;
    [SerializeField] private bool allowDiagonalMovement = true;

    [Header("Obstacle Detection")]
    [SerializeField] private LayerMask obstacleMask = ~0;
    [SerializeField, Min(0.1f)] private float obstacleCheckHeight = 2.5f;
    [SerializeField, Min(0f)] private float droneClearanceMargin = 0.35f;
    [SerializeField] private Transform drone;
    [SerializeField] private Transform destination;
    [SerializeField] private bool refreshObstaclesOnRegenerate = true;

    [Header("Visualization")]
    [SerializeField] private bool drawGrid = true;
    [SerializeField] private Color walkableGridColor = new Color(0.2f, 1f, 0.2f, 0.12f);
    [SerializeField] private Color blockedGridColor = new Color(1f, 0.1f, 0.1f, 0.38f);
    [SerializeField] private Color currentCellColor = new Color(0.1f, 0.35f, 1f, 0.65f);
    [SerializeField] private Color destinationCellColor = new Color(1f, 0.85f, 0.05f, 0.7f);
    [SerializeField] private Color gridBoundaryColor = new Color(1f, 0.85f, 0.05f, 0.9f);

    private GridNode[,] nodes;
    private int gridSizeX;
    private int gridSizeZ;
    private Vector3 worldBottomLeft;
    [System.NonSerialized] private float lastVisualizationMilliseconds;
    [System.NonSerialized] private int lastVisualizationPrimitiveCount;

    public float CellSize => cellSize;
    public float FlightAltitude => flightAltitude;
    public int GridSizeX => gridSizeX;
    public int GridSizeZ => gridSizeZ;
    public int GridWidth => gridSizeX;
    public int GridDepth => gridSizeZ;
    public bool AllowDiagonalMovement => allowDiagonalMovement;
    public Vector2 GridWorldSize => gridWorldSize;
    public GridNode[,] Nodes => nodes;
    public float LastVisualizationMilliseconds => lastVisualizationMilliseconds;
    public int LastVisualizationPrimitiveCount => lastVisualizationPrimitiveCount;

    private void Awake()
    {
        ResolveDrone();
        RegenerateGrid();
    }

    public void RegenerateGrid()
    {
        ResolveDrone();
        Physics.SyncTransforms();

        gridWidth = Mathf.Max(1, gridWidth);
        gridDepth = Mathf.Max(1, gridDepth);
        cellSize = Mathf.Max(0.1f, cellSize);
        gridSizeX = gridWidth;
        gridSizeZ = gridDepth;
        gridWorldSize = new Vector2(gridSizeX * cellSize, gridSizeZ * cellSize);
        worldBottomLeft = transform.position
                         - Vector3.right * gridWorldSize.x * 0.5f
                         - Vector3.forward * gridWorldSize.y * 0.5f;

        nodes = new GridNode[gridSizeX, gridSizeZ];

        for (int x = 0; x < gridSizeX; x++)
        {
            for (int z = 0; z < gridSizeZ; z++)
            {
                Vector3 worldPoint = worldBottomLeft
                                   + Vector3.right * (x * cellSize + cellSize * 0.5f)
                                   + Vector3.forward * (z * cellSize + cellSize * 0.5f)
                                   + Vector3.up * flightAltitude;

                bool occupied = refreshObstaclesOnRegenerate && HasBlockingObstacle(worldPoint);
                nodes[x, z] = new GridNode(!occupied, worldPoint, x, z, 10, occupied);
            }
        }
    }

    public void RefreshObstacleStates()
    {
        if (nodes == null)
        {
            RegenerateGrid();
            return;
        }

        Physics.SyncTransforms();
        for (int x = 0; x < gridSizeX; x++)
        {
            for (int z = 0; z < gridSizeZ; z++)
            {
                nodes[x, z].SetOccupancy(HasBlockingObstacle(nodes[x, z].worldPosition));
            }
        }
    }

    public bool IsInsideGrid(int x, int z)
    {
        return x >= 0 && x < gridSizeX && z >= 0 && z < gridSizeZ;
    }

    public bool TryGetNode(int x, int z, out GridNode node)
    {
        if (!IsInsideGrid(x, z) || nodes == null)
        {
            node = null;
            return false;
        }

        node = nodes[x, z];
        return true;
    }

    public GridNode GetNodeFromWorldPosition(Vector3 worldPosition)
    {
        if (nodes == null || gridWorldSize.x <= 0f || gridWorldSize.y <= 0f)
        {
            return null;
        }

        float percentX = (worldPosition.x - worldBottomLeft.x) / gridWorldSize.x;
        float percentZ = (worldPosition.z - worldBottomLeft.z) / gridWorldSize.y;
        if (percentX < 0f || percentX >= 1f || percentZ < 0f || percentZ >= 1f)
        {
            return null;
        }

        int x = Mathf.Min(gridSizeX - 1, Mathf.FloorToInt(percentX * gridSizeX));
        int z = Mathf.Min(gridSizeZ - 1, Mathf.FloorToInt(percentZ * gridSizeZ));
        return nodes[x, z];
    }

    public GridNode GetNearestNodeFromWorldPosition(Vector3 worldPosition)
    {
        if (nodes == null)
        {
            return null;
        }

        int x = Mathf.Clamp(
            Mathf.FloorToInt((worldPosition.x - worldBottomLeft.x) / cellSize),
            0,
            gridSizeX - 1);
        int z = Mathf.Clamp(
            Mathf.FloorToInt((worldPosition.z - worldBottomLeft.z) / cellSize),
            0,
            gridSizeZ - 1);
        return nodes[x, z];
    }

    public Vector3 GetWorldPositionFromGrid(int x, int z)
    {
        if (!IsInsideGrid(x, z))
        {
            return new Vector3(float.NaN, float.NaN, float.NaN);
        }

        return nodes[x, z].worldPosition;
    }

    public GridNode GetCurrentDroneNode()
    {
        return drone == null ? null : GetNearestNodeFromWorldPosition(drone.position);
    }

    public GridNode GetDestinationNode()
    {
        return destination == null ? null : GetNearestNodeFromWorldPosition(destination.position);
    }

    public bool IsWalkable(int x, int z)
    {
        return TryGetNode(x, z, out GridNode node) && node.walkable;
    }

    public List<GridNode> GetNeighbours(GridNode node)
    {
        List<GridNode> neighbours = new List<GridNode>(8);

        for (int offsetX = -1; offsetX <= 1; offsetX++)
        {
            for (int offsetZ = -1; offsetZ <= 1; offsetZ++)
            {
                if (offsetX == 0 && offsetZ == 0)
                {
                    continue;
                }

                bool diagonal = offsetX != 0 && offsetZ != 0;
                if (diagonal && !allowDiagonalMovement)
                {
                    continue;
                }

                int checkX = node.gridX + offsetX;
                int checkZ = node.gridZ + offsetZ;

                if (!IsInsideGrid(checkX, checkZ))
                {
                    continue;
                }

                GridNode neighbour = nodes[checkX, checkZ];
                if (!neighbour.walkable)
                {
                    continue;
                }

                if (diagonal)
                {
                    GridNode horizontal = nodes[node.gridX + offsetX, node.gridZ];
                    GridNode vertical = nodes[node.gridX, node.gridZ + offsetZ];
                    if (!horizontal.walkable || !vertical.walkable)
                    {
                        continue;
                    }
                }

                neighbours.Add(neighbour);
            }
        }

        return neighbours;
    }

    public bool IsDiagonalMove(GridNode from, GridNode to)
    {
        return from.gridX != to.gridX && from.gridZ != to.gridZ;
    }

    public int GetMovementCost(GridNode from, GridNode to)
    {
        int baseCost = IsDiagonalMove(from, to) ? 14 : 10;
        return baseCost * Mathf.Max(1, to.movementCost) / 10;
    }

    public float GetMovementCostUnits(GridNode from, GridNode to)
    {
        float baseCost = IsDiagonalMove(from, to) ? Mathf.Sqrt(2f) : 1f;
        return baseCost * Mathf.Max(1, to.movementCost) / 10f;
    }

    private void ResolveDrone()
    {
        if (drone == null)
        {
            GameObject droneObject = GameObject.Find("Drone");
            if (droneObject != null)
            {
                drone = droneObject.transform;
            }
        }

        if (destination == null)
        {
            GameObject destinationObject = GameObject.Find("DestinationLandingPad");
            if (destinationObject != null)
            {
                destination = destinationObject.transform;
            }
        }
    }

    public void SetGridVisible(bool visible)
    {
        drawGrid = visible;
    }

    public void ToggleGridVisibility()
    {
        drawGrid = !drawGrid;
    }

    private bool HasBlockingObstacle(Vector3 cellCenter)
    {
        Vector3 overlapCenter = cellCenter;
        float verticalHalfExtent = Mathf.Min(
            obstacleCheckHeight,
            Mathf.Max(0.1f, flightAltitude * 0.5f - 0.05f));
        float horizontalExtent = cellSize * 0.45f + droneClearanceMargin;
        Vector3 halfExtents = new Vector3(horizontalExtent, verticalHalfExtent, horizontalExtent);
        Collider[] hits = Physics.OverlapBox(
            overlapCenter,
            halfExtents,
            Quaternion.identity,
            obstacleMask,
            QueryTriggerInteraction.Ignore);

        for (int i = 0; i < hits.Length; i++)
        {
            Collider hit = hits[i];
            if (hit == null)
            {
                continue;
            }

            if (drone != null && (hit.transform == drone || hit.transform.IsChildOf(drone)))
            {
                continue;
            }

            if (IsNavigationObstacle(hit.transform))
            {
                return true;
            }
        }

        return false;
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

    private void OnDrawGizmos()
    {
        if (!drawGrid || nodes == null)
        {
            return;
        }

        System.Diagnostics.Stopwatch visualizationTimer =
            System.Diagnostics.Stopwatch.StartNew();
        int primitiveCount = 0;
        float gridY = transform.position.y + flightAltitude + 0.02f;
        Vector3 topRight = worldBottomLeft
                         + Vector3.right * gridWorldSize.x
                         + Vector3.forward * gridWorldSize.y;

        // Draw the complete grid as lines instead of one cube gizmo per cell.
        // This keeps the 250,000-cell visualization inspectable without creating
        // 250,000 scene objects or overwhelming the Unity Scene View.
        Gizmos.color = walkableGridColor;
        for (int x = 0; x <= gridSizeX; x++)
        {
            float worldX = worldBottomLeft.x + x * cellSize;
            Gizmos.DrawLine(
                new Vector3(worldX, gridY, worldBottomLeft.z),
                new Vector3(worldX, gridY, topRight.z));
            primitiveCount++;
        }

        for (int z = 0; z <= gridSizeZ; z++)
        {
            float worldZ = worldBottomLeft.z + z * cellSize;
            Gizmos.DrawLine(
                new Vector3(worldBottomLeft.x, gridY, worldZ),
                new Vector3(topRight.x, gridY, worldZ));
            primitiveCount++;
        }

        Gizmos.color = gridBoundaryColor;
        Gizmos.DrawLine(
            new Vector3(worldBottomLeft.x, gridY, worldBottomLeft.z),
            new Vector3(topRight.x, gridY, worldBottomLeft.z));
        Gizmos.DrawLine(
            new Vector3(topRight.x, gridY, worldBottomLeft.z),
            new Vector3(topRight.x, gridY, topRight.z));
        Gizmos.DrawLine(
            new Vector3(topRight.x, gridY, topRight.z),
            new Vector3(worldBottomLeft.x, gridY, topRight.z));
        Gizmos.DrawLine(
            new Vector3(worldBottomLeft.x, gridY, topRight.z),
            new Vector3(worldBottomLeft.x, gridY, worldBottomLeft.z));
        primitiveCount += 4;

        Vector3 cubeSize = new Vector3(cellSize * 0.92f, 0.05f, cellSize * 0.92f);
        GridNode currentNode = GetCurrentDroneNode();
        GridNode destinationNode = GetDestinationNode();
        for (int x = 0; x < gridSizeX; x++)
        {
            for (int z = 0; z < gridSizeZ; z++)
            {
                GridNode node = nodes[x, z];
                if (node == currentNode)
                {
                    Gizmos.color = currentCellColor;
                }
                else if (node == destinationNode)
                {
                    Gizmos.color = destinationCellColor;
                }
                else if (node.walkable)
                {
                    continue;
                }
                else
                {
                    Gizmos.color = blockedGridColor;
                }

                Gizmos.DrawCube(node.worldPosition, cubeSize);
                primitiveCount++;
            }
        }

        visualizationTimer.Stop();
        lastVisualizationMilliseconds = (float)visualizationTimer.Elapsed.TotalMilliseconds;
        lastVisualizationPrimitiveCount = primitiveCount;
    }
}
