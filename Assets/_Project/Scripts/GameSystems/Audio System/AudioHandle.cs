using System;
using UnityEngine;

namespace LazyCat.AudioSystem
{
    /// <summary>
    /// Returned to the caller on every Play* call. Provides full runtime control
    /// of a single active sound with zero MonoBehaviour dependency.
    ///
    /// Fades are time-based and ticked internally by AudioManager.Update —
    /// no coroutines, no StartCoroutine bridges, no IEnumerator allocations.
    ///
    /// Design note: AudioHandle is a class (not struct) so callers hold a stable
    /// reference after Play() returns. AudioManager owns the list; callers own handles.
    /// </summary>
    public sealed class AudioHandle
    {
        // ── Sentinel ──────────────────────────────────────────────────────────
        public static readonly AudioHandle Invalid = new AudioHandle();

        // ── Public state ──────────────────────────────────────────────────────

        /// <summary>True once the sound has finished or been stopped.</summary>
        public bool IsComplete  { get; private set; }

        /// <summary>False for Invalid handles or after Stop().</summary>
        public bool IsValid     => !IsComplete && _source != null;

        public bool IsLooping   { get; internal set; }
        public bool IsPaused    { get; private set; }

        // ── Internal ──────────────────────────────────────────────────────────

        internal AudioSource Source => _source;

        private AudioSource  _source;
        private Transform    _followTarget;     // non-null = attached mode
        private float        _baseVolume;       // volume set at play time (fade multiplies on top)

        // Fade state — ticked in Tick(), no coroutine needed
        private bool  _fading;
        private float _fadeFrom;
        private float _fadeTo;
        private float _fadeDuration;
        private float _fadeElapsed;
        private bool  _stopAfterFade;

        // Callback fired on natural completion or Stop()
        private Action<AudioHandle> _onComplete;

        // ── Constructors ──────────────────────────────────────────────────────

        private AudioHandle() { IsComplete = true; }  // Invalid sentinel

        internal AudioHandle(AudioSource source, float baseVolume, Transform followTarget = null)
        {
            _source       = source;
            _baseVolume   = Mathf.Clamp01(baseVolume);
            _followTarget = followTarget;
            IsComplete    = false;
        }

        // ══════════════════════════ Public Control API ════════════════════════

        /// <summary>Instantly set volume (0–1). Resets any active fade.</summary>
        public void SetVolume(float volume)
        {
            if (!IsValid) return;
            _fading     = false;
            _baseVolume = Mathf.Clamp01(volume);
            _source.volume = _baseVolume;
        }

        public void SetPitch(float pitch)
        {
            if (!IsValid) return;
            _source.pitch = pitch;
        }

        public void Pause()
        {
            if (!IsValid || IsPaused) return;
            IsPaused = true;
            _source.Pause();
        }

        public void Resume()
        {
            if (!IsValid || !IsPaused) return;
            IsPaused = false;
            _source.UnPause();
        }

        public void Stop()
        {
            if (!IsValid) return;
            Complete();
        }

        /// <summary>
        /// Fade volume from current to target over seconds.
        /// Non-allocating — updates are ticked by AudioManager.Update.
        /// </summary>
        public void FadeTo(float targetVolume, float duration)
        {
            if (!IsValid) return;
            _fading       = true;
            _fadeFrom     = _source.volume;
            _fadeTo       = Mathf.Clamp01(targetVolume);
            _fadeDuration = Mathf.Max(duration, 0.001f);
            _fadeElapsed  = 0f;
            _stopAfterFade = false;
        }

        /// <summary>Fade to silence then stop and return source to pool.</summary>
        public void FadeOutAndStop(float duration)
        {
            if (!IsValid) return;
            _fading        = true;
            _fadeFrom      = _source.volume;
            _fadeTo        = 0f;
            _fadeDuration  = Mathf.Max(duration, 0.001f);
            _fadeElapsed   = 0f;
            _stopAfterFade = true;
        }

        /// <summary>Register a callback for when this sound completes or is stopped.</summary>
        public void OnComplete(Action<AudioHandle> callback) => _onComplete = callback;

        // ══════════════════════════ Internal Tick ════════════════════════════

        /// <summary>
        /// Called every frame by AudioManager.
        /// Returns true if the handle is still alive, false if it should be reclaimed.
        /// </summary>
        internal bool Tick(float dt)
        {
            if (IsComplete) return false;

            // Follow moving target
            if (_followTarget != null && _source != null)
                _source.transform.position = _followTarget.position;

            // Fade tick
            if (_fading)
            {
                _fadeElapsed += dt;
                float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(_fadeElapsed / _fadeDuration));
                if (_source != null) _source.volume = Mathf.Lerp(_fadeFrom, _fadeTo, t);

                if (_fadeElapsed >= _fadeDuration)
                {
                    _fading = false;
                    if (_stopAfterFade) { Complete(); return false; }
                }
            }

            // Natural end detection — only for non-looping, non-paused sources
            if (!IsLooping && !IsPaused && _source != null && !_source.isPlaying)
            {
                Complete();
                return false;
            }

            return true;
        }

        internal void ForceStop()
        {
            if (_source != null) _source.Stop();
            IsComplete = true;
        }

        private void Complete()
        {
            if (_source != null) _source.Stop();
            IsComplete = true;
            _onComplete?.Invoke(this);
        }
    }
}
