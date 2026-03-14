using UnityEngine;
using System.Collections;

public struct PickupState
{
    public bool isPickedUp;
    public bool isRespawning;

    public static PickupState Default => new PickupState
    {
        isPickedUp = false,
        isRespawning = false
    };
}
public class WorldPickupInventory : MonoBehaviour, IInteractable
{
    [Header("Item Data")]
    [SerializeField] private string itemId = "item_unnamed";
    [SerializeField] private int quantity  = 1;
    [Tooltip("Max stack size. -1 = use InventorySystem default.")]
    [SerializeField] private int maxStack  = -1;
    [Tooltip("Optional ScriptableObject payload. Cast via (MyItemSO)item.Metadata.")]
    [SerializeField] private ScriptableObject itemMetadata;

    [Header("Prompts")]
    [SerializeField] private string pickupPrompt        = "Take";
    [SerializeField] private string inventoryFullPrompt = "Inventory Full";

    [Header("Pickup Animation")]
    [SerializeField] private bool  playPickupAnimation = true;
    [SerializeField] private float floatHeight         = 0.18f;
    [SerializeField] private float animDuration        = 0.35f;

    [Header("Respawn")]
    [Tooltip("Reappear after delay instead of being destroyed.")]
    [SerializeField] private bool  respawns     = false;
    [SerializeField] private float respawnDelay = 30f;

    [Header("Events")]
    [SerializeField] private UnityEngine.Events.UnityEvent onPickupEvent;
    [SerializeField] private UnityEngine.Events.UnityEvent onInventoryFullEvent;

    // ── Private state ─────────────────────────────────────────────────────

    private PickupState _state = PickupState.Default;

    private Vector3          _spawnPosition;
    private WorldIconTrigger _worldIcon;
    private Renderer[]       _renderers;
    private Collider[]       _colliders;

    // Per-instance material instances — created once in Awake, reused by animation,
    // destroyed on OnDestroy. Fixes shared-state bug on duplicated objects.
    private Material[][] _instancedMats;
    private Color[][]    _originalColors;

    // ── IInteractable ─────────────────────────────────────────────────────

    public string InteractionPrompt
    {
        get
        {
            if (_state.isPickedUp || _state.isRespawning) return string.Empty;

            if (InventorySystem.Instance != null)
            {
                var existing   = InventorySystem.Instance.GetItem(itemId);
                bool stackFull = existing != null && maxStack >= 1 && existing.Quantity >= maxStack;
                if (stackFull) return inventoryFullPrompt;
            }

            return pickupPrompt;
        }
    }

    public bool CanInteract(InteractionContext ctx) => !_state.isPickedUp && !_state.isRespawning;

    public void OnInteract(InteractionContext ctx)
    {
        if (_state.isPickedUp || _state.isRespawning) return;

        bool added = false;
        if (InventorySystem.Instance != null)
        {
            added = InventorySystem.Instance.Add(
                itemId, quantity, maxStack,
                itemMetadata != null ? (object)itemMetadata : null);
        }
        else
        {
#if UNITY_EDITOR
            Debug.LogWarning($"[WorldPickupInventory] No InventorySystem in scene — '{gameObject.name}'.");
#endif
            added = true; // fail open so flow can be tested without InventorySystem
        }

        if (!added) { onInventoryFullEvent?.Invoke(); return; }

        onPickupEvent?.Invoke();
        OnPickedUp(ctx);

        var next = _state;
        next.isPickedUp = true;
        RequestStateChange(next);
        _worldIcon?.SetInUse(true);
        StartCoroutine(PickupRoutine());
    }

    public void OnSecondaryInteract(InteractionContext ctx) { }
    public void OnFocusEnter(InteractionContext ctx)        { }
    public void OnFocusExit(InteractionContext ctx)         { }

    // ── Virtual ───────────────────────────────────────────────────────────

    /// <summary>Called the moment the item is added to inventory. Override in subclasses.</summary>
    protected virtual void OnPickedUp(InteractionContext ctx) { }

    // ── Lifecycle ─────────────────────────────────────────────────────────

