using UnityEngine;

[DisallowMultipleComponent]
public sealed class HiveFeedback : MonoBehaviour
{
    public enum Sound { Menu, Swing, Jump, PlayerHit, EnemyHit, Honey, Awaken, Victory, Defeat, Dash, Supply }

    [SerializeField] private AudioSource music;
    [SerializeField] private AudioSource effects;
    [SerializeField] private AudioClip hiveMusic;
    [SerializeField] private AudioClip guardianMusic;
    [SerializeField] private AudioClip menu;
    [SerializeField] private AudioClip swing;
    [SerializeField] private AudioClip jump;
    [SerializeField] private AudioClip dash;
    [SerializeField] private AudioClip supply;
    [SerializeField] private AudioClip playerHit;
    [SerializeField] private AudioClip enemyHit;
    [SerializeField] private AudioClip honey;
    [SerializeField] private AudioClip awaken;
    [SerializeField] private AudioClip victory;
    [SerializeField] private AudioClip defeat;
    [SerializeField] private Sprite sparkSprite;
    [SerializeField] private Material sparkMaterial;

    private const string MutePreference = "Hive.AudioMuted";
    private static HiveFeedback active;

    private struct Spark
    {
        public SpriteRenderer renderer;
        public Vector2 velocity;
        public float timeLeft;
        public float duration;
    }

    private readonly Spark[] sparks = new Spark[32];
    private const float EchoLifetime = 0.16f;
    private readonly SpriteRenderer[] echoes = new SpriteRenderer[4];
    private readonly float[] echoEnds = new float[4];
    private int nextEcho;
    private readonly System.Random random = new System.Random();
    private int nextSpark;
    private int visibleSparks;
    private float musicVolume;

    public bool Muted { get; private set; }

    private void Awake()
    {
        active = this;
        musicVolume = music.volume;
        ApplyMute(PlayerPrefs.GetInt(MutePreference, 0) != 0);
        for (int i = 0; i < sparks.Length; i++)
        {
            var sprite = CreateRenderer("Hit Spark");
            sprite.sprite = sparkSprite;
            sprite.sortingOrder = 9;
            sparks[i].renderer = sprite;
        }
        for (int i = 0; i < echoes.Length; i++) echoes[i] = CreateRenderer("Motion Echo");
    }

    private SpriteRenderer CreateRenderer(string label)
    {
        var go = new GameObject(label);
        go.transform.SetParent(transform, false);
        var sprite = go.AddComponent<SpriteRenderer>();
        sprite.sharedMaterial = sparkMaterial;
        sprite.enabled = false;
        return sprite;
    }

    private void OnDestroy()
    {
        if (active == this) active = null;
    }

    public void PlayMusic(bool guardian)
    {
        AudioClip clip = guardian ? guardianMusic : hiveMusic;
        if (music.isPlaying && music.clip == clip) return;
        music.clip = clip;
        music.Play();
    }

    public void DuckMusic(bool ducked)
    {
        music.volume = musicVolume * (ducked ? 0.45f : 1f);
    }

    public void StopMusic()
    {
        music.Stop();
    }

    public void ToggleMute()
    {
        ApplyMute(!Muted);
        PlayerPrefs.SetInt(MutePreference, Muted ? 1 : 0);
        PlayerPrefs.Save();
    }

    private void ApplyMute(bool muted)
    {
        Muted = muted;
        music.mute = muted;
        effects.mute = muted;
    }

    public static void Play(Sound sound)
    {
        if (active == null || active.Muted) return;
        AudioClip clip = sound switch
        {
            Sound.Menu => active.menu,
            Sound.Swing => active.swing,
            Sound.Jump => active.jump,
            Sound.Dash => active.dash,
            Sound.Supply => active.supply,
            Sound.PlayerHit => active.playerHit,
            Sound.EnemyHit => active.enemyHit,
            Sound.Honey => active.honey,
            Sound.Awaken => active.awaken,
            Sound.Victory => active.victory,
            Sound.Defeat => active.defeat,
            _ => null
        };
        if (clip != null) active.effects.PlayOneShot(clip);
    }

    public static void Hit(Vector2 position, bool player, bool finishing = false)
    {
        if (active == null) return;
        Play(player ? Sound.PlayerHit : Sound.EnemyHit);
        active.EmitSparks(position, player, finishing ? 9 : 5);
    }

    public static void CollectSupply(Vector2 position)
    {
        if (active == null) return;
        Play(Sound.Supply);
        active.EmitSparks(position, false, 8);
    }

    public static void Echo(SpriteRenderer source)
    {
        if (active == null || source == null || source.sprite == null) return;
        int index = active.nextEcho;
        active.nextEcho = (index + 1) % active.echoes.Length;
        SpriteRenderer echo = active.echoes[index];
        echo.sprite = source.sprite;
        echo.flipX = source.flipX;
        echo.flipY = source.flipY;
        echo.sortingLayerID = source.sortingLayerID;
        echo.sortingOrder = source.sortingOrder - 1;
        echo.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
        echo.transform.localScale = source.transform.lossyScale;
        echo.color = new Color32(255, 205, 132, 118);
        echo.enabled = true;
        active.echoEnds[index] = Time.time + EchoLifetime;
    }

    private void EmitSparks(Vector2 position, bool player, int count)
    {
        for (int i = 0; i < count; i++)
        {
            ref Spark spark = ref sparks[nextSpark];
            nextSpark = (nextSpark + 1) % sparks.Length;
            if (spark.timeLeft <= 0f) visibleSparks++;
            var sprite = spark.renderer;
            sprite.transform.position = position;
            sprite.transform.localScale = Vector3.one * (0.065f + 0.06f * (float)random.NextDouble());
            sprite.transform.localRotation = Quaternion.Euler(0f, 0f, i % 2 == 0 ? 0f : 45f);
            sprite.color = i % 3 == 0 ? new Color32(255, 235, 174, 255) :
                player ? new Color32(251, 115, 107, 255) : new Color32(255, 168, 53, 255);
            sprite.enabled = true;
            float angle = (float)random.NextDouble() * Mathf.PI * 2f;
            float speed = 1.9f + 2.9f * (float)random.NextDouble();
            spark.velocity = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * speed + Vector2.up * 0.7f;
            spark.duration = 0.17f + 0.13f * (float)random.NextDouble();
            spark.timeLeft = spark.duration;
        }
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        for (int i = 0; i < echoes.Length; i++)
        {
            SpriteRenderer echo = echoes[i];
            if (!echo.enabled) continue;
            float remaining = Mathf.Clamp01((echoEnds[i] - Time.time) / EchoLifetime);
            Color tint = echo.color;
            tint.a = (118f / 255f) * remaining;
            echo.color = tint;
            echo.enabled = remaining > 0f;
        }
        if (visibleSparks == 0) return;
        for (int i = 0; i < sparks.Length; i++)
        {
            ref Spark spark = ref sparks[i];
            if (spark.timeLeft <= 0f) continue;
            spark.timeLeft -= dt;
            if (spark.timeLeft <= 0f)
            {
                spark.renderer.enabled = false;
                visibleSparks--;
                continue;
            }

            spark.velocity.y -= 9f * dt;
            spark.renderer.transform.position += (Vector3)(spark.velocity * dt);
            Color color = spark.renderer.color;
            color.a = spark.timeLeft / spark.duration;
            spark.renderer.color = color;
        }
    }
}
