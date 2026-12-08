using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

[DefaultExecutionOrder(-50)]
[DisallowMultipleComponent]
public sealed class HiveGameFlow : MonoBehaviour
{
    private enum Screen { Title, Playing, Paused, Finishing, Results, Profile, Loading }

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
    [SerializeField] private HiveProgressView progressView;
    [SerializeField] private HiveTrialView trialView;
    [SerializeField] private WaxSupply waxSupply;

    private static HiveGameFlow active;
    private static string restartScene;

    // 对局生命周期挂钩（PlayerBehaviorTracker 订阅）。
    public event System.Action RoundStarted;
    public event System.Action<bool> RoundFinished;
    public event System.Action RoundAbandoned;
    public bool IsPlaying => screen == Screen.Playing;
    private Health playerHealth;
    private SwarmGuardian guardian;
    private Screen screen;
    private Screen profileOrigin;
    private HiveProfileView profileView;
    private bool guardianAwakening;
    private float elapsed;
    private float resultsAt;
    private HiveRoundResult roundResult;
    private int beesClearedAt = -1;
    private int guardianStartedAt = -1;
    private bool damagedDuringGuardian;
    private bool summonInterrupted;

    private int ElapsedCentiseconds => Mathf.FloorToInt(elapsed * 100f);
    private int? GuardianCentiseconds => guardianStartedAt >= 0 ? ElapsedCentiseconds - guardianStartedAt : (int?)null;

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
        profileView = new HiveProfileView(titleScreen, resultScreen, resultHeading.font, OpenProfile, CloseProfile);
        progressView.Refresh(HiveProgressStore.Current);
        trialView.RefreshCollection(HiveProgressStore.Current.Records.badges);
        bool replay = restartScene == gameObject.scene.path;
        restartScene = null;
        Show(replay ? Screen.Playing : Screen.Title);
        if (replay) RoundStarted?.Invoke();
    }

    private void OnEnable()
    {
        playerHealth.Died += OnPlayerDied;
        playerHealth.Damaged += OnPlayerDamaged;
        player.AirActionChanged += UpdateAirAction;
        spawner.BeeKillCountChanged += OnBeeKillCountChanged;
        spawner.GuardianAwakening += OnGuardianAwakening;
        spawner.GuardianSpawned += OnGuardianSpawned;
        if (guardian != null) ObserveGuardian();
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
        playerHealth.Damaged -= OnPlayerDamaged;
        player.AirActionChanged -= UpdateAirAction;
        spawner.BeeKillCountChanged -= OnBeeKillCountChanged;
        spawner.GuardianAwakening -= OnGuardianAwakening;
        spawner.GuardianSpawned -= OnGuardianSpawned;
        if (guardian != null)
        {
            guardian.Health.Died -= OnGuardianDied;
            guardian.SummonInterrupted -= OnSummonInterrupted;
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
            profileView.SetResult();
            progressView.ShowResult(HiveProgressStore.Current, roundResult.Victory, player.BaseMaxHealth);
            Focus(retryButton);
        }
        else if (screen == Screen.Profile && Input.GetKeyDown(KeyCode.Escape)) CloseProfile();
    }

    private void OpenProfile()
    {
        if (screen != Screen.Title && screen != Screen.Results) return;
        profileOrigin = screen;
        string encounter = guardianStartedAt < 0 ? "本局守护者尚未登场。" :
            $"本局登场对策　{PlayerCombatProfile.Tactic(spawner.OpponentStyle)}" +
            (spawner.OpponentStyle == CombatStyle.Observing ? "　·　观察中" : spawner.ReadFromHistory ? "　·　来自历史交战" : "　·　来自本局蜂群战");
        profileView.Open(profileOrigin == Screen.Results, encounter);
        Show(Screen.Profile);
        Focus(profileView.Back);
    }

    private void CloseProfile()
    {
        if (screen != Screen.Profile) return;
        Show(profileOrigin);
        Focus(profileOrigin == Screen.Title ? profileView.TitleEntry : profileView.ResultEntry);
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
        if (screen == Screen.Paused) RoundAbandoned?.Invoke();
        RetryPendingSave();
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
        healthHud.SetActive(next != Screen.Title && next != Screen.Profile);
        objectiveHud.SetActive(playing);
        if (airActionLabel != null) airActionLabel.gameObject.SetActive(playing && HiveProgressStore.Current.Level >= HiveGrowth.DoubleJumpLevel);
        progressView.SetCombatVisible(playing);
        titleScreen.SetActive(next == Screen.Title);
        pauseScreen.SetActive(next == Screen.Paused);
        resultScreen.SetActive(next == Screen.Results);
        profileView.Page.SetActive(next == Screen.Profile);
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
            if (kills == 3 && screen == Screen.Playing) waxSupply.Offer(playerHealth);
        }
    }

    private void OnGuardianAwakening()
    {
        guardianAwakening = true;
        beesClearedAt = ElapsedCentiseconds;
        objectiveLabel.text = "守护者即将现身";
        HiveFeedback.Play(HiveFeedback.Sound.Awaken);
    }

    private void OnGuardianSpawned(SwarmGuardian spawned)
    {
        guardian = spawned;
        guardianStartedAt = ElapsedCentiseconds;
        ObserveGuardian();
        objectiveLabel.text = guardian.OpponentStyle == CombatStyle.Observing ? "击败蜂群守护者" :
            "击败守护者 · " + PlayerCombatProfile.Tactic(guardian.OpponentStyle);
        feedback.PlayMusic(true);
    }

    private void ObserveGuardian()
    {
        guardian.Health.Died += OnGuardianDied;
        guardian.SummonInterrupted += OnSummonInterrupted;
    }

    private void OnPlayerDamaged()
    {
        if (screen == Screen.Playing && guardianStartedAt >= 0) damagedDuringGuardian = true;
    }

    private void OnSummonInterrupted()
    {
        if (screen == Screen.Playing) summonInterrupted = true;
    }

    private void OnPlayerDied()
    {
        Finish(false);
    }

    private void OnGuardianDied()
    {
        Finish(true);
    }

    private void OnApplicationFocus(bool focused)
    {
        if (focused && active == this) RetryPendingSave();
    }

    private void OnApplicationQuit()
    {
        if (active == this) HiveProgressStore.Current.Flush();
    }

    private void RetryPendingSave()
    {
        var progress = HiveProgressStore.Current;
        int previousLevel = progress.Level;
        if (!progress.HasPendingChanges || !progress.Flush()) return;
        if (player.BaseMaxHealth > 0) player.ApplyLevel(progress.Level);
        progressView.Refresh(progress);
        trialView.RefreshCollection(progress.Records.badges);
        if (roundResult != null) DisplayRoundRecord(progress);
        if (screen == Screen.Results && previousLevel != progress.Level)
            progressView.ShowResult(progress, roundResult.Victory, player.BaseMaxHealth);
    }

    private static string VictoryMessage(HiveProgressStore progress) => progress.HasPendingWins
        ? "讨伐记录待写入磁盘，将在重开时重试。"
        : $"蜂群守护者已击败   ·   累计讨伐 {progress.GuardianKills} 次";

    private static string FormatTime(int seconds) => $"{seconds / 60:00}:{seconds % 60:00}";

    private void Finish(bool victory)
    {
        if (screen != Screen.Playing) return;
        RoundFinished?.Invoke(victory);
        Show(Screen.Finishing);
        waxSupply.gameObject.SetActive(false);
        resultsAt = Time.unscaledTime + (victory ? 0.95f : 0.8f);
        feedback.StopMusic();
        HiveFeedback.Play(victory ? HiveFeedback.Sound.Victory : HiveFeedback.Sound.Defeat);
        var progress = HiveProgressStore.Current;
        HiveBadges badges = summonInterrupted ? HiveBadges.SummonBreaker : HiveBadges.None;
        if (victory && guardianStartedAt >= 0 && !damagedDuringGuardian) badges |= HiveBadges.Unscathed;
        var marks = new HiveTrialMarks
        {
            hasBeeTime = beesClearedAt >= 0, beeCentiseconds = Mathf.Max(0, beesClearedAt),
            hasGuardianTime = victory && guardianStartedAt >= 0,
            guardianCentiseconds = victory ? GuardianCentiseconds.GetValueOrDefault() : 0,
            badges = badges
        };
        roundResult = progress.RecordRound(victory, Mathf.FloorToInt(elapsed), marks);
        trialView.RefreshCollection(progress.Records.badges);
        if (victory)
        {
            player.ApplyLevel(progress.Level);
            progressView.Refresh(progress);
            foreach (BeeEnemy bee in FindObjectsByType<BeeEnemy>(FindObjectsSortMode.None))
            {
                bee.SetTarget(null);
            }
        }
        resultHeading.text = victory ? "试炼完成" : "试炼失败";
        resultHeading.color = victory ? new Color32(255, 235, 189, 255) : new Color32(255, 171, 146, 255);
        DisplayRoundRecord(progress);
    }

    private void DisplayRoundRecord(HiveProgressStore progress)
    {
        resultMessage.text = roundResult.Victory != null ? VictoryMessage(progress) :
            progress.HasPendingChanges ? "本场纪录待写入磁盘，将在重开时重试。" : "你的生命已耗尽。";
        int seconds = Mathf.FloorToInt(elapsed);
        int kills = Mathf.Min(spawner.BeeKillCount, spawner.killsToAwaken);
        int? best = progress.FastestClearSeconds;
        string record = best.HasValue ? $"     最快  {FormatTime(best.Value)}" : "";
        resultStats.text = $"总用时  {FormatTime(seconds)}{record}     蜜蜂  {kills} / {spawner.killsToAwaken}";
        trialView.ShowRound(roundResult, progress.Records, ElapsedCentiseconds, GuardianCentiseconds);
    }
}
