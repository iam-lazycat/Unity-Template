using UnityEngine;
using UnityEngine.InputSystem;
using System;
using System.Collections;

public class HeldItemController : MonoBehaviour
{
    // ─────────────────────────────────────────────────────────────────────
    // INSPECTOR
    // ─────────────────────────────────────────────────────────────────────

    [Header("Hold Point")]
    [SerializeField] private Transform holdPoint;

    [Header("Inventory")]
    [SerializeField] private int maxSlots = 4;

    [Header("Pickup Transition")]
    [SerializeField] private float pickupDuration = 0.22f;
    [SerializeField] private AnimationCurve pickupCurve = AnimationCurve.EaseInOut(0, 0, 1, 1);

    [Header("Switch Transition")]
    [SerializeField] private float switchOutDuration = 0.1f;
    [SerializeField] private float switchInDuration  = 0.15f;
    [SerializeField] private AnimationCurve switchCurve = AnimationCurve.EaseInOut(0, 0, 1, 1);

    [Header("Charge Throw")]
    [SerializeField] private float tapThreshold  = 0.2f;
    [SerializeField] private float chargeTime    = 1.2f;
    [SerializeField] private float throwForceMin = 2f;
    [SerializeField] private float throwForceMax = 18f;
    [Range(0f, 1f)]
    [SerializeField] private float throwArcFactor = 0.15f;
    [SerializeField] private float throwSpinForce = 2.5f;
    [SerializeField] private float dropNudgeForce = 1.2f;

    [Header("Examine While Holding")]
    [SerializeField] private bool examineWhileHolding = true;

    [Header("Held → Examine Transition")]
    [SerializeField] private float toExamineDuration = 0.18f;
    [SerializeField] private AnimationCurve toExamineCurve = AnimationCurve.EaseInOut(0, 0, 1, 1);

    [Header("Examine → Held Transition")]
    [SerializeField] private float fromExamineDuration = 0.28f;
    [SerializeField] private AnimationCurve fromExamineCurve = AnimationCurve.EaseInOut(0, 0, 1, 1);

    [Header("Held Item Layer")]
    [SerializeField] private LayerMask heldLayer;

    [Header("Charge UI")]
    [SerializeField] private UnityEngine.UI.Image chargeImage;

    [Header("References")]
    [SerializeField] private Camera             playerCamera;
    [SerializeField] private InteractionManager interactionManager;
    [SerializeField] private PlayerInput        playerInput;

    [Header("Input")]
    [SerializeField] private InputActionReference secondaryAction;
    [SerializeField] private InputActionReference examineAction;
    [SerializeField] private InputActionReference scrollAction;

    // ─────────────────────────────────────────────────────────────────────
    // EVENTS
    // ─────────────────────────────────────────────────────────────────────

    public event Action<GameObject> OnWantsToExamine;
    public event Action<bool>       OnHoldStateChanged;

    // Fired when active slot changes. Passes (newActiveObject) — null if new slot is empty.
    public event Action<GameObject> OnSlotChanged;

    // ─────────────────────────────────────────────────────────────────────
    // PUBLIC STATE
    // ─────────────────────────────────────────────────────────────────────

    public bool       IsHolding  => _slots != null && _slots[_activeSlot] != null;
    public GameObject HeldObject => _slots?[_activeSlot];
    public int        ActiveSlot => _activeSlot;
    public int        SlotCount  => _slots?.Length ?? 0;
    public bool       IsFull     => _heldCount >= maxSlots;

    public float ChargeProgress
    {
        get
        {
            if (!_secondaryHeld || _secondaryHeldTime < tapThreshold) return 0f;
            return Mathf.Clamp01((_secondaryHeldTime - tapThreshold) / chargeTime);
        }
    }

    public static GameObject CurrentHeldObject { get; private set; }

    // ─────────────────────────────────────────────────────────────────────
    // PRIVATE STATE
    // ─────────────────────────────────────────────────────────────────────

    // Per-slot data
    private GameObject[]      _slots;
    private Rigidbody[]       _slotRbs;
    private WorldPickupHeld[] _slotData;
    private bool[]            _slotOriginalGravity;
    private RigidbodyInterpolation[] _slotOriginalInterpolation;
    private int[]             _slotOriginalLayer;

    private int  _activeSlot;
    private int  _heldCount;
    private bool _isTransitioning;

    private GameObject _pendingResumeAfterExamine;

    private Coroutine _activeTransition;

    private bool      _secondaryHeld;
    private float     _secondaryHeldTime;
    private Coroutine _chargeCoroutine;

