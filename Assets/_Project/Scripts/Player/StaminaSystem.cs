using UnityEngine;
using UnityEngine.UI;
using System;

public class StaminaSystem : MonoBehaviour
{
    [Header("Stamina Settings")]
    [SerializeField] private float maxStamina = 100f;
    [SerializeField] private float currentStamina = 100f;
    
    [Header("Depletion")]
    [SerializeField] private float sprintDrainRate = 10f;
    [SerializeField] private float jumpStaminaCost = 15f;
    
    [Header("Regeneration")]
    [SerializeField] private float staminaRegenRate = 20f;
    [SerializeField] private float regenDelay = 1f; // Delay before stamina starts regenerating
    
    [Header("Thresholds")]
    [SerializeField] private float lowStaminaThreshold = 25f; // When to trigger low stamina effects
    [SerializeField] private float exhaustedThreshold = 5f; // Can't sprint below this
    
    [Header("Effects When Low Stamina")]
    [SerializeField] private bool slowMovementWhenExhausted = true;
    
    [Header("UI (Optional)")]
    [SerializeField] private Slider staminaBar;
    [SerializeField] private bool hideWhenFull = true;
    [SerializeField] private CanvasGroup staminaBarCanvasGroup;
    
    // Events
    public event Action<float> OnStaminaChanged; // Current stamina
    public event Action OnStaminaDepleted;
    public event Action OnStaminaLow;
    public event Action OnStaminaRecovered;
    
    // State
    private bool isExhausted;
    private bool isLowStamina;
    private float regenTimer;
    private bool isSprinting;
    
    // References
    private FirstPersonController controller;
    
    // Properties
    public float CurrentStamina => currentStamina;
    public float MaxStamina => maxStamina;
    public float StaminaPercentage => currentStamina / maxStamina;
    public bool IsExhausted => isExhausted;
    public bool IsLowStamina => isLowStamina;
    
    private void Awake()
    {
        controller = GetComponent<FirstPersonController>();
        
        if (controller == null)
        {
            Debug.LogError("StaminaSystem requires FirstPersonController component!");
            enabled = false;
            return;
        }
        
        // Subscribe to controller events
        controller.OnPlayerJump += OnPlayerJump;
        controller.OnSprintToggle += OnSprintToggled;
        
        currentStamina = maxStamina;
        UpdateUI();
    }
    
    private void OnDestroy()
    {
        if (controller != null)
        {
            controller.OnPlayerJump -= OnPlayerJump;
            controller.OnSprintToggle -= OnSprintToggled;
        }
    }
    
    private void Update()
    {
        HandleStaminaDrain();
        HandleStaminaRegen();
        CheckStaminaThresholds();
        UpdateUI();
    }
    
    private void HandleStaminaDrain()
    {
        // Drain stamina while sprinting
        if (isSprinting && currentStamina > 0f)
        {
            currentStamina -= sprintDrainRate * Time.deltaTime;
            currentStamina = Mathf.Max(0f, currentStamina);
            regenTimer = regenDelay; // Reset regen timer
            
            OnStaminaChanged?.Invoke(currentStamina);
            
            // Stop sprinting if exhausted
            if (currentStamina <= exhaustedThreshold)
            {
                controller.SetSprintEnabled(false);
            }
        }
    }
    
    private void HandleStaminaRegen()
    {
        // Only regen if not sprinting and after delay
        if (!isSprinting && currentStamina < maxStamina)
        {
            if (regenTimer > 0f)
            {
                regenTimer -= Time.deltaTime;
            }
            else
            {
                currentStamina += staminaRegenRate * Time.deltaTime;
                currentStamina = Mathf.Min(maxStamina, currentStamina);
                OnStaminaChanged?.Invoke(currentStamina);
                
                // Re-enable sprinting once stamina is above exhausted threshold
                if (currentStamina > exhaustedThreshold)
                {
                    controller.SetSprintEnabled(true);
                }
            }
        }
    }
    
    private void CheckStaminaThresholds()
    {
        // Check exhausted state
        bool wasExhausted = isExhausted;
        isExhausted = currentStamina <= exhaustedThreshold;
        
        if (isExhausted && !wasExhausted)
        {
            OnStaminaDepleted?.Invoke();
            
            // Optional: slow down movement when exhausted
            if (slowMovementWhenExhausted)
            {
                // This would require adding a speed multiplier to the controller
                // For now, just disable sprinting
            }
        }
        
        // Check low stamina state
        bool wasLowStamina = isLowStamina;
        isLowStamina = currentStamina <= lowStaminaThreshold && currentStamina > exhaustedThreshold;
        
        if (isLowStamina && !wasLowStamina)
        {
            OnStaminaLow?.Invoke();
        }
        else if (!isLowStamina && wasLowStamina && currentStamina > lowStaminaThreshold)
        {
            OnStaminaRecovered?.Invoke();
        }
    }
    
    private void UpdateUI()
    {
        if (staminaBar != null)
        {
            staminaBar.value = StaminaPercentage;
        }
        
        if (staminaBarCanvasGroup != null && hideWhenFull)
        {
            // Fade in/out based on stamina
            float targetAlpha = (currentStamina >= maxStamina) ? 0f : 1f;
            staminaBarCanvasGroup.alpha = Mathf.Lerp(staminaBarCanvasGroup.alpha, targetAlpha, Time.deltaTime * 5f);
        }
    }
    
    private void OnPlayerJump()
    {
        // Consume stamina on jump
        if (currentStamina >= jumpStaminaCost)
        {
            currentStamina -= jumpStaminaCost;
            regenTimer = regenDelay;
            OnStaminaChanged?.Invoke(currentStamina);
        }
    }
    
    private void OnSprintToggled(bool sprinting)
    {
        isSprinting = sprinting;
    }
    
    // Public methods for external control
    public void SetStamina(float amount)
    {
        currentStamina = Mathf.Clamp(amount, 0f, maxStamina);
        OnStaminaChanged?.Invoke(currentStamina);
    }
    
    public void AddStamina(float amount)
    {
        SetStamina(currentStamina + amount);
    }
    
    public void DrainStamina(float amount)
    {
        SetStamina(currentStamina - amount);
        regenTimer = regenDelay;
    }
    
    public void RefillStamina()
    {
        SetStamina(maxStamina);
    }
    
    public void SetMaxStamina(float amount)
    {
        maxStamina = Mathf.Max(1f, amount);
        currentStamina = Mathf.Min(currentStamina, maxStamina);
        OnStaminaChanged?.Invoke(currentStamina);
    }
    
    public void SetStaminaDrainRate(float rate)
    {
        sprintDrainRate = Mathf.Max(0f, rate);
    }
    
    public void SetStaminaRegenRate(float rate)
    {
        staminaRegenRate = Mathf.Max(0f, rate);
    }
}
