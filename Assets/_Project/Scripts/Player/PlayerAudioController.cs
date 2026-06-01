using System.Collections;
using UnityEngine;
using LazyCat.AudioSystem;

// ============================================================
//  SETUP GUIDE
// ============================================================
//
//  STEP 1 — Create SurfaceProfile assets
//  --------------------------------------
//  Right-click in Project window → Create → Surface Profile
//  Make one for each surface type you need, e.g:
//    - WoodProfile  /  MetalProfile  /  GrassProfile
//  Fill in the audio key strings matching your AudioLibrary.
//
//  STEP 2 — Tag your 3D objects
//  -----------------------------
//  Select any floor/prop mesh → Add Component → SurfaceTag
//  Drag the matching SurfaceProfile into the slot.
//  Works on stacked objects too — the deepest tagged collider wins.
//
//  STEP 3 — Map terrain layers (if using Unity Terrain)
//  -----------------------------------------------------
//  Inspector → Terrain Surface Mapping → click +
//    Terrain Layer Name  →  exact TerrainLayer asset name (case-sensitive)
//    Profile             →  matching SurfaceProfile
//  If a terrain layer has no mapping, that layer plays silence (intentional).
//
//  STEP 4 — Wire Inspector fields
//  --------------------------------
//  Audio Library  →  your AudioLibrary asset
//  Audio Root     →  leave empty (defaults to player transform)
//
//  NOTE: defaultSurface is gone. No tag + no terrain mapping = silence.
//
//  STEP 5 — Footstep timing
//  -------------------------
//  Walk / Sprint / Crouch intervals control steps-per-second.
//  Slopes are handled automatically — no spam on slides.
//
// ============================================================