    private bool _externalExamineActive;

    // ─────────────────────────────────────────────────────────────────────
    // LIFECYCLE
    // ─────────────────────────────────────────────────────────────────────

    private void Awake()
    {
        if (playerCamera       == null) playerCamera       = GetComponentInChildren<Camera>();
        if (interactionManager == null) interactionManager = GetComponent<InteractionManager>();
        if (playerInput        == null) playerInput        = GetComponent<PlayerInput>();

        InitSlots();

        if (secondaryAction != null)
        {
            secondaryAction.action.started  += _ => OnSecondaryPressed();
            secondaryAction.action.canceled += _ => OnSecondaryReleased();
        }

        if (examineWhileHolding && examineAction != null)
            examineAction.action.performed += _ => TryTransitionToExamine();

        if (scrollAction != null)
            scrollAction.action.performed += HandleScroll;
    }

    private void OnDestroy()
    {
        if (scrollAction != null)
            scrollAction.action.performed -= HandleScroll;
    }

    private void LateUpdate()
    {
        // Pin active item every frame — skip during transitions
        if (_isTransitioning) return;

        var obj  = _slots[_activeSlot];
        var data = _slotData[_activeSlot];
        if (obj == null) return;

        obj.transform.localPosition = data != null ? data.HoldOffset : Vector3.zero;
        obj.transform.localRotation = data != null
            ? Quaternion.Euler(data.HoldRotationEuler)
            : Quaternion.identity;
    }

    // ─────────────────────────────────────────────────────────────────────
    // PUBLIC API
    // ─────────────────────────────────────────────────────────────────────

    public void Pickup(GameObject target)
    {
        if (IsFull) return;

        var rb = target.GetComponent<Rigidbody>();
        if (rb == null) return;

        if (holdPoint == null)
            holdPoint = GetOrCreateHoldPoint(playerCamera.transform);

        int slot = FindEmptySlot();

        _slots[slot]                    = target;
        _slotRbs[slot]                  = rb;
        _slotData[slot]                 = target.GetComponent<WorldPickupHeld>();
        _slotOriginalGravity[slot]      = true;
        _slotOriginalInterpolation[slot] = rb.interpolation;
        _slotOriginalLayer[slot]        = target.layer;

        // Must go non-kinematic first to legally zero velocities
        rb.isKinematic     = false;
        rb.linearVelocity  = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
        rb.useGravity      = false;
        rb.isKinematic     = true;
        rb.interpolation   = RigidbodyInterpolation.Interpolate;

        target.transform.SetParent(holdPoint);

        if (heldLayer != 0)
            SetLayerRecursive(target, LayerMaskToIndex(heldLayer));

        GetIconTrigger(target)?.SetInUse(true);
        _slotData[slot]?.OnPickedUp();

        _heldCount++;

        // If this is the only item, make it active. Otherwise hide it — player scrolls to it.
        if (_heldCount == 1)
        {
            _activeSlot       = slot;
            CurrentHeldObject = target;
            OnHoldStateChanged?.Invoke(true);
            StartTransition(PickupCoroutine(slot, pickupDuration, pickupCurve));
        }
        else
        {
            // Hide immediately — not the active slot
            target.SetActive(false);
        }
    }

    public void DropNudge()
    {
        if (!IsHolding) return;

        StopActiveTransition();

        int   slot = _activeSlot;
        var   rb   = _slotRbs[slot];
        var   cam  = playerCamera.transform;

        ReleaseSlot(slot);

        Vector3 nudgeDir = (cam.forward * 0.8f - Vector3.up * 0.2f).normalized;
        rb.AddForce(nudgeDir * dropNudgeForce, ForceMode.Impulse);

        interactionManager.IsLocked = false;
        interactionManager.ForceRefresh();

        SwitchToNextOccupiedSlot();
    }

    public void ThrowCharged(float chargeT)
    {
        if (!IsHolding) return;

        StopActiveTransition();

        int     slot     = _activeSlot;
        var     rb       = _slotRbs[slot];
        var     cam      = playerCamera.transform;
        float   force    = Mathf.Lerp(throwForceMin, throwForceMax, chargeT);
        float   spin     = throwSpinForce * chargeT;
        Vector3 throwDir = (cam.forward + cam.up * throwArcFactor).normalized;

        ReleaseSlot(slot);

        rb.AddForce(throwDir * force, ForceMode.Impulse);
        if (spin > 0.01f)
            rb.AddTorque(cam.right * spin + cam.up * spin * 0.5f, ForceMode.Impulse);

        interactionManager.IsLocked = false;
        interactionManager.ForceRefresh();

        SwitchToNextOccupiedSlot();
    }

