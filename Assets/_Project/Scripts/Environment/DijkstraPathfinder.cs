using UnityEngine;

public class DijkstraPathfinder : MonoBehaviour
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
        return GridPathSearch.Search(gridManager, startWorld, targetWorld, false);
    }
}