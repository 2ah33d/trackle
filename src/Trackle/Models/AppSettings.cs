namespace Trackle.Models;

public enum ActivationMode
{
    UniversalOverlay = 0,
    PrecisionTouchpad = 1
}

public enum TriggerModifier
{
    LeftAlt = 0,
    RightAlt = 1,
    AnyAlt = 2,
    AltCtrl = 3
}

public enum HudPosition
{
    NearCursor = 0,
    BottomCenter = 1,
    CenterOfScreen = 2
}

public enum CenterPadBehavior
{
    NeutralDeadZone = 0,
    HorizontalMediaSeek = 1
}

public sealed class AppSettings
{
    public ActivationMode ActivationMode { get; set; } = ActivationMode.UniversalOverlay;
    public TriggerModifier TriggerModifier { get; set; } = TriggerModifier.LeftAlt;
    public HudPosition HudPosition { get; set; } = HudPosition.NearCursor;
    public double Opacity { get; set; } = 0.96;
    public double Scale { get; set; } = 1.0;
    public CenterPadBehavior CenterPadBehavior { get; set; } = CenterPadBehavior.NeutralDeadZone;
    public bool IsEnabled { get; set; } = true;

    public AppSettings Clone() => new()
    {
        ActivationMode = ActivationMode,
        TriggerModifier = TriggerModifier,
        HudPosition = HudPosition,
        Opacity = Opacity,
        Scale = Scale,
        CenterPadBehavior = CenterPadBehavior,
        IsEnabled = IsEnabled
    };
}

