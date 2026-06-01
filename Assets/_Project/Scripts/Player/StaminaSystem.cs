using UnityEngine;
using System;

public class StaminaSystem : MonoBehaviour
{
    // ── Phasmophobia-accurate values ──────────────────────────────────────
    // Max sprint = 3 seconds of continuous running.
    // Drain to zero = 5-second exhaustion lockout before regen can begin.
    // Stop early = short 0.5s delay then fast regen (~1.5s to refill).
    // ---------------------------------------------------------------------

    [Header("Stamina Settings")]
    [SerializeField] private float maxStamina         = 3f;    // seconds of sprint time
    [SerializeField] private float sprintDrainRate    = 1f;    // 1 unit/sec = empties in 3s

    [Header("Regeneration")]
    [SerializeField] private float staminaRegenRate   = 2f;    // refills in ~1.5s if stopped early
    [SerializeField] private float regenDelayNormal   = 0.5f;  // short pause if you stopped before zero
    [SerializeField] private float regenDelayExhausted = 5f;   // brutal 5s lockout if you drained fully

    [Header("Thresholds")]
    [SerializeField] private float lowStaminaThreshold = 1f;   // ~33% — trigger audio cue

    [Header("UI (Optional)")]
    [SerializeField] private UnityEngine.UI.Slider staminaBar;
    [SerializeField] private bool hideWhenFull = true;
    [SerializeField] private CanvasGroup staminaBarCanvasGroup;

    // Events
    public event Action<float> OnStaminaChanged;
    public event Action OnStaminaDepleted;      // hit zero — fire heavy breathing, lockout
    public event Action OnStaminaLow;           // under 1s left — warning cue
    public event Action OnStaminaRecovered;     // back above low threshold

    // State
    private float currentStamina;
    private float lastStamina;   // previous frame value — used to detect drain vs regen
    private float regenTimer;
    private bool  isExhausted;   // triggered the full-drain lockout
    private bool  isLowStamina;

    // References
    private FirstPersonController controller;

    // Properties
    public float CurrentStamina    => currentStamina;
    public float MaxStamina        => maxStamina;
    public float StaminaPercentage => currentStamina / maxStamina;
    public bool  IsExhausted       => isExhausted;
    public bool  IsLowStamina      => isLowStamina;

    private void Awake()
    {
        controller = GetComponent<FirstPersonController>();

        if (controller == null)
        {
            Debug.LogError("StaminaSystem requires FirstPersonController!");
            enabled = false;
            return;
        }

        controller.OnPlayerJump  += OnPlayerJump;
        controller.OnSprintToggle += OnSprintToggled;

        currentStamina = maxStamina;
        lastStamina    = maxStamina;
        UpdateUI();
    }

    private void OnDestroy()
    {
        if (controller == null) return;
        controller.OnPlayerJump   -= OnPlayerJump;
        controller.OnSprintToggle -= OnSprintToggled;
    }

    private void Update()
    {
        FirstPersonController.ControllerState state = controller.State;

        HandleStaminaDrain(state);
        HandleStaminaRegen(state);
        CheckStaminaThresholds();
        UpdateUI();
    }

    // ── Drain ─────────────────────────────────────────────────────────────

    private void HandleStaminaDrain(FirstPersonController.ControllerState state)
    {
        if (!state.IsSprinting || currentStamina <= 0f) return;

        currentStamina -= sprintDrainRate * Time.deltaTime;
        currentStamina  = Mathf.Max(0f, currentStamina);
        OnStaminaChanged?.Invoke(currentStamina);

        if (currentStamina <= 0f)
        {
            // Drained fully — apply the brutal 5s lockout
            regenTimer = regenDelayExhausted;
            controller.SetSprintEnabled(false);
        }
        else
        {
            // Still sprinting — keep resetting the short regen delay
            regenTimer = regenDelayNormal;
        }
    }

    // ── Regen ─────────────────────────────────────────────────────────────

    private void HandleStaminaRegen(FirstPersonController.ControllerState state)
    {
        if (state.IsSprinting || currentStamina >= maxStamina) return;

        if (regenTimer > 0f)
        {
            regenTimer -= Time.deltaTime;
            return;
        }

        currentStamina += staminaRegenRate * Time.deltaTime;
        currentStamina  = Mathf.Min(maxStamina, currentStamina);
        OnStaminaChanged?.Invoke(currentStamina);

        // Re-enable sprint only once fully recharged — just like Phasmophobia
        if (currentStamina >= maxStamina)
        {
            isExhausted = false;
            controller.SetSprintEnabled(true);
        }
    }

    // ── Thresholds ────────────────────────────────────────────────────────

    private void CheckStaminaThresholds()
    {
        bool isDraining   = currentStamina < lastStamina;
        bool newExhausted = currentStamina <= 0f;
        bool newLow       = currentStamina <= lowStaminaThreshold && !newExhausted;

        if (newExhausted && !isExhausted)
        {
            isExhausted = true;
            OnStaminaDepleted?.Invoke();
        }

        // One-way door — only fire OnStaminaLow while stamina is actively draining
        if (newLow && !isLowStamina && isDraining)
        {
            isLowStamina = true;
            OnStaminaLow?.Invoke();
        }
        else if (!newLow && isLowStamina)
        {
            isLowStamina = false;
            OnStaminaRecovered?.Invoke();
        }

        lastStamina = currentStamina;
    }

    // ── UI ────────────────────────────────────────────────────────────────

    private void UpdateUI()
    {
        if (staminaBar != null)
            staminaBar.value = StaminaPercentage;

        if (staminaBarCanvasGroup != null && hideWhenFull)
        {
            float targetAlpha = currentStamina >= maxStamina ? 0f : 1f;
            staminaBarCanvasGroup.alpha = Mathf.Lerp(staminaBarCanvasGroup.alpha, targetAlpha, Time.deltaTime * 5f);
        }
    }

    // ── Event Handlers ────────────────────────────────────────────────────

    private void OnPlayerJump(FirstPersonController.ControllerState state)
    {
        // No stamina cost for jumping — matches Phasmophobia behaviour
    }

    private void OnSprintToggled(bool sprinting)
    {
        // If player releases sprint before draining fully, set the short regen delay
        if (!sprinting && currentStamina > 0f)
            regenTimer = regenDelayNormal;
    }

    // ── Public API ────────────────────────────────────────────────────────

    public void SetStamina(float amount)
    {
        currentStamina = Mathf.Clamp(amount, 0f, maxStamina);
        OnStaminaChanged?.Invoke(currentStamina);
    }

    public void RefillStamina()
    {
        SetStamina(maxStamina);
        isExhausted  = false;
        regenTimer   = 0f;
        controller.SetSprintEnabled(true);
    }

    public void AddStamina(float amount)  => SetStamina(currentStamina + amount);
    public void DrainStamina(float amount) { SetStamina(currentStamina - amount); regenTimer = regenDelayNormal; }

    public void SetStaminaDrainRate(float rate) => sprintDrainRate  = Mathf.Max(0f, rate);
    public void SetStaminaRegenRate(float rate) => staminaRegenRate = Mathf.Max(0f, rate);
}
