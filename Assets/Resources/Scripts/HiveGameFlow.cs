using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

[DefaultExecutionOrder(-50)]
[DisallowMultipleComponent]
public sealed class HiveGameFlow : MonoBehaviour
{
    private enum Screen { Title, Playing, Paused, Finishing, Results, Loading }

    [SerializeField] private Player player;
    [SerializeField] private BeeSpawner spawner;
    [SerializeField] private HiveFeedback feedback;
    [SerializeField] private GameObject healthHud;
    [SerializeField] private GameObject objectiveHud;
    [SerializeField] private Text objectiveLabel;
    [SerializeField] private Text airActionLabel;
    [SerializeField] private GameObject titleScreen;
    [SerializeField] private GameObject pauseScreen;
    [SerializeField] private GameObject resultScreen;
    [SerializeField] private Button startButton;
    [SerializeField] private Button resumeButton;
    [SerializeField] private Button retryButton;
    [SerializeField] private Text titleAudioLabel;
    [SerializeField] private Text pauseAudioLabel;
    [SerializeField] private Text resultHeading;
    [SerializeField] private Text resultMessage;
    [SerializeField] private Text resultStats;

    private static HiveGameFlow active;
    private static string restartScene;

    // 对局生命周期挂钩（PlayerBehaviorTracker 订阅）。
    public event System.Action RoundStarted;
    public event System.Action<bool> RoundFinished;
    public bool IsPlaying => screen == Screen.Playing;
    private Health playerHealth;
    private Health guardianHealth;
    private Screen screen;
    private bool guardianAwakening;
    private float elapsed;
    private float resultsAt;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetSession()
    {
        active = null;
        restartScene = null;
    }

    private void Awake()
    {
        active = this;
        playerHealth = player.GetComponent<Health>();
        bool replay = restartScene == gameObject.scene.path;
        restartScene = null;
        Show(replay ? Screen.Playing : Screen.Title);
        if (replay) RoundStarted?.Invoke();
    }

    private void OnEnable()
    {
        playerHealth.Died += OnPlayerDied;
        player.AirActionChanged += UpdateAirAction;
        spawner.BeeKillCountChanged += OnBeeKillCountChanged;
        spawner.GuardianAwakening += OnGuardianAwakening;
        spawner.GuardianSpawned += OnGuardianSpawned;
    }

    private void Start()
    {
        OnBeeKillCountChanged(spawner.BeeKillCount);
        UpdateAirAction(player.AirActionAvailable);
        UpdateAudioLabels();
        feedback.PlayMusic(false);
        Focus(screen == Screen.Title ? startButton : null);
    }

    private void OnDisable()
    {
        playerHealth.Died -= OnPlayerDied;
        player.AirActionChanged -= UpdateAirAction;
        spawner.BeeKillCountChanged -= OnBeeKillCountChanged;
        spawner.GuardianAwakening -= OnGuardianAwakening;
        spawner.GuardianSpawned -= OnGuardianSpawned;
        if (guardianHealth != null)
        {
            guardianHealth.Died -= OnGuardianDied;
        }
    }

    private void OnDestroy()
    {
        if (active == this)
        {
            Time.timeScale = 1f;
            active = null;
        }
    }

