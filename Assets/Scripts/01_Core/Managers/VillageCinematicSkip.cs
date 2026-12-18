using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>村庄过场长按跳过：线性填充与回滚、提示显隐及黑幕时序，由过场宿主逐帧驱动。</summary>
internal sealed class VillageCinematicSkip
{
    private const float HoldDuration = 1.5f;
    private const float IdleHideDelay = 3f;
    private const float PromptFadeDuration = .25f;
    private const float BlackoutFadeDuration = .3f;

    private enum Phase
    {
        Idle,
        FadingIn,
        Full,
        FadingOut
    }

    private readonly InputAction skipAction;
    private readonly NativeInteractionPromptView view;
    private float progress;
    private float lastActivity = float.NegativeInfinity;
    private bool wasPressed;
    private Phase phase;
    private float phaseStart;

    internal bool IsBlackoutFull
    {
        get { return phase == Phase.Full; }
    }

    internal bool IsBusy
    {
        get { return phase != Phase.Idle; }
    }

    internal VillageCinematicSkip(LeonController player)
    {
        if (player != null)
        {
            if (player.TryGetComponent(out LeonInputBridge input))
            {
                skipAction = input.FindInventoryAction("Inventory");
            }
            view = player.GetComponent<NativeInteractionPromptView>();
        }
        wasPressed = ReadPressed();
    }

    internal void Tick(bool allowInput)
    {
        if (view == null)
        {
            return;
        }

        float now = Time.unscaledTime;
        float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0f, .1f);

        if (phase == Phase.Idle)
        {
            bool pressed = false;
            if (allowInput)
            {
                pressed = ReadPressed();
            }

            if (pressed && !wasPressed)
            {
                lastActivity = now;
            }
            wasPressed = pressed;

            if (pressed)
            {
                lastActivity = now;
                progress = Mathf.Clamp01(progress + dt / HoldDuration);
            }
            else if (progress > 0f)
            {
                progress = Mathf.Clamp01(progress - dt / HoldDuration);
                if (progress <= 0f)
                {
                    lastActivity = now;
                }
            }

            if (progress >= 1f)
            {
                view.PresentCinematicSkip(0f, 1f);
                phase = Phase.FadingIn;
                phaseStart = now;
                view.PresentCinematicBlackout(0f);
                return;
            }

            float promptAlpha = ComputePromptAlpha(now);
            view.PresentCinematicSkip(promptAlpha, progress);
            view.PresentCinematicBlackout(0f);
            return;
        }

        if (phase == Phase.FadingIn)
        {
            view.PresentCinematicSkip(0f, 1f);
            float t = Mathf.Clamp01((now - phaseStart) / BlackoutFadeDuration);
            view.PresentCinematicBlackout(t);
            if (t >= 1f)
            {
                phase = Phase.Full;
                phaseStart = now;
            }
            return;
        }

        if (phase == Phase.Full)
        {
            view.PresentCinematicSkip(0f, 1f);
            view.PresentCinematicBlackout(1f);
            return;
        }

        float fadeOutProgress = Mathf.Clamp01((now - phaseStart) / BlackoutFadeDuration);
        view.PresentCinematicBlackout(1f - fadeOutProgress);
        if (fadeOutProgress >= 1f)
        {
            Reset();
        }
    }

    internal void BeginFadeOut()
    {
        if (view == null)
        {
            phase = Phase.Idle;
            return;
        }

        phase = Phase.FadingOut;
        phaseStart = Time.unscaledTime;
        view.PresentCinematicSkip(0f, 0f);
        view.PresentCinematicBlackout(1f);
    }

    internal void Reset()
    {
        progress = 0f;
        lastActivity = float.NegativeInfinity;
        wasPressed = false;
        phase = Phase.Idle;
        phaseStart = 0f;
        if (view != null)
        {
            view.PresentCinematicSkip(0f, 0f);
            view.PresentCinematicBlackout(0f);
        }
    }

    private bool ReadPressed()
    {
        if (skipAction == null || !skipAction.enabled)
        {
            return false;
        }

        return skipAction.IsPressed();
    }

    private float ComputePromptAlpha(float now)
    {
        if (progress > 0f)
        {
            return 1f;
        }

        float idleElapsed = now - lastActivity;
        if (idleElapsed < 0f)
        {
            return 0f;
        }

        if (idleElapsed <= IdleHideDelay)
        {
            return 1f;
        }

        float fadeElapsed = idleElapsed - IdleHideDelay;
        if (fadeElapsed >= PromptFadeDuration)
        {
            return 0f;
        }

        return 1f - fadeElapsed / PromptFadeDuration;
    }
}
