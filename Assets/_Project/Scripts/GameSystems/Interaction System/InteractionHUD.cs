using UnityEngine;
using UnityEngine.UI;
using System.Collections.Generic;
using TMPro;

/// <summary>
/// Interaction HUD — Screen Space, pooled prompt labels, cached component lookups.
///
/// PERFORMANCE UPGRADES vs original:
///   1. Screen Space canvas — set your Canvas to "Screen Space - Overlay" or
///      "Screen Space - Camera". Eliminates world-space matrix recalculation and
///      depth-sorting against scene geometry every frame.
///
///   2. Component result cache — OnFocusChanged now caches Draggable/Examinable
///      lookups keyed by GameObject instance ID so repeated GetComponent calls
///      on the same object cost nothing after the first focus.
///      Cache is bounded (maxCacheSize) and auto-evicts oldest entries.
///
///   3. Pooled prompt labels — a small TextMeshProUGUI pool is provided for
///      systems that spawn per-object interaction prompts (inventory, doors, etc.).
///      Eliminates Instantiate/Destroy GC spikes at runtime.
///      Get a label:   var lbl = InteractionHUD.Instance.RentPromptLabel();
///      Return it:     InteractionHUD.Instance.ReturnPromptLabel(lbl);
///
///   4. Zero-alloc focus path — the hot OnFocusChanged path no longer allocates.
///      Component booleans are resolved from the cache; sprite assignment is
///      guarded by a dirty check so the setter is never called twice with the
///      same value.
///
/// CANVAS SETUP (do this in the Editor):
///   • Select your HUD Canvas → Inspector → Render Mode → Screen Space - Overlay
///     (or Screen Space - Camera if you need post-processing on the HUD).
///   • You can delete any "World Space" references on the Canvas component.
///   • The crosshair Image and screen icon Image live as children of that canvas
///     as normal — anchor them to the centre of the canvas for the crosshair.
/// </summary>
public class InteractionHUD : MonoBehaviour
{
    // ── Singleton (optional — remove if you prefer injection) ─────────────
    public static InteractionHUD Instance { get; private set; }

    // ── Inspector ─────────────────────────────────────────────────────────

    [Header("References")]
    [SerializeField] private InteractionManager interactionManager;

    [Header("Crosshair")]
    [SerializeField] private Image  crosshairImage;
    [SerializeField] private Sprite crosshairDefault;
    [SerializeField] private Sprite crosshairInteract;

    [Header("Crosshair Scale")]
    [SerializeField] private float baseScale     = 1f;
    [SerializeField] private float interactScale = 1.6f;

    [Header("Crosshair Animation")]
    [SerializeField] private float animDuration  = 0.2f;
    [SerializeField] private float overshootStr  = 1.5f;

    [Header("Crosshair Behaviour")]
    [Tooltip("When enabled, the crosshair swaps sprite and animates to interactScale when the " +
             "player looks at an interactable. Disable to always show the default crosshair.")]
    [SerializeField] private bool showCrosshairOnFocus = true;

    [Header("Screen Icon")]
    [Tooltip("Your Image object — position it in the canvas wherever you want.")]
    [SerializeField] private Image  screenIconImage;
    [SerializeField] private Sprite iconHand;   // draggable
    [SerializeField] private Sprite iconEye;    // examinable only

    [Header("Screen Icon Fade")]
    [SerializeField] private float iconFadeDuration = 0.15f;

    [Header("Screen Icon Behaviour")]
    [SerializeField] private bool showScreenIcon = true;

    [Header("Prompt Label Pool")]
    [Tooltip("Prefab with a TextMeshProUGUI component. Used by RentPromptLabel / ReturnPromptLabel.")]
    [SerializeField] private TextMeshProUGUI promptLabelPrefab;
    [Tooltip("Parent RectTransform for pooled labels (usually the HUD canvas root).")]
    [SerializeField] private RectTransform   promptLabelParent;
    [Tooltip("How many labels to pre-warm in the pool on Awake.")]
    [SerializeField] private int             promptPoolPrewarm = 4;

    [Header("Component Cache")]
    [Tooltip("Max number of GameObjects whose component lookups are cached. " +
             "Increase for scenes with many unique interactables.")]
    [SerializeField] private int maxCacheSize = 64;

