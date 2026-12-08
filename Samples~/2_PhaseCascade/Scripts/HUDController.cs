using UnityEngine;
using UnityEngine.UI;
using Sanne.EventBus;

namespace Sample
{

    public class HUDController : MonoBehaviour,
        IEventListener<PlayerDamagedEvent>,
        IEventListener<PlayerDiedEvent>,
        IEventListener<ScoreChangedEvent>,
        IEventListener<WaveChangedEvent>,
        IEventListener<GameStateChangedEvent>
    {
        [Header("HP")]
        [SerializeField] private Slider hpSlider;
        [SerializeField] private Text   hpText;

        [Header("Score & Wave")]
        [SerializeField] private Text scoreText;
        [SerializeField] private Text waveText;

        [Header("Screens")]
        [SerializeField] private GameObject gameOverScreen;
        [SerializeField] private GameObject pauseScreen;

        private void Awake()
        {
            if (gameOverScreen) gameOverScreen.SetActive(false);
            if (pauseScreen)    pauseScreen.SetActive(false);
        }

        private void OnEnable()
        {
            Events.PlayerDamaged.Subscribe(this);
            Events.PlayerDied.Subscribe(this);
            Events.ScoreChanged.Subscribe(this);
            Events.WaveChanged.Subscribe(this);
            Events.GameStateChanged.Subscribe(this);
        }

        private void OnDisable()
        {
            Events.PlayerDamaged.Unsubscribe(this);
            Events.PlayerDied.Unsubscribe(this);
            Events.ScoreChanged.Unsubscribe(this);
            Events.WaveChanged.Unsubscribe(this);
            Events.GameStateChanged.Unsubscribe(this);
        }

        public void OnEvent(in PlayerDamagedEvent e)
        {
            if (hpSlider) { hpSlider.maxValue = e.MaxHp; hpSlider.value = e.CurrentHp; }
            if (hpText)   hpText.text = $"HP  {e.CurrentHp} / {e.MaxHp}";
        }

        public void OnEvent(in PlayerDiedEvent e)
        {
            if (gameOverScreen) gameOverScreen.SetActive(true);
        }

        public void OnEvent(in ScoreChangedEvent e)
        {
            if (scoreText) scoreText.text = $"Score  {e.Score}";
        }

        public void OnEvent(in WaveChangedEvent e)
        {
            if (waveText) waveText.text = $"Wave  {e.Wave}";
        }

        public void OnEvent(in GameStateChangedEvent e)
        {
            if (pauseScreen) pauseScreen.SetActive(e.State == GameState.Paused);
            if (e.State == GameState.Playing && gameOverScreen)
                gameOverScreen.SetActive(false);
        }
    }
}
