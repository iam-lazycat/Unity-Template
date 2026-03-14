using UnityEngine;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Lightweight, generic inventory system. No UI assumptions — just data and events.
/// Your UI listens to the events and updates itself however it wants.
///
/// Items are identified by a string itemId (e.g. "key_basement", "note_01").
/// Each slot stores an InventoryItem with the id, quantity, and optional metadata.
///
/// Features:
///   • Add / Remove / Has / GetItem / GetAll
///   • Stack support — Add(id, qty) increases existing stack quantity
///   • maxStackSize per item (set globally or override on WorldPickupInventory)
///   • Optional max inventory size (0 = unlimited)
///   • OnItemAdded / OnItemRemoved / OnInventoryChanged events
///   • Persistent singleton — survives scene loads (optional)
///
/// Usage:
///   InventorySystem.Instance.Add("key_basement");
///   if (InventorySystem.Instance.Has("key_basement")) door.Unlock();
///   InventorySystem.Instance.Remove("key_basement");
///
/// UI wiring:
///   InventorySystem.Instance.OnItemAdded   += (item) => RefreshSlot(item);
///   InventorySystem.Instance.OnItemRemoved += (item) => ClearSlot(item);
/// </summary>
public class InventorySystem : MonoBehaviour
{
    // ── Singleton ─────────────────────────────────────────────────────────

    public static InventorySystem Instance { get; private set; }

    // ── Inspector ─────────────────────────────────────────────────────────

    [Header("Capacity")]
    [Tooltip("Maximum number of unique item slots. 0 = unlimited.")]
    [SerializeField] private int maxSlots = 0;

    [Tooltip("Default stack size for items that don't override it.")]
    [SerializeField] private int defaultMaxStack = 1;

    [Header("Persistence")]
    [Tooltip("DontDestroyOnLoad — keep inventory between scenes.")]
    [SerializeField] private bool persistAcrossScenes = true;

    // ── Events ────────────────────────────────────────────────────────────

    /// <summary>Fired after an item is added or its quantity increased.</summary>
    public event Action<InventoryItem> OnItemAdded;

    /// <summary>Fired after an item is removed or its quantity decreased.</summary>
    public event Action<InventoryItem> OnItemRemoved;

    /// <summary>Fired after any change to the inventory (add or remove).</summary>
    public event Action OnInventoryChanged;

    // ── Data ──────────────────────────────────────────────────────────────

    // Ordered list so UI can display items in pickup order
    private readonly List<InventoryItem> _items = new List<InventoryItem>();

    // ── Lifecycle ─────────────────────────────────────────────────────────

    // Local player's inventory — set by the player GameObject on spawn
    public static InventorySystem LocalInstance { get; private set; }

    private void Awake()
    {
        // Keep singleton for backwards compatibility
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        LocalInstance = this; // MULTIPLAYER: only set this for the local player

        if (persistAcrossScenes)
            DontDestroyOnLoad(gameObject);
    }


    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ── Public API ────────────────────────────────────────────────────────

    /// <summary>
    // MULTIPLAYER: [ServerRpc] — validate on server, then [ClientRpc] to sync
    // For shared world items (keys, notes) the server should be authoritative
    // For per-player items (flashlight battery) this runs locally only
    /// </summary>
    public bool Add(string itemId, int quantity = 1, int maxStack = -1, object metadata = null)
    {
        if (string.IsNullOrEmpty(itemId)) return false;
        if (quantity <= 0)               return false;

        int stackLimit = maxStack >= 1 ? maxStack : defaultMaxStack;

        // Check if item already exists — try to stack
        var existing = _items.Find(i => i.ItemId == itemId);
        if (existing != null)
        {
            if (existing.Quantity >= stackLimit) return false; // stack full

            int add = Mathf.Min(quantity, stackLimit - existing.Quantity);
            existing.Quantity += add;
            OnItemAdded?.Invoke(existing);
            OnInventoryChanged?.Invoke();
            return true;
        }

        // New slot — check capacity
        if (maxSlots > 0 && _items.Count >= maxSlots) return false;

        var item = new InventoryItem(itemId, quantity, metadata);
        _items.Add(item);

        OnItemAdded?.Invoke(item);
        OnInventoryChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// Remove a quantity of an item. Removes the slot entirely when quantity hits 0.
    /// Returns true if the item was found and removed.
    /// </summary>
    public bool Remove(string itemId, int quantity = 1)
    {
        var item = _items.Find(i => i.ItemId == itemId);
        if (item == null) return false;

        item.Quantity -= quantity;

        if (item.Quantity <= 0)
            _items.Remove(item);

        OnItemRemoved?.Invoke(item);
        OnInventoryChanged?.Invoke();
        return true;
    }

    /// <summary>Returns true if the inventory contains at least <paramref name="quantity"/> of the item.</summary>
    public bool Has(string itemId, int quantity = 1)
    {
        var item = _items.Find(i => i.ItemId == itemId);
        return item != null && item.Quantity >= quantity;
    }

    /// <summary>Returns the item slot, or null if not present.</summary>
    public InventoryItem GetItem(string itemId)
        => _items.Find(i => i.ItemId == itemId);

    /// <summary>Returns a copy of all current items (safe to iterate while inventory changes).</summary>
    public List<InventoryItem> GetAll()
        => new List<InventoryItem>(_items);

    /// <summary>How many unique item slots are currently filled.</summary>
    public int SlotCount => _items.Count;

    /// <summary>True if the inventory has no items.</summary>
    public bool IsEmpty => _items.Count == 0;

    /// <summary>
    /// Clear the entire inventory. Fires OnInventoryChanged once.
    /// Does NOT fire individual OnItemRemoved events — use this for scene resets.
    /// </summary>
    public void Clear()
    {
        _items.Clear();
        OnInventoryChanged?.Invoke();
    }
}

// ─────────────────────────────────────────────────────────────────────────────
// InventoryItem — the data stored per slot
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>
/// One slot in the inventory.
/// Metadata can hold anything — item ScriptableObject, save data struct, etc.
/// </summary>
[Serializable]
public class InventoryItem
{
    /// <summary>Unique string identifier, e.g. "key_basement", "note_entrance".</summary>
    public string ItemId;

    /// <summary>Stack quantity.</summary>
    public int Quantity;

    /// <summary>
    /// Optional payload — attach a ScriptableObject, sprite, description, etc.
    /// Cast to your own type: (MyItemData)item.Metadata
    /// </summary>
    public object Metadata;

    public InventoryItem(string id, int qty = 1, object meta = null)
    {
        ItemId   = id;
        Quantity = qty;
        Metadata = meta;
    }
}