    public void Drop()  => DropNudge();
    public void Throw() => ThrowCharged(1f);

    public void ResumeHoldAfterExamine(GameObject target)
    {
        if (target == null || target != _pendingResumeAfterExamine) return;
        _pendingResumeAfterExamine = null;
        PickupFromExamine(target);
    }

    public void NotifyExternalExamineStarted()
    {
        if (!IsHolding) return;
        _externalExamineActive = true;
    }

    public void NotifyExternalExamineEnded() => _externalExamineActive = false;

    // ─────────────────────────────────────────────────────────────────────
    // SCROLL / SWITCH
    // ─────────────────────────────────────────────────────────────────────

    private void HandleScroll(InputAction.CallbackContext ctx)
    {
        if (_heldCount <= 1 || _isTransitioning || _externalExamineActive) return;

        float scroll = ctx.ReadValue<Vector2>().y;
        if (Mathf.Abs(scroll) < 0.01f) return;

        int dir  = scroll > 0f ? -1 : 1;
        int next = FindNextOccupiedSlot(_activeSlot, dir);

        if (next == _activeSlot) return;

        // Set flag BEFORE StopActiveTransition so LateUpdate never sees a gap frame
        // where _isTransitioning is false while a switch is in progress.
        _isTransitioning = true;
        StartTransition(SwitchCoroutine(_activeSlot, next));
    }

    private IEnumerator SwitchCoroutine(int fromSlot, int toSlot)
    {
        var fromObj  = _slots[fromSlot];
        var fromData = _slotData[fromSlot];

        // Animate OUT — lerp active item to center then hide
        if (fromObj != null)
        {
            Vector3    startPos = fromObj.transform.localPosition;
            Quaternion startRot = fromObj.transform.localRotation;
            Vector3    endPos   = Vector3.zero;
            Quaternion endRot   = Quaternion.identity;

            float elapsed = 0f;
            while (elapsed < switchOutDuration)
            {
                elapsed += Time.deltaTime;
                float t  = switchCurve.Evaluate(Mathf.Clamp01(elapsed / switchOutDuration));
                fromObj.transform.localPosition = Vector3.Lerp(startPos, endPos, t);
                fromObj.transform.localRotation = Quaternion.Slerp(startRot, endRot, t);
                yield return null;
            }

            fromObj.SetActive(false);
        }

        // Swap active slot
        _activeSlot       = toSlot;
        CurrentHeldObject = _slots[toSlot];

        // Animate IN — show and lerp to hold offset
        var toObj  = _slots[toSlot];
        var toData = _slotData[toSlot];

        if (toObj != null)
        {
            toObj.SetActive(true);
            toObj.transform.localPosition = Vector3.zero;
            toObj.transform.localRotation = Quaternion.identity;

            Vector3    endPos = toData != null ? toData.HoldOffset : Vector3.zero;
            Quaternion endRot = toData != null ? Quaternion.Euler(toData.HoldRotationEuler) : Quaternion.identity;

            float elapsed = 0f;
            while (elapsed < switchInDuration)
            {
                elapsed += Time.deltaTime;
                float t  = switchCurve.Evaluate(Mathf.Clamp01(elapsed / switchInDuration));
                toObj.transform.localPosition = Vector3.Lerp(Vector3.zero, endPos, t);
                toObj.transform.localRotation = Quaternion.Slerp(Quaternion.identity, endRot, t);
                yield return null;
            }

            toObj.transform.localPosition = endPos;
            toObj.transform.localRotation = endRot;
        }

        _isTransitioning  = false;
        _activeTransition = null;

        OnSlotChanged?.Invoke(CurrentHeldObject);
    }

    // ─────────────────────────────────────────────────────────────────────
    // INPUT — charge throw
    // ─────────────────────────────────────────────────────────────────────

    private void OnSecondaryPressed()
    {
        if (!IsHolding || _isTransitioning || _externalExamineActive) return;
        _secondaryHeld     = true;
        _secondaryHeldTime = 0f;

        if (_chargeCoroutine != null) StopCoroutine(_chargeCoroutine);
        _chargeCoroutine = StartCoroutine(ChargeRoutine());
    }

    private void OnSecondaryReleased()
    {
        if (!_secondaryHeld) return;
        _secondaryHeld = false;

        if (_chargeCoroutine != null) { StopCoroutine(_chargeCoroutine); _chargeCoroutine = null; }
        if (chargeImage != null) chargeImage.fillAmount = 0f;
        if (!IsHolding) return;

        if (_secondaryHeldTime < tapThreshold) DropNudge();
        else ThrowCharged(Mathf.Clamp01((_secondaryHeldTime - tapThreshold) / chargeTime));
    }

