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

        var trigger = go.AddComponent<CircleCollider2D>();
        trigger.radius = 0.14f;
        trigger.isTrigger = true;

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
            Land();
        }
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (landed)
        {
            return;
        }
        if (((1 << other.gameObject.layer) & groundLayer.value) != 0)
        {
            Land();
        }
    }

    private void Land()
    {
        if (landed)
        {
            return;
        }
        landed = true;
        RaycastHit2D hit = Physics2D.Raycast((Vector2)transform.position + Vector2.up * 0.1f,
            Vector2.down, 30f, groundLayer);
        if (hit.collider != null)
        {
            HoneyPool.Create(hit.point, poolWidth, poolLifetime);
        }
        Destroy(gameObject);
    }
}