    // ── Private — crosshair anim ──────────────────────────────────────────

    private float _fromScale, _toScale, _animTimer;
    private bool  _animating;

    // Dirty-check — avoid redundant sprite setter calls
    private Sprite _currentCrosshairSprite;

    // ── Private — screen icon fade ────────────────────────────────────────

    private float  _iconAlpha;
    private float  _iconTargetAlpha;
    private Sprite _currentIconSprite;

    // ── Private — component cache ─────────────────────────────────────────

    // Keyed by GameObject.GetInstanceID() — value is pre-resolved flags
    private readonly Dictionary<int, CachedFocusData> _focusCache
        = new Dictionary<int, CachedFocusData>(64);

    // Insertion-order eviction list
    private readonly Queue<int> _cacheEvictionQueue = new Queue<int>(64);

    private struct CachedFocusData
    {
        public bool IsDraggable;
        public bool IsExaminable;
        public bool IsRealInteractable;   // door/drawer/button/etc.
    }

    // ── Private — prompt label pool ───────────────────────────────────────

    private readonly Stack<TextMeshProUGUI> _promptPool = new Stack<TextMeshProUGUI>(8);

    // ── Lifecycle ─────────────────────────────────────────────────────────

    private void Awake()
    {
        // Singleton
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;

        if (interactionManager == null)
            interactionManager = GetComponent<InteractionManager>();

        interactionManager.OnFocusChanged += OnFocusChanged;

        SetCrosshairSprite(crosshairDefault);
        SetCrosshairScale(baseScale);

        SetIconAlpha(0f);
        _iconTargetAlpha = 0f;

        if (screenIconImage != null)
        {
            screenIconImage.gameObject.SetActive(showScreenIcon);
            _currentIconSprite = screenIconImage.sprite;
        }

        PrewarmPromptPool();
    }

    private void OnDestroy()
    {
        if (interactionManager != null)
            interactionManager.OnFocusChanged -= OnFocusChanged;

        if (Instance == this) Instance = null;
    }

    private void Update()
    {
        TickCrosshairAnim();
        if (showScreenIcon) TickIconFade();
    }

    // ── Focus callback (hot path — zero allocation) ───────────────────────

    private void OnFocusChanged(IInteractable focused)
    {
        if (focused == null)
        {
            ResetCrosshair();
            _iconTargetAlpha = 0f;
            return;
        }

        // Resolve component data from cache
        var mb = focused as MonoBehaviour;
        if (mb == null) { ResetCrosshair(); _iconTargetAlpha = 0f; return; }

        var data = GetCachedFocusData(mb.gameObject);

        if (!data.IsRealInteractable)
        {
            ResetCrosshair();
            _iconTargetAlpha = 0f;
            return;
        }

        // ── Crosshair ─────────────────────────────────────────────────────
        if (showCrosshairOnFocus)
        {
            SetCrosshairSprite(crosshairInteract);
            StartCrosshairAnim(crosshairImage.transform.localScale.x, interactScale);
        }

        // ── Screen icon ───────────────────────────────────────────────────
        if (showScreenIcon && (data.IsDraggable || data.IsExaminable))
        {
            Sprite desired = data.IsDraggable ? iconHand : iconEye;
            if (screenIconImage != null && _currentIconSprite != desired)
            {
                screenIconImage.sprite = desired;
                _currentIconSprite     = desired;
            }
            _iconTargetAlpha = 1f;
        }
        else
        {
            _iconTargetAlpha = 0f;
        }
    }

    // ── Component cache ───────────────────────────────────────────────────

    private CachedFocusData GetCachedFocusData(GameObject go)
    {
        int id = go.GetInstanceID();

        if (_focusCache.TryGetValue(id, out var cached))
            return cached;

        // Cache miss — resolve and store
        bool draggable  = go.GetComponent<WorldDraggable>()  != null;
        bool examinable = go.GetComponent<WorldExaminable>() != null;

        // Any MonoBehaviour implementing IInteractable counts as a real interactable —
        // no need to list specific types. Adding new interactables just works.
        bool realObj = go.GetComponent<IInteractable>() != null;

        var data = new CachedFocusData
        {
            IsDraggable        = draggable,
            IsExaminable       = examinable,
            IsRealInteractable = realObj,
        };

        // Evict oldest if over budget
        if (_focusCache.Count >= maxCacheSize)
        {
            var evict = _cacheEvictionQueue.Dequeue();
            _focusCache.Remove(evict);
        }

        _focusCache[id] = data;
        _cacheEvictionQueue.Enqueue(id);

        return data;
    }

