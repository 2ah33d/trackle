namespace Trackle.Models;

public enum ActivationMode
{
    PrecisionTouchpad = 0,
    UniversalOverlay = 1
}

public enum TriggerAction
{
    HoldAltOnly = 0,
    AltPlusLeftClick = 1
}

public enum TriggerModifier
{
    AnyAlt = 0,
    LeftAlt = 1,
    RightAlt = 2,
    AltCtrl = 3
}

public enum HudPosition
{
    BottomCenter = 0,
    CenterOfScreen = 1,
    NearCursor = 2
}

public enum CenterPadBehavior
{
    HorizontalMediaSeek = 0,
    NeutralDeadZone = 1
}

public sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 2;
    public ActivationMode ActivationMode { get; set; } = ActivationMode.PrecisionTouchpad;
    public TriggerAction TriggerAction { get; set; } = TriggerAction.HoldAltOnly;
    public TriggerModifier TriggerModifier { get; set; } = TriggerModifier.AnyAlt;
    public HudPosition HudPosition { get; set; } = HudPosition.BottomCenter;
    public double Opacity { get; set; } = 0.94;
    public double Scale { get; set; } = 1.05;
    public CenterPadBehavior CenterPadBehavior { get; set; } = CenterPadBehavior.HorizontalMediaSeek;
    public bool ShowGestureHints { get; set; } = true;
    public bool IsEnabled { get; set; } = true;

    public AppSettings Clone() => new()
    {
        SchemaVersion = SchemaVersion,
        ActivationMode = ActivationMode,
        TriggerAction = TriggerAction,
        TriggerModifier = TriggerModifier,
        HudPosition = HudPosition,
        Opacity = Opacity,
        Scale = Scale,
        CenterPadBehavior = CenterPadBehavior,
        ShowGestureHints = ShowGestureHints,
        IsEnabled = IsEnabled
    };
}
