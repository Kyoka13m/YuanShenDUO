using System.Collections.Generic;
using UnityEngine;

// Sticky honey area left by a honey blob. Players inside are slowed and
// cannot jump until they walk out (or the pool dries up).
[RequireComponent(typeof(BoxCollider2D))]
[DisallowMultipleComponent]
public class HoneyPool : MonoBehaviour
{
    private SpriteRenderer visual;
    private float lifetime;
    private float bornAt;
    private readonly HashSet<Player> inside = new HashSet<Player>();

    public static HoneyPool Create(Vector2 groundPoint, float width, float lifetime)
    {
        var go = new GameObject("HoneyPool");
        go.transform.position = groundPoint + Vector2.up * 0.02f;

        var trigger = go.AddComponent<BoxCollider2D>();
        trigger.isTrigger = true;
        trigger.size = new Vector2(width, 0.6f);
        trigger.offset = new Vector2(0f, 0.3f);

        var visualGo = new GameObject("Visual");
        visualGo.transform.SetParent(go.transform, false);
        var renderer = visualGo.AddComponent<SpriteRenderer>();
        renderer.sprite = Resources.Load<Sprite>("Sprites/Mob/SwarmGuardian/Honey/HoneyPuddle");
        renderer.sortingOrder = 1;
        float spriteWidth = renderer.sprite != null ? renderer.sprite.bounds.size.x : 0.48f;
        visualGo.transform.localScale = new Vector3(width / spriteWidth, 3f, 1f);

        var pool = go.AddComponent<HoneyPool>();
        pool.visual = renderer;
        pool.lifetime = lifetime;
        pool.bornAt = Time.time;
        return pool;
    }

    private void Update()
    {
        float age = Time.time - bornAt;
        if (age >= lifetime)
        {
            Destroy(gameObject);
            return;
        }
        if (visual != null)
        {
            Color color = visual.color;
            color.a = Mathf.Clamp01((lifetime - age) / 1.2f);
            visual.color = color;
        }
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        Player player = other.GetComponentInParent<Player>();
        if (player != null && inside.Add(player))
        {
            player.EnterHoney();
        }
    }

    private void OnTriggerExit2D(Collider2D other)
    {
        Player player = other.GetComponentInParent<Player>();
        if (player != null && inside.Remove(player))
        {
            player.ExitHoney();
        }
    }

    private void OnDestroy()
    {
        foreach (Player player in inside)
        {
            if (player != null)
            {
                player.ExitHoney();
            }
        }
        inside.Clear();
    }
}