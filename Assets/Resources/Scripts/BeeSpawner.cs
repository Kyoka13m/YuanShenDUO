using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public class BeeSpawner : MonoBehaviour
{
    public BeeEnemy beePrefab;
    public Player player;
    [Min(0f)] public float initialDelay = 1.5f;
    [Min(0)] public int initialCount = 2;
    [Min(0.1f)] public float spawnInterval = 4f;
    [Min(1)] public int maxAlive = 5;
    [Min(0.5f)] public float minSpawnDistance = 4f;
    [Min(0.5f)] public float maxSpawnDistance = 7f;
    public Vector2 spawnHeightRange = new Vector2(0.4f, 2f);

    private readonly List<BeeEnemy> spawnedBees = new List<BeeEnemy>();
    private Health playerHealth;
    private Collider2D playerCollider;
    private int spawnSequence;

    public int AliveCount
    {
        get
        {
            spawnedBees.RemoveAll(bee => bee == null || !bee.IsAlive);
            return spawnedBees.Count;
        }
    }

    private IEnumerator Start()
    {
        if (player == null)
        {
            player = FindFirstObjectByType<Player>();
        }
        if (beePrefab == null || player == null)
        {
            Debug.LogWarning("BeeSpawner needs a Small Bee prefab and a Player.", this);
            yield break;
        }
        playerHealth = player.GetComponent<Health>();
        playerCollider = player.GetComponent<Collider2D>();

        yield return new WaitForSeconds(initialDelay);
        for (int i = 0; i < initialCount; i++)
        {
            SpawnBee();
        }
        while (playerHealth != null && !playerHealth.IsDead)
        {
            yield return new WaitForSeconds(Mathf.Max(0.1f, spawnInterval));
            SpawnBee();
        }
    }

    public BeeEnemy SpawnBee()
    {
        if (beePrefab == null || player == null || AliveCount >= maxAlive)
        {
            return null;
        }
        if (playerHealth == null)
        {
            playerHealth = player.GetComponent<Health>();
            playerCollider = player.GetComponent<Collider2D>();
        }
        if (playerHealth == null || playerHealth.IsDead)
        {
            return null;
        }

        Vector3 center = playerCollider != null ? playerCollider.bounds.center : player.transform.position;
        // Alternate sides so the opening pair is easy to see and never overlaps the player.
        float side = spawnSequence++ % 2 == 0 ? 1f : -1f;
        float distance = Random.Range(minSpawnDistance, Mathf.Max(minSpawnDistance, maxSpawnDistance));
        float height = Random.Range(spawnHeightRange.x, Mathf.Max(spawnHeightRange.x, spawnHeightRange.y));
        Vector3 position = new Vector3(center.x + side * distance, center.y + height, 0f);
        BeeEnemy bee = Instantiate(beePrefab, position, Quaternion.identity, transform);
        bee.name = "Small Bee";
        bee.SetTarget(player);
        spawnedBees.Add(bee);
        return bee;
    }

    private void OnDrawGizmosSelected()
    {
        Vector3 center = player != null ? player.transform.position : transform.position;
        float width = Mathf.Max(0f, maxSpawnDistance - minSpawnDistance);
        float height = Mathf.Max(0f, spawnHeightRange.y - spawnHeightRange.x);
        float middle = (minSpawnDistance + maxSpawnDistance) * 0.5f;
        center.y += (spawnHeightRange.x + spawnHeightRange.y) * 0.5f;
        if (player != null && player.TryGetComponent<Collider2D>(out var playerBounds))
        {
            center.y += playerBounds.bounds.center.y - player.transform.position.y;
        }
        Gizmos.color = new Color(1f, 0.75f, 0.2f, 0.8f);
        Gizmos.DrawWireCube(center + Vector3.right * middle, new Vector3(width, height, 0f));
        Gizmos.DrawWireCube(center + Vector3.left * middle, new Vector3(width, height, 0f));
    }
}
