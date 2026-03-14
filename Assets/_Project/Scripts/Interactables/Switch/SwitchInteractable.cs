using UnityEngine;
using UnityEngine.Events;
using System.Collections;
using System.Collections.Generic;

public struct SwitchState
{
    public bool isOn;

    public static SwitchState Default => new SwitchState { isOn = false };
}

public class SwitchInteractable : MonoBehaviour, IInteractable
{
    [Header("Behaviour")]
    [SerializeField] private bool startsOn          = false;
    [SerializeField] private bool oneShot           = false;
    [SerializeField] private float transitionDelay  = 0f;

    [Header("Targets — GameObjects")]
    [SerializeField] private List<GameObject> onObjects  = new List<GameObject>();
    [SerializeField] private List<GameObject> offObjects = new List<GameObject>();

    [Header("Targets — Behaviours")]
    [SerializeField] private List<MonoBehaviour> onBehaviours  = new List<MonoBehaviour>();
    [SerializeField] private List<MonoBehaviour> offBehaviours = new List<MonoBehaviour>();

    [Header("Targets — Lights")]
    [SerializeField] private List<LightTarget> lights = new List<LightTarget>();

    [Header("Targets — Renderers")]
    [SerializeField] private List<RendererTarget> renderers = new List<RendererTarget>();

    [Header("Targets — Animators")]
    [SerializeField] private List<AnimatorTarget> animators = new List<AnimatorTarget>();

    [Header("Targets — Audio")]
    [SerializeField] private List<AudioTarget> audioSources = new List<AudioTarget>();

    [Header("Events")]
    public UnityEvent OnTurnedOn;
    public UnityEvent OnTurnedOff;
    public UnityEvent<bool> OnStateChanged;

    [System.Serializable]
    public class LightTarget
    {
        public Light light;
        public float onIntensity   = 1f;
        public float offIntensity  = 0f;
        public bool  toggleEnabled = false;
    }

    [System.Serializable]
    public class RendererTarget
    {
        public Renderer renderer;
        public int      materialIndex = 0;
        public Material onMaterial;
        public Material offMaterial;
    }

    [System.Serializable]
    public class AnimatorTarget
    {
        public Animator          animator;
        public AnimatorParamMode mode    = AnimatorParamMode.Trigger;
        public string            onParam;
        public string            offParam;
        public int               onIntValue  = 1;
        public int               offIntValue = 0;
    }

    public enum AnimatorParamMode { Trigger, Bool, Integer }

    [System.Serializable]
    public class AudioTarget
    {
        public AudioSource source;
        public bool        playOnTurnOn  = true;
        public bool        stopOnTurnOff = true;
        public bool        loop          = false;
    }

    // MULTIPLAYER: replace with NetworkVariable<SwitchState>
    private SwitchState _state = SwitchState.Default;

    private bool      _spent;
    private bool      _transitioning;
    private Coroutine _transitionRoutine;

    public bool IsOn           => _state.isOn;
    public bool IsTransitioning => _transitioning;

    public string InteractionPrompt => "";
    public bool   CanInteract(InteractionContext ctx) => !_spent && !_transitioning;

    public void OnInteract(InteractionContext ctx)
    {
        if (!CanInteract(ctx)) return;
        Toggle();
    }

    public void OnSecondaryInteract(InteractionContext ctx) { }
    public void OnFocusEnter(InteractionContext ctx)        { }
    public void OnFocusExit(InteractionContext ctx)         { }

    private void Awake()
    {
        ApplyState(new SwitchState { isOn = startsOn }, fireEvents: false);
    }

    public void TurnOn()             => SetState(true);
    public void TurnOff()            => SetState(false);
    public void Toggle()             => SetState(!_state.isOn);

    public void SetState(bool on, bool animate = true)
    {
        if (_state.isOn == on && !_transitioning) return;

        if (transitionDelay > 0f && animate)
        {
            if (_transitioning) return;
            _transitioning     = true;
            _transitionRoutine = StartCoroutine(TransitionRoutine(on));
        }
        else
        {
            CancelTransition();
            RequestStateChange(new SwitchState { isOn = on });
        }
    }

    public void RestoreState(bool on)
    {
        CancelTransition();
        ApplyState(new SwitchState { isOn = on }, fireEvents: false);
    }

