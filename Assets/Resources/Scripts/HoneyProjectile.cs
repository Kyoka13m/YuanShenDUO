using UnityEngine;

// Honey blob lobbed by the Swarm Guardian. On touching the ground it
// spawns a HoneyPool that slows the player and blocks jumping.
[RequireComponent(typeof(Rigidbody2D), typeof(CircleCollider2D), typeof(SpriteRenderer))]
[DisallowMultipleComponent]
public class HoneyProjectile : MonoBehaviour
{
    private LayerMask groundLayer;
    private float poolWidth;
    private float poolLifetime;
    private float expireTime;
    private bool landed;

    public static HoneyProjectile Create(Vector2 position, Vector2 velocity, LayerMask groundLayer,
        float poolWidth, float poolLifetime)
    {
        var go = new GameObject("HoneyProjectile");
        go.transform.position = position;

        var renderer = go.AddComponent<SpriteRenderer>();
        renderer.sprite = Resources.Load<Sprite>("Sprites/Mob/SwarmGuardian/Honey/HoneyBlob");
        renderer.sortingOrder = 4;

        var collider = go.AddComponent<CircleCollider2D>();
        collider.radius = 0.14f;
        collider.excludeLayers = ~groundLayer.value;
        collider.callbackLayers = groundLayer;

        var body = go.AddComponent<Rigidbody2D>();
        body.gravityScale = 1.2f;
        body.linearVelocity = velocity;
        body.angularVelocity = 270f;
        body.collisionDetectionMode = CollisionDetectionMode2D.Continuous;

        var projectile = go.AddComponent<HoneyProjectile>();
        projectile.groundLayer = groundLayer;
        projectile.poolWidth = poolWidth;
        projectile.poolLifetime = poolLifetime;
        projectile.expireTime = Time.time + 4f;
        return projectile;
    }

    private void Update()
    {
        if (landed)
        {
            return;
        }
        if (Time.time >= expireTime || transform.position.y < -25f)
        {
            RaycastHit2D hit = Physics2D.Raycast((Vector2)transform.position + Vector2.up * 0.1f,
                Vector2.down, 30f, groundLayer);
            Land(hit.collider, hit.point);
        }
    }

    private void OnCollisionEnter2D(Collision2D collision)
    {
        ContactPoint2D contact = collision.GetContact(0);
        if (contact.normal.y > 0.5f)
        {
            Land(collision.collider, contact.point);
        }
    }

    private void Land(Collider2D surface, Vector2 point)
    {
        if (landed)
        {
            return;
        }
        landed = true;
        if (surface != null)
        {
            Bounds bounds = surface.bounds;
            float width = Mathf.Min(poolWidth, bounds.size.x);
            point.x = Mathf.Clamp(point.x, bounds.min.x + width * 0.5f, bounds.max.x - width * 0.5f);
            HoneyPool.Create(point, width, poolLifetime);
            HiveFeedback.Play(HiveFeedback.Sound.Honey);
        }
        Destroy(gameObject);
    }
}