    private IEnumerator ChargeRoutine()
    {
        while (_secondaryHeld)
        {
            _secondaryHeldTime += Time.deltaTime;
            if (chargeImage != null) chargeImage.fillAmount = ChargeProgress;
            yield return null;
        }
    }

    // ─────────────────────────────────────────────────────────────────────
    // EXAMINE
    // ─────────────────────────────────────────────────────────────────────

    private void TryTransitionToExamine()
    {
        if (!IsHolding || _isTransitioning || _externalExamineActive) return;
        var obj = _slots[_activeSlot];
        if (obj == null || obj.GetComponent<WorldExaminable>() == null) return;

        _pendingResumeAfterExamine = obj;
        StartTransition(ToExamineCoroutine(obj));
    }

    private void HandOffToExamine(GameObject target)
    {
        int slot = FindSlot(target);
        if (slot == -1) return;

        target.transform.SetParent(null);

        var rb = _slotRbs[slot];
        rb.isKinematic    = false;
        rb.linearVelocity  = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
        rb.isKinematic    = true;
        rb.useGravity     = false;

        SetLayerRecursive(target, _slotOriginalLayer[slot]);
        GetIconTrigger(target)?.SetInUse(false);
        _slotData[slot]?.OnDropped();

        ClearSlot(slot);
        interactionManager.IsLocked = false;

        OnWantsToExamine?.Invoke(target);
    }

    private void PickupFromExamine(GameObject target)
    {
        var rb = target.GetComponent<Rigidbody>();
        if (rb == null) return;

        if (holdPoint == null)
            holdPoint = GetOrCreateHoldPoint(playerCamera.transform);

        // Find the slot this item was in (it was cleared on hand-off, so find empty)
        int slot = FindEmptySlot();
        if (slot == -1) return;

        _slots[slot]                     = target;
        _slotRbs[slot]                   = rb;
        _slotData[slot]                  = target.GetComponent<WorldPickupHeld>();
        _slotOriginalGravity[slot]       = true;
        _slotOriginalInterpolation[slot] = rb.interpolation;
        _slotOriginalLayer[slot]         = target.layer;

        rb.interpolation = RigidbodyInterpolation.Interpolate;
        target.transform.SetParent(holdPoint);
        target.SetActive(true);

        if (heldLayer != 0)
            SetLayerRecursive(target, LayerMaskToIndex(heldLayer));

        GetIconTrigger(target)?.SetInUse(true);

        _heldCount++;
        _activeSlot       = slot;
        CurrentHeldObject = target;
        _slotData[slot]?.OnPickedUp();

        StartTransition(PickupCoroutine(slot, fromExamineDuration, fromExamineCurve));
    }

    // ─────────────────────────────────────────────────────────────────────
    // TRANSITIONS
    // ─────────────────────────────────────────────────────────────────────

    private void StartTransition(IEnumerator routine)
    {
        StopActiveTransition();
        _isTransitioning  = true;
        _activeTransition = StartCoroutine(routine);
    }

    private void StopActiveTransition()
    {
        if (_activeTransition != null) { StopCoroutine(_activeTransition); _activeTransition = null; }
        _isTransitioning = false;
    }

    private IEnumerator PickupCoroutine(int slot, float duration, AnimationCurve curve)
    {
        var obj  = _slots[slot];
        var data = _slotData[slot];

        Vector3    startPos = obj.transform.localPosition;
        Quaternion startRot = obj.transform.localRotation;
        Vector3    endPos   = data != null ? data.HoldOffset : Vector3.zero;
        Quaternion endRot   = data != null ? Quaternion.Euler(data.HoldRotationEuler) : Quaternion.identity;

        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t  = curve.Evaluate(Mathf.Clamp01(elapsed / duration));
            obj.transform.localPosition = Vector3.Lerp(startPos, endPos, t);
            obj.transform.localRotation = Quaternion.Slerp(startRot, endRot, t);
            yield return null;
        }