    // MULTIPLAYER: [ServerRpc] private void RequestStateChange(SwitchState next) => _netState.Value = next;
    // Subscribe: _netState.OnValueChanged += (_, s) => ApplyState(s, fireEvents: true);
    private void RequestStateChange(SwitchState next) => ApplyState(next, fireEvents: true);

    private void ApplyState(SwitchState next, bool fireEvents)
    {
        _state = next;

        foreach (var go in onObjects)  if (go != null) go.SetActive(next.isOn);
        foreach (var go in offObjects) if (go != null) go.SetActive(!next.isOn);

        foreach (var b in onBehaviours)  if (b != null) b.enabled = next.isOn;
        foreach (var b in offBehaviours) if (b != null) b.enabled = !next.isOn;

        foreach (var lt in lights)
        {
            if (lt.light == null) continue;
            if (lt.toggleEnabled) lt.light.enabled = next.isOn;
            else lt.light.intensity = next.isOn ? lt.onIntensity : lt.offIntensity;
        }

        foreach (var rt in renderers)
        {
            if (rt.renderer == null) continue;
            var mat = next.isOn ? rt.onMaterial : rt.offMaterial;
            if (mat == null) continue;
            var mats = rt.renderer.sharedMaterials;
            if (rt.materialIndex >= 0 && rt.materialIndex < mats.Length)
            {
                mats[rt.materialIndex] = mat;
                rt.renderer.sharedMaterials = mats;
            }
        }

        foreach (var at in animators)
        {
            if (at.animator == null) continue;
            string param = next.isOn ? at.onParam : at.offParam;
            if (string.IsNullOrEmpty(param)) continue;
            switch (at.mode)
            {
                case AnimatorParamMode.Trigger:  at.animator.SetTrigger(param); break;
                case AnimatorParamMode.Bool:     at.animator.SetBool(param, next.isOn); break;
                case AnimatorParamMode.Integer:  at.animator.SetInteger(param, next.isOn ? at.onIntValue : at.offIntValue); break;
            }
        }

        foreach (var at in audioSources)
        {
            if (at.source == null) continue;
            if (next.isOn && at.playOnTurnOn)  { at.source.loop = at.loop; at.source.Play(); }
            else if (!next.isOn && at.stopOnTurnOff) at.source.Stop();
        }

        if (!fireEvents) return;

        if (next.isOn) OnTurnedOn?.Invoke();
        else           OnTurnedOff?.Invoke();
        OnStateChanged?.Invoke(next.isOn);

        if (oneShot) _spent = true;
    }

    private IEnumerator TransitionRoutine(bool targetOn)
    {
        yield return new WaitForSeconds(transitionDelay);
        _transitioning = false;
        RequestStateChange(new SwitchState { isOn = targetOn });
    }

    private void CancelTransition()
    {
        if (_transitionRoutine != null) { StopCoroutine(_transitionRoutine); _transitionRoutine = null; }
        _transitioning = false;
    }

#if UNITY_EDITOR
    [ContextMenu("Turn On")]  private void DebugOn()     => TurnOn();
    [ContextMenu("Turn Off")] private void DebugOff()    => TurnOff();
    [ContextMenu("Toggle")]   private void DebugToggle() => Toggle();

    private void OnDrawGizmosSelected()
    {
        UnityEditor.Handles.color = _state.isOn ? Color.yellow : Color.gray;
        UnityEditor.Handles.DrawWireDisc(transform.position + Vector3.up * 0.05f, Vector3.up, 0.12f);
        UnityEditor.Handles.color = Color.white;
        UnityEditor.Handles.Label(transform.position + Vector3.up * 0.3f,
            $"Switch: {(_state.isOn ? "ON" : "OFF")}{(_transitioning ? " (pending...)" : "")}");

        Gizmos.color = new Color(1f, 1f, 0f, 0.25f);
        foreach (var go in onObjects)  if (go != null) Gizmos.DrawLine(transform.position, go.transform.position);
        Gizmos.color = new Color(0.4f, 0.4f, 0.4f, 0.25f);
        foreach (var go in offObjects) if (go != null) Gizmos.DrawLine(transform.position, go.transform.position);
    }

    private void OnValidate() => transitionDelay = Mathf.Max(0f, transitionDelay);
#endif
}