    private void Update()
    {
        if (screen == Screen.Playing)
        {
            elapsed += Time.deltaTime;
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                Pause();
            }
        }
        else if (screen == Screen.Paused && Input.GetKeyDown(KeyCode.Escape))
        {
            Resume();
        }
        else if (screen == Screen.Finishing && Time.unscaledTime >= resultsAt)
        {
            foreach (BossAnnouncement banner in FindObjectsByType<BossAnnouncement>(FindObjectsSortMode.None))
            {
                Destroy(banner.gameObject);
            }
            Show(Screen.Results);
            Focus(retryButton);
        }
    }

    public void Begin()
    {
        if (screen != Screen.Title) return;
        HiveFeedback.Play(HiveFeedback.Sound.Menu);
        Show(Screen.Playing);
        Focus(null);
        RoundStarted?.Invoke();
    }

    public void Resume()
    {
        if (screen != Screen.Paused) return;
        HiveFeedback.Play(HiveFeedback.Sound.Menu);
        feedback.DuckMusic(false);
        Show(Screen.Playing);
        Focus(null);
    }

    public void Retry()
    {
        Reload(true);
    }

    public void ReturnToTitle()
    {
        Reload(false);
    }

    public void ToggleAudio()
    {
        feedback.ToggleMute();
        UpdateAudioLabels();
        HiveFeedback.Play(HiveFeedback.Sound.Menu);
    }

    private void Pause()
    {
        HiveFeedback.Play(HiveFeedback.Sound.Menu);
        feedback.DuckMusic(true);
        Show(Screen.Paused);
        Focus(resumeButton);
    }

    private void Reload(bool replay)
    {
        if (screen != Screen.Paused && screen != Screen.Results) return;
        restartScene = replay ? gameObject.scene.path : null;
        screen = Screen.Loading;
        SceneManager.LoadSceneAsync(gameObject.scene.buildIndex, LoadSceneMode.Single);
    }

    private void Show(Screen next)
    {
        screen = next;
        bool playing = next == Screen.Playing;
        Time.timeScale = playing || next == Screen.Finishing ? 1f : 0f;
        player.SetControlsEnabled(playing);
        healthHud.SetActive(next != Screen.Title);
        objectiveHud.SetActive(playing);
        if (airActionLabel != null) airActionLabel.gameObject.SetActive(playing);
        titleScreen.SetActive(next == Screen.Title);
        pauseScreen.SetActive(next == Screen.Paused);
        resultScreen.SetActive(next == Screen.Results);
    }

    private static void Focus(Button button)
    {
        if (EventSystem.current != null)
        {
            EventSystem.current.SetSelectedGameObject(button != null ? button.gameObject : null);
        }
    }

    private void UpdateAudioLabels()
    {
        string label = feedback.Muted ? "声音  关" : "声音  开";
        titleAudioLabel.text = label;
        pauseAudioLabel.text = label;
    }

    private void UpdateAirAction(bool available)
    {
        if (airActionLabel == null) return;
        airActionLabel.text = available ? "◆ 空中可用" : "◇ 落地恢复";
        airActionLabel.color = available ? new Color32(243, 207, 143, 255) : new Color32(186, 162, 151, 255);
    }

    private void OnBeeKillCountChanged(int kills)
    {
        if (!guardianAwakening)
        {
            objectiveLabel.text = $"击败蜜蜂  {Mathf.Min(kills, spawner.killsToAwaken)} / {spawner.killsToAwaken}";
        }
    }

    private void OnGuardianAwakening()
    {
        guardianAwakening = true;
        objectiveLabel.text = "守护者即将现身";
        HiveFeedback.Play(HiveFeedback.Sound.Awaken);
    }

    private void OnGuardianSpawned(SwarmGuardian guardian)
    {
        guardianHealth = guardian.Health;
        guardianHealth.Died += OnGuardianDied;
        objectiveLabel.text = "击败蜂群守护者";
        feedback.PlayMusic(true);
    }

    private void OnPlayerDied()
    {
        Finish(false);
    }

    private void OnGuardianDied()
    {
        Finish(true);
    }

    private void Finish(bool victory)
    {
        if (screen != Screen.Playing) return;
        RoundFinished?.Invoke(victory);
        Show(Screen.Finishing);
        resultsAt = Time.unscaledTime + (victory ? 0.95f : 0.8f);
        feedback.StopMusic();
        HiveFeedback.Play(victory ? HiveFeedback.Sound.Victory : HiveFeedback.Sound.Defeat);
        if (victory)
        {
            foreach (BeeEnemy bee in FindObjectsByType<BeeEnemy>(FindObjectsSortMode.None))
            {
                bee.SetTarget(null);
            }
        }
        resultHeading.text = victory ? "试炼完成" : "试炼失败";
        resultHeading.color = victory ? new Color32(255, 235, 189, 255) : new Color32(255, 171, 146, 255);
        resultMessage.text = victory ? "你击败了蜂群守护者。" : "你的生命已耗尽。";
        int seconds = Mathf.FloorToInt(elapsed);
        int kills = Mathf.Min(spawner.BeeKillCount, spawner.killsToAwaken);
        resultStats.text = $"用时  {seconds / 60:00}:{seconds % 60:00}     蜜蜂  {kills} / {spawner.killsToAwaken}";
    }
}