[RequireComponent(typeof(FirstPersonController))]
public class PlayerAudioController : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private AudioLibrary library;
    [SerializeField] private Transform audioRoot;

    [Header("Terrain Surface Mapping")]
    [SerializeField] private TerrainLayerProfile[] terrainLayerProfiles;

    [Header("Footstep Timing")]
    [SerializeField] private float walkInterval = 0.5f;
    [SerializeField] private float sprintInterval = 0.3f;
    [SerializeField] private float crouchInterval = 0.7f;

    [Header("Slope Protection")]
    [Tooltip("Minimum horizontal speed required to fire a footstep. Prevents spam while sliding down slopes.")]
    [SerializeField] private float minHorizontalSpeed = 0.5f;

    [Header("Breathing")]
    [SerializeField] private float breathingFadeSpeed = 2f;
    [SerializeField] private float breathingVolumeLow = 0.4f;
    [SerializeField] private float breathingVolumeExhausted = 1f;
    [SerializeField] private float breathingRecoveryDuration = 3f;

    // ── Inner types ───────────────────────────────────────────────────────

    [System.Serializable]
    public class TerrainLayerProfile
    {
        [Tooltip("Must match the TerrainLayer asset name exactly (case-sensitive).")]
        public string terrainLayerName;
        public SurfaceProfile profile;
    }

    // Resolved surface result — knows whether it came from a tag or terrain
    private enum SurfaceSource { None, Tag, Terrain }
    private struct SurfaceResult
    {
        public SurfaceProfile profile;
        public SurfaceSource source;
        public static readonly SurfaceResult None = new SurfaceResult { profile = null, source = SurfaceSource.None };
    }

    // ── Private state ─────────────────────────────────────────────────────

    private FirstPersonController _controller;
    private StaminaSystem _stamina;
    private Terrain _terrain;

    // Surface crossfade
    private SurfaceProfile _currentSurface;
    private SurfaceProfile _previousSurface;
    private float _surfaceBlend = 1f;
    private const float SurfaceBlendSpeed = 3f;

    // Footstep
    private float _footstepTimer;
    private bool _wasMoving;
    private bool _leftFoot;

    // Breathing
    private AudioHandle _breathingHandle;
    private float _breathingTargetVolume;
    private float _breathingCurrentVolume;
    private float _recoveryTimer;
    private bool _isLowStamina;
    private bool _isExhausted;

    // ═══════════════════════════════════════
    // LIFECYCLE
    // ═══════════════════════════════════════

    private void Awake()
    {
        _controller = GetComponent<FirstPersonController>();
        _stamina = GetComponent<StaminaSystem>();

        if (audioRoot == null) audioRoot = transform;

        ResolveTerrain();

        var initial = ResolveSurface();
        _currentSurface = initial.profile;
        _previousSurface = _currentSurface;
        _surfaceBlend = 1f;

        _controller.OnPlayerJump += HandleJump;
        _controller.OnLand += HandleLand;

        if (_stamina != null)
        {
            _stamina.OnStaminaLow += OnStaminaLow;
            _stamina.OnStaminaDepleted += OnStaminaExhausted;
            _stamina.OnStaminaRecovered += OnStaminaRecovered;
        }
    }

    private void OnDestroy()
    {
        _controller.OnPlayerJump -= HandleJump;
        _controller.OnLand -= HandleLand;

        if (_stamina != null)
        {
            _stamina.OnStaminaLow -= OnStaminaLow;
            _stamina.OnStaminaDepleted -= OnStaminaExhausted;
            _stamina.OnStaminaRecovered -= OnStaminaRecovered;
        }
    }

    private void Update()
    {
        UpdateSurface();
        UpdateFootsteps();
        UpdateBreathing();
    }

    public void ResolveTerrain()
    {
        _terrain = GetClosestTerrain(transform.position);
    }

    // ═══════════════════════════════════════
    // SURFACE DETECTION  (single source of truth)
    // ═══════════════════════════════════════

    /// <summary>
    /// The one place that decides what surface the player is on.
    /// Priority: SurfaceTag (any depth) > Terrain layer mapping > null (silence).
    /// </summary>
    private SurfaceResult ResolveSurface()
    {
        if (Physics.Raycast(transform.position, Vector3.down, out RaycastHit hit, 2f))
        {
            // 1. if top surface has tag → use it
            if (hit.collider.TryGetComponent(out SurfaceTag tag) && tag.profile != null)
            {
                return new SurfaceResult { profile = tag.profile, source = SurfaceSource.Tag };
            }

            // 2. if it's terrain → sample terrain
            if (_terrain != null && hit.collider.GetComponent<Terrain>() != null)
            {
                var terrainProfile = SampleTerrainDominant(transform.position);
                if (terrainProfile != null)
                    return new SurfaceResult { profile = terrainProfile, source = SurfaceSource.Terrain };
            }
        }

        return SurfaceResult.None;
    }

    private void UpdateSurface()
    {
        var result = ResolveSurface();

        if (result.profile != _currentSurface)
        {
            _previousSurface = _currentSurface;
            _currentSurface = result.profile;
            _surfaceBlend = 0f;
        }

        _surfaceBlend = Mathf.MoveTowards(_surfaceBlend, 1f, SurfaceBlendSpeed * Time.deltaTime);
    }

    // ═══════════════════════════════════════
    // FOOTSTEPS
    // ═══════════════════════════════════════

    private void UpdateFootsteps()
    {
        var state = _controller.State;

        // Horizontal speed check — prevents slope-sliding spam.
        // CharacterController reports IsGrounded=true on slopes even while sliding,
        // so we measure horizontal movement separately.
        var velocity = _controller.Velocity;
        var horizontal = new Vector3(velocity.x, 0f, velocity.z);
        bool isMoving = state.IsGrounded && horizontal.magnitude >= minHorizontalSpeed;

        float interval = state.IsSprinting ? sprintInterval
                       : state.IsCrouching ? crouchInterval
                       : walkInterval;

        if (!isMoving)
        {
            _footstepTimer = 0f;
            _wasMoving = false;
            return;
        }

        if (!_wasMoving)
        {
            // First frame of movement — fire immediately, no waiting for timer
            PlayFootstep(state);
            _footstepTimer = 0f;
            _wasMoving = true;
            return;
        }

        _footstepTimer += Time.deltaTime;
        if (_footstepTimer >= interval)
        {
            _footstepTimer = 0f;
            PlayFootstep(state);
        }
    }

    private void PlayFootstep(FirstPersonController.ControllerState state)
    {
        // Surface is already resolved every frame by UpdateSurface().
        // We just need to know: tag path or terrain blend path?
        var result = ResolveSurface();

        if (result.source == SurfaceSource.Terrain)
        {
            PlayBlendedTerrainFootstep(state);
            return;
        }

        // Tag path (or silence if result.profile == null)
        if (result.profile == null || result.profile.footstepKeys == null || result.profile.footstepKeys.Length == 0)
            return;

        float volume, pitch;
        BuildAudioParams(state, out volume, out pitch);

        // Crossfade: fade out previous surface, fade in current
        if (_surfaceBlend < 1f && _previousSurface?.footstepKeys?.Length > 0)
        {
            string prevKey = _previousSurface.GetRandom(_previousSurface.footstepKeys);
            if (!string.IsNullOrEmpty(prevKey))
            {
                var prevHandle = library.Play(prevKey, audioRoot.position);
                if (prevHandle.IsValid)
                {
                    prevHandle.SetVolume(volume * (1f - _surfaceBlend));
                    prevHandle.SetPitch(pitch);
                }
            }
        }

        string key = result.profile.GetRandom(result.profile.footstepKeys);
        if (string.IsNullOrEmpty(key)) return;

        var handle = library.Play(key, audioRoot.position);
        if (handle.IsValid)
        {
            handle.SetVolume(volume * _surfaceBlend);
            handle.SetPitch(pitch);
        }
    }

    // ── Shared audio param builder ────────────────────────────────────────

    private void BuildAudioParams(FirstPersonController.ControllerState state, out float volume, out float pitch)
    {
        float speed = state.CurrentSpeed;

        // Volume: speed-scaled + vertical impact boost
        float impact = Mathf.Abs(_controller.Velocity.y);
        volume = Mathf.Lerp(0.4f, 1f, Mathf.InverseLerp(0f, 6f, speed));
        volume *= Mathf.Lerp(1f, 1.3f, Mathf.Clamp01(impact / 10f));
        volume *= Random.Range(0.95f, 1.05f);

        // Pitch: subtle L/R alternation + tiny jitter only — no speed scaling
        _leftFoot = !_leftFoot;
        pitch = _leftFoot ? 0.985f : 1.015f;
        pitch *= Random.Range(0.98f, 1.02f);

        if (state.IsCrouching) { volume *= 0.5f; pitch *= 0.9f; }
    }

    // ═══════════════════════════════════════
    // TERRAIN BLEND FOOTSTEP
    // ═══════════════════════════════════════

    private void PlayBlendedTerrainFootstep(FirstPersonController.ControllerState state)
    {
        if (_terrain == null) return;

        TerrainData data = _terrain.terrainData;
        Vector3 terrainPos = transform.position - _terrain.transform.position;

        int mapX = Mathf.Clamp((int)((terrainPos.x / data.size.x) * data.alphamapWidth), 0, data.alphamapWidth - 1);
        int mapZ = Mathf.Clamp((int)((terrainPos.z / data.size.z) * data.alphamapHeight), 0, data.alphamapHeight - 1);

        float[,,] splat = data.GetAlphamaps(mapX, mapZ, 1, 1);

        float volume, pitch;
        BuildAudioParams(state, out volume, out pitch);

        for (int i = 0; i < splat.GetLength(2); i++)
        {
            float weight = splat[0, 0, i];
            if (weight < 0.2f) continue;

            // Probabilistic cull — dominant layers more likely, weak ones less
            if (Random.value > weight) continue;

            var profile = FindProfileForLayer(data.terrainLayers[i].name);
            if (profile == null || profile.footstepKeys.Length == 0) continue;

            string key = profile.GetRandom(profile.footstepKeys);
            if (string.IsNullOrEmpty(key)) continue;

            // Weight scales volume for this layer — louder when dominant
            float layerVolume = volume * weight;
            float delay = Random.Range(0f, 0.02f);
            StartCoroutine(PlayDelayed(key, layerVolume, pitch, delay));
        }
    }

    private IEnumerator PlayDelayed(string key, float volume, float pitch, float delay)
    {
        if (delay > 0f) yield return new WaitForSeconds(delay);
        var handle = library.Play(key, audioRoot.position);
        if (handle.IsValid)
        {
            handle.SetVolume(volume);
            handle.SetPitch(pitch);
        }
    }

    // ═══════════════════════════════════════
    // TERRAIN SAMPLING
    // ═══════════════════════════════════════

    /// <summary>Returns the profile for the dominant terrain layer at position, or null if unmapped.</summary>
    private SurfaceProfile SampleTerrainDominant(Vector3 position)
    {
        TerrainData data = _terrain.terrainData;
        Vector3 terrainPos = position - _terrain.transform.position;

        int mapX = Mathf.Clamp((int)((terrainPos.x / data.size.x) * data.alphamapWidth), 0, data.alphamapWidth - 1);
        int mapZ = Mathf.Clamp((int)((terrainPos.z / data.size.z) * data.alphamapHeight), 0, data.alphamapHeight - 1);

        float[,,] splat = data.GetAlphamaps(mapX, mapZ, 1, 1);
        int best = 0;
        float bestVal = 0f;

        for (int i = 0; i < splat.GetLength(2); i++)
            if (splat[0, 0, i] > bestVal) { bestVal = splat[0, 0, i]; best = i; }

        if (best < data.terrainLayers.Length)
        {
            string layerName = data.terrainLayers[best].name;
            var profile = FindProfileForLayer(layerName);
            string pName = profile != null ? profile.name : "NULL - check Terrain Surface Mapping names!";            return profile;
        }
        return null;
    }

    private SurfaceProfile FindProfileForLayer(string layerName)
    {
        if (terrainLayerProfiles == null) return null;
        foreach (var entry in terrainLayerProfiles)
            if (entry.terrainLayerName == layerName) return entry.profile;
        return null;
    }

    private static Terrain GetClosestTerrain(Vector3 position)
    {
        Terrain closest = null;
        float best = float.MaxValue;
        foreach (Terrain t in Terrain.activeTerrains)
        {
            float d = Vector3.Distance(t.transform.position, position);
            if (d < best) { best = d; closest = t; }
        }
        return closest;
    }

    // ═══════════════════════════════════════
    // JUMP / LAND
    // ═══════════════════════════════════════

    private void HandleJump(FirstPersonController.ControllerState state)
    {
        if (_currentSurface == null) return;
        string key = _currentSurface.GetRandom(_currentSurface.jumpKeys);
        if (!string.IsNullOrEmpty(key)) library.Play(key, audioRoot.position);
    }

    private void HandleLand()
    {
        if (_currentSurface == null) return;
        string key = _currentSurface.GetRandom(_currentSurface.landingKeys);
        if (!string.IsNullOrEmpty(key)) library.Play(key, audioRoot.position);
    }

    // ═══════════════════════════════════════
    // BREATHING
    // ═══════════════════════════════════════

    private void UpdateBreathing()
    {
        if (_isExhausted)
        {
            _breathingTargetVolume = breathingVolumeExhausted;
            _recoveryTimer = breathingRecoveryDuration;
        }
        else if (_isLowStamina)
        {
            _breathingTargetVolume = breathingVolumeLow;
            _recoveryTimer = breathingRecoveryDuration;
        }
        else if (_recoveryTimer > 0f)
        {
            _recoveryTimer -= Time.deltaTime;
            float fade = Mathf.Clamp01(_recoveryTimer / breathingRecoveryDuration);
            _breathingTargetVolume = Mathf.Lerp(0f, breathingVolumeLow, fade);
        }
        else
        {
            _breathingTargetVolume = 0f;
        }

        _breathingCurrentVolume = Mathf.MoveTowards(
            _breathingCurrentVolume,
            _breathingTargetVolume,
            breathingFadeSpeed * Time.deltaTime
        );

        if (_breathingCurrentVolume > 0.01f)
        {
            if (_breathingHandle == null || !_breathingHandle.IsValid)
                _breathingHandle = library.Play("player_breathing", audioRoot);

            if (_breathingHandle.IsValid)
                _breathingHandle.SetVolume(_breathingCurrentVolume);
        }
        else if (_breathingHandle != null && _breathingHandle.IsValid)
        {
            library.Stop("player_breathing", _breathingHandle);
            _breathingHandle = null;
        }
    }

    private void OnStaminaLow() { _isLowStamina = true; _isExhausted = false; }
    private void OnStaminaExhausted() { _isExhausted = true; _isLowStamina = false; }
    private void OnStaminaRecovered() { _isLowStamina = false; _isExhausted = false; _recoveryTimer = breathingRecoveryDuration; }
}