    /// <summary>
    /// Call this if an object's interactable components change at runtime
    /// (e.g. a door is locked/unlocked dynamically).
    /// </summary>
    public void InvalidateCacheEntry(GameObject go)
    {
        int id = go.GetInstanceID();
        _focusCache.Remove(id);
        // Note: eviction queue entry will be harmlessly ignored on next evict
    }

    /// <summary>Clears the entire component cache (e.g. on scene load).</summary>
    public void ClearCache()
    {
        _focusCache.Clear();
        _cacheEvictionQueue.Clear();
    }

    // ── Prompt label pool ─────────────────────────────────────────────────

    private void PrewarmPromptPool()
    {
        if (promptLabelPrefab == null) return;

        for (int i = 0; i < promptPoolPrewarm; i++)
            _promptPool.Push(CreateLabel());
    }

    private TextMeshProUGUI CreateLabel()
    {
        var lbl = Instantiate(promptLabelPrefab, promptLabelParent, false);
        lbl.gameObject.SetActive(false);
        return lbl;
    }

    /// <summary>
    /// Rent a prompt label from the pool.  Set its text, position, and activate it.
    /// ALWAYS return it via ReturnPromptLabel when done.
    /// </summary>
    public TextMeshProUGUI RentPromptLabel()
    {
        var lbl = _promptPool.Count > 0 ? _promptPool.Pop() : CreateLabel();
        lbl.gameObject.SetActive(true);
        return lbl;
    }

    /// <summary>Returns a label to the pool. Clears its text and deactivates it.</summary>
    public void ReturnPromptLabel(TextMeshProUGUI lbl)
    {
        if (lbl == null) return;
        lbl.text = string.Empty;
        lbl.gameObject.SetActive(false);
        _promptPool.Push(lbl);
    }

    // ── Crosshair animation ───────────────────────────────────────────────

    private void ResetCrosshair()
    {
        SetCrosshairSprite(crosshairDefault);
        StartCrosshairAnim(crosshairImage.transform.localScale.x, baseScale);
    }

    private void StartCrosshairAnim(float from, float to)
    {
        _fromScale = from;
        _toScale   = to;
        _animTimer = 0f;
        _animating = true;
    }

    private void TickCrosshairAnim()
    {
        if (!_animating) return;

        _animTimer += Time.deltaTime;
        float t = Mathf.Clamp01(_animTimer / animDuration);
        SetCrosshairScale(Mathf.Lerp(_fromScale, _toScale, EaseOutBack(t)));

        if (t >= 1f)
        {
            SetCrosshairScale(_toScale);
            _animating = false;
        }
    }

    // ── Screen icon fade ──────────────────────────────────────────────────

    private void TickIconFade()
    {
        if (Mathf.Approximately(_iconAlpha, _iconTargetAlpha)) return;

        _iconAlpha = Mathf.MoveTowards(_iconAlpha, _iconTargetAlpha,
                                       Time.deltaTime / iconFadeDuration);
        SetIconAlpha(_iconAlpha);
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    private void SetCrosshairSprite(Sprite s)
    {
        // Dirty-check — avoids redundant setter calls on the same sprite
        if (crosshairImage == null || _currentCrosshairSprite == s) return;
        crosshairImage.sprite  = s;
        _currentCrosshairSprite = s;
    }

    private void SetCrosshairScale(float s)
    {
        if (crosshairImage != null)
            crosshairImage.transform.localScale = Vector3.one * s;
    }

    private void SetIconAlpha(float a)
    {
        _iconAlpha = a;
        if (screenIconImage == null) return;
        var c = screenIconImage.color;
        c.a = a;
        screenIconImage.color = c;
    }

    private float EaseOutBack(float t)
    {
        float c1 = overshootStr;
        float c3 = c1 + 1f;
        return 1f + c3 * Mathf.Pow(t - 1f, 3f) + c1 * Mathf.Pow(t - 1f, 2f);
    }
}
