using System;
using UnityEngine;

public class CollisionManager : MonoBehaviour
{
    public event Action<CollisionManager> CollisionDetected;

    private bool collisionLatched;
    private int collisionCount;
    private float lastCollisionTime = -10f;

    public int CollisionCount => collisionCount;
    public bool HasCollision => collisionLatched;
    public string LastCollisionMessage { get; private set; } = string.Empty;

    private void OnCollisionEnter(Collision collision)
    {
        if (!IsNavigationObstacle(collision.collider))
        {
            return;
        }

        RegisterCollision(collision.collider.name);
    }

    private void OnTriggerEnter(Collider other)
    {
        if (!IsNavigationObstacle(other))
        {
            return;
        }

        RegisterCollision(other.name);
    }

    public void ResetCollisionState()
    {
        collisionLatched = false;
        LastCollisionMessage = string.Empty;
    }

    private void RegisterCollision(string obstacleName)
    {
        if (collisionLatched || Time.time - lastCollisionTime < 0.5f)
        {
            return;
        }

        collisionLatched = true;
        lastCollisionTime = Time.time;
        collisionCount++;
        LastCollisionMessage = "COLLISION DETECTED: " + obstacleName;
        CollisionDetected?.Invoke(this);
    }

    private static bool IsNavigationObstacle(Collider collider)
    {
        if (collider == null)
        {
            return false;
        }

        Transform current = collider.transform;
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
}