    private void Awake()
    {
        _worldIcon = GetComponent<WorldIconTrigger>() ?? GetComponentInParent<WorldIconTrigger>();
        _renderers = GetComponentsInChildren<Renderer>();
        _colliders = GetComponentsInChildren<Collider>();

        // Instance materials here once — each copy of the prefab gets its own set.
        // Using .materials (not .sharedMaterials) creates instances; we own them
        // and destroy them in OnDestroy so there's no leak.
        _instancedMats  = new Material[_renderers.Length][];
        _originalColors = new Color[_renderers.Length][];
        for (int i = 0; i < _renderers.Length; i++)
        {
            _instancedMats[i]  = _renderers[i].materials;   // creates instances
            _originalColors[i] = new Color[_instancedMats[i].Length];
            for (int j = 0; j < _instancedMats[i].Length; j++)
                _originalColors[i][j] = _instancedMats[i][j].color;
        }
    }

    private void OnDestroy()
    {
        // Clean up our instanced materials so we don't leak GPU memory.
        if (_instancedMats == null) return;
        foreach (var matArr in _instancedMats)
            if (matArr != null)
                foreach (var mat in matArr)
                    if (mat != null) Destroy(mat);
    }

    private void Start()
    {
        // Cache spawn position in Start (after scene setup) so Respawn
        // can return object exactly to where it started.
        _spawnPosition = transform.position;
    }

    // ── Pickup coroutine ──────────────────────────────────────────────────

    private IEnumerator PickupRoutine()
    {
        SetCollidersEnabled(false);

        if (playPickupAnimation)
            yield return FloatAndFade();

        if (respawns)
        {
            SetRenderersEnabled(false);
            var next = _state;
            next.isPickedUp = false;
            next.isRespawning = true;
            RequestStateChange(next);
            yield return new WaitForSeconds(respawnDelay);
            Respawn();
        }
        else
        {
            Destroy(gameObject);
        }
    }

    private IEnumerator FloatAndFade()
    {
        Vector3 startPos = transform.position;
        Vector3 endPos   = startPos + Vector3.up * floatHeight;

        float elapsed = 0f;
        while (elapsed < animDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / animDuration);

            transform.position = Vector3.Lerp(startPos, endPos, t);

            // Reuse the instanced materials created in Awake — no new allocations.
            for (int i = 0; i < _renderers.Length; i++)
                for (int j = 0; j < _instancedMats[i].Length; j++)
                {
                    Color c = _originalColors[i][j];
                    c.a = Mathf.Lerp(1f, 0f, t);
                    _instancedMats[i][j].color = c;
                }

            yield return null;
        }
    }

    private void Respawn()
    {
        transform.position = _spawnPosition;   // undo the float-up
        RestoreOriginalColors();               // undo the fade-out
        SetCollidersEnabled(true);
        SetRenderersEnabled(true);

        _worldIcon?.SetInUse(false);
        _worldIcon?.ResetState();

        var next = _state;
        next.isRespawning = false;
        next.isPickedUp = false;
        RequestStateChange(next);

#if UNITY_EDITOR
        Debug.Log($"[WorldPickupInventory] '{itemId}' respawned on '{gameObject.name}'.");
#endif
    }
    private void RequestStateChange(PickupState next) => ApplyState(next);

    private void ApplyState(PickupState next)
    {
        _state = next;
    }


    // ── Color helpers ─────────────────────────────────────────────────────

    private void RestoreOriginalColors()
    {
        for (int i = 0; i < _renderers.Length; i++)
            for (int j = 0; j < _instancedMats[i].Length && j < _originalColors[i].Length; j++)
                _instancedMats[i][j].color = _originalColors[i][j];
    }

    private void SetCollidersEnabled(bool on) { foreach (var c in _colliders) if (c != null) c.enabled = on; }
    private void SetRenderersEnabled(bool on) { foreach (var r in _renderers) if (r != null) r.enabled = on; }



#if UNITY_EDITOR
    private void OnValidate()
    {
        if (string.IsNullOrWhiteSpace(itemId))
            Debug.LogWarning($"[WorldPickupInventory] itemId is empty on '{gameObject.name}'.");
    }
#endif
}
