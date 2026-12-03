using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

public sealed class PathfindingResult
{
    public readonly List<Vector3> waypoints;
    public readonly List<Vector3> exploredPositions;
    public readonly bool success;
    public readonly int exploredNodeCount;
    public readonly int generatedNodeCount;
    public readonly float executionMilliseconds;
    public readonly float pathLength;

    public PathfindingResult(
        List<Vector3> points,
        List<Vector3> explored,
        bool routeFound,
        int exploredCount,
        int generatedCount,
        float milliseconds,
        float length)
    {
        waypoints = points ?? new List<Vector3>();
        exploredPositions = explored ?? new List<Vector3>();
        success = routeFound;
        exploredNodeCount = exploredCount;
        generatedNodeCount = generatedCount;
        executionMilliseconds = milliseconds;
        pathLength = length;
    }

    public PathfindingResult(
        List<Vector3> points,
        List<Vector3> explored,
        bool routeFound,
        int exploredCount,
        float milliseconds,
        float length)
        : this(points, explored, routeFound, exploredCount, 0, milliseconds, length)
    {
    }
}

public static class GridPathSearch
{
    public static PathfindingResult Search(
        GridManager grid,
        Vector3 startWorld,
        Vector3 targetWorld,
        bool useHeuristic)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();

        if (grid == null || grid.Nodes == null)
        {
            stopwatch.Stop();
            return new PathfindingResult(
                new List<Vector3>(),
                new List<Vector3>(),
                false,
                0,
                0,
                (float)stopwatch.Elapsed.TotalMilliseconds,
                0f);
        }

        GridNode startNode = grid.GetNodeFromWorldPosition(startWorld);
        GridNode targetNode = grid.GetNodeFromWorldPosition(targetWorld);

        if (startNode == null || targetNode == null || !startNode.walkable || !targetNode.walkable)
        {
            stopwatch.Stop();
            return new PathfindingResult(
                new List<Vector3>(),
                new List<Vector3>(),
                false,
                0,
                0,
                (float)stopwatch.Elapsed.TotalMilliseconds,
                0f);
        }

        List<GridNode> openSet = new List<GridNode>();
        HashSet<GridNode> openMembership = new HashSet<GridNode>();
        HashSet<GridNode> closedSet = new HashSet<GridNode>();
        List<Vector3> exploredOrder = new List<Vector3>();

        ResetSearchState(grid);
        startNode.gCost = 0;
        startNode.hCost = useHeuristic ? GetOctileDistance(startNode, targetNode) : 0f;
        openSet.Add(startNode);
        openMembership.Add(startNode);
        int generatedNodeCount = 1;

        while (openSet.Count > 0)
        {
            GridNode currentNode = GetLowestCostNode(openSet);
            openSet.Remove(currentNode);
            openMembership.Remove(currentNode);
            closedSet.Add(currentNode);
            exploredOrder.Add(currentNode.worldPosition);

            if (currentNode == targetNode)
            {
                List<Vector3> path = RetracePath(startNode, targetNode);
                stopwatch.Stop();

                return new PathfindingResult(
                    path,
                    exploredOrder,
                    true,
                    closedSet.Count,
                    generatedNodeCount,
                    (float)stopwatch.Elapsed.TotalMilliseconds,
                    CalculatePathLength(path));
            }

            List<GridNode> neighbours = grid.GetNeighbours(currentNode);
            for (int i = 0; i < neighbours.Count; i++)
            {
                GridNode neighbour = neighbours[i];
                if (closedSet.Contains(neighbour))
                {
                    continue;
                }

                float movementCost = grid.GetMovementCostUnits(currentNode, neighbour);
                float tentativeGCost = currentNode.gCost + movementCost;

                if (tentativeGCost < neighbour.gCost)
                {
                    neighbour.gCost = tentativeGCost;
                    neighbour.hCost = useHeuristic
                        ? GetOctileDistance(neighbour, targetNode)
                        : 0f;
                    neighbour.parent = currentNode;

                    if (!openMembership.Contains(neighbour))
                    {
                        openSet.Add(neighbour);
                        openMembership.Add(neighbour);
                        generatedNodeCount++;
                    }
                }
            }
        }

        stopwatch.Stop();

        return new PathfindingResult(
            new List<Vector3>(),
            exploredOrder,
            false,
            closedSet.Count,
            generatedNodeCount,
            (float)stopwatch.Elapsed.TotalMilliseconds,
            0f);
    }

    private static void ResetSearchState(GridManager grid)
    {
        GridNode[,] nodes = grid.Nodes;
        for (int x = 0; x < grid.GridSizeX; x++)
        {
            for (int z = 0; z < grid.GridSizeZ; z++)
            {
                nodes[x, z].gCost = int.MaxValue;
                nodes[x, z].hCost = 0;
                nodes[x, z].parent = null;
            }
        }
    }

    private static GridNode GetLowestCostNode(List<GridNode> nodes)
    {
        GridNode best = nodes[0];
        for (int i = 1; i < nodes.Count; i++)
        {
            GridNode candidate = nodes[i];
            if (candidate.fCost < best.fCost ||
                (candidate.fCost == best.fCost && candidate.hCost < best.hCost))
            {
                best = candidate;
            }
        }

        return best;
    }

    private static List<Vector3> RetracePath(GridNode startNode, GridNode targetNode)
    {
        List<Vector3> path = new List<Vector3>();
        GridNode current = targetNode;

        while (current != null)
        {
            path.Add(current.worldPosition);
            if (current == startNode)
            {
                break;
            }

            current = current.parent;
        }

        path.Reverse();
        return path;
    }

    private static float GetOctileDistance(GridNode from, GridNode to)
    {
        int distanceX = Mathf.Abs(from.gridX - to.gridX);
        int distanceZ = Mathf.Abs(from.gridZ - to.gridZ);
        int diagonal = Mathf.Min(distanceX, distanceZ);
        int straight = Mathf.Max(distanceX, distanceZ) - diagonal;
        return diagonal * Mathf.Sqrt(2f) + straight;
    }

    private static float CalculatePathLength(List<Vector3> path)
    {
        float length = 0f;
        for (int i = 1; i < path.Count; i++)
        {
            length += Vector3.Distance(path[i - 1], path[i]);
        }

        return length;
    }
}

public class AStarPathfinder : MonoBehaviour
{
    [SerializeField] private GridManager gridManager;

    public GridManager GridManager => gridManager;

    private void Awake()
    {
        if (gridManager == null)
        {
            gridManager = FindFirstObjectByType<GridManager>();
        }
    }

    public PathfindingResult FindPath(Vector3 startWorld, Vector3 targetWorld)
    {
        return GridPathSearch.Search(gridManager, startWorld, targetWorld, true);
    }
}
