using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class GridNode
{
    public readonly int gridX;
    public readonly int gridZ;
    public readonly Vector3 worldPosition;
    public bool walkable;
    public bool occupied;
    public int movementCost;

    [NonSerialized] public float gCost;
    [NonSerialized] public float hCost;
    [NonSerialized] public GridNode parent;

    public float fCost => gCost + hCost;

    public GridNode(bool isWalkable, Vector3 position, int x, int z, int cost, bool isOccupied = false)
    {
        worldPosition = position;
        gridX = x;
        gridZ = z;
        movementCost = cost;
        occupied = isOccupied;
        walkable = isWalkable && !occupied;
        gCost = float.PositiveInfinity;
    }

    public void SetOccupancy(bool isOccupied)
    {
        occupied = isOccupied;
        walkable = !occupied;
    }
}