        obj.transform.localPosition = endPos;
        obj.transform.localRotation = endRot;
        _isTransitioning  = false;
        _activeTransition = null;
    }

    private IEnumerator ToExamineCoroutine(GameObject target)
    {
        Vector3    startPos = target.transform.localPosition;
        Quaternion startRot = target.transform.localRotation;

        float elapsed = 0f;
        while (elapsed < toExamineDuration)
        {
            elapsed += Time.deltaTime;
            float t  = toExamineCurve.Evaluate(Mathf.Clamp01(elapsed / toExamineDuration));
            target.transform.localPosition = Vector3.Lerp(startPos, Vector3.zero, t);
            target.transform.localRotation = Quaternion.Slerp(startRot, Quaternion.identity, t);
            yield return null;
        }

        _isTransitioning  = false;
        _activeTransition = null;
        HandOffToExamine(target);
    }

    // ─────────────────────────────────────────────────────────────────────
    // HELPERS
    // ─────────────────────────────────────────────────────────────────────

    private void InitSlots()
    {
        _slots                      = new GameObject[maxSlots];
        _slotRbs                    = new Rigidbody[maxSlots];
        _slotData                   = new WorldPickupHeld[maxSlots];
        _slotOriginalGravity        = new bool[maxSlots];
        _slotOriginalInterpolation  = new RigidbodyInterpolation[maxSlots];
        _slotOriginalLayer          = new int[maxSlots];
    }

    private void ReleaseSlot(int slot)
    {
        var obj = _slots[slot];
        var rb  = _slotRbs[slot];

        obj.transform.SetParent(null);
        obj.SetActive(true);

        rb.isKinematic     = false;
        rb.useGravity      = _slotOriginalGravity[slot];
        rb.interpolation   = _slotOriginalInterpolation[slot];
        rb.linearVelocity  = Vector3.zero;
        rb.angularVelocity = Vector3.zero;

        SetLayerRecursive(obj, _slotOriginalLayer[slot]);
        GetIconTrigger(obj)?.SetInUse(false);
        _slotData[slot]?.OnDropped();

        ClearSlot(slot);
    }

    private void ClearSlot(int slot)
    {
        _slots[slot]    = null;
        _slotRbs[slot]  = null;
        _slotData[slot] = null;
        _heldCount      = Mathf.Max(0, _heldCount - 1);

        if (_heldCount == 0)
        {
            CurrentHeldObject = null;
            OnHoldStateChanged?.Invoke(false);
        }
    }

    private void SwitchToNextOccupiedSlot()
    {
        if (_heldCount == 0) { CurrentHeldObject = null; OnSlotChanged?.Invoke(null); return; }

        int next = FindNextOccupiedSlot(_activeSlot, 1);
        if (next != _activeSlot && _slots[next] != null)
        {
            _slots[next].SetActive(true);
            _activeSlot       = next;
            CurrentHeldObject = _slots[next];
        }

        OnSlotChanged?.Invoke(CurrentHeldObject);
    }

    private int FindEmptySlot()
    {
        for (int i = 0; i < _slots.Length; i++)
            if (_slots[i] == null) return i;
        return -1;
    }

    private int FindSlot(GameObject obj)
    {
        for (int i = 0; i < _slots.Length; i++)
            if (_slots[i] == obj) return i;
        return -1;
    }

    private int FindNextOccupiedSlot(int from, int dir)
    {
        for (int i = 1; i < _slots.Length; i++)
        {
            int idx = ((from + dir * i) % _slots.Length + _slots.Length) % _slots.Length;
            if (_slots[idx] != null) return idx;
        }
        return from;
    }

    private static WorldIconTrigger GetIconTrigger(GameObject obj)
        => obj.GetComponent<WorldIconTrigger>() ?? obj.GetComponentInParent<WorldIconTrigger>();

    private Transform GetOrCreateHoldPoint(Transform cam)
    {
        var existing = cam.Find("HoldPoint");
        if (existing != null) return existing;

        var go = new GameObject("HoldPoint");
        go.transform.SetParent(cam);
        go.transform.localPosition = new Vector3(0.25f, -0.25f, 0.5f);
        go.transform.localRotation = Quaternion.identity;
#if UNITY_EDITOR
        Debug.LogWarning("[HeldItemController] No holdPoint assigned — auto-created. Assign it in the inspector.");
#endif
        return go.transform;
    }

    private static int LayerMaskToIndex(LayerMask mask)
    {
        int v = mask.value;
        for (int i = 0; i < 32; i++)
            if ((v & (1 << i)) != 0) return i;
        return 0;
    }

    private void SetLayerRecursive(GameObject obj, int layer)
    {
        obj.layer = layer;
        foreach (Transform child in obj.transform)
            SetLayerRecursive(child.gameObject, layer);
    }

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        if (holdPoint == null) return;
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(holdPoint.position, 0.04f);
        UnityEditor.Handles.Label(holdPoint.position + Vector3.up * 0.06f, "Hold Point");
    }
#endif
}
