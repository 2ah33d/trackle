using System.Windows;
using Trackle.Models;
using Trackle.Services;

namespace Trackle.Views;

public partial class SettingsWindow : Window
{
    private readonly SettingsService _settingsService;
    private readonly StartupService _startupService;
    private readonly Action _previewHudCallback;

    public SettingsWindow(
        SettingsService settingsService,
        StartupService startupService,
        bool isPrecisionTouchpadAvailable,
        Action previewHudCallback)
    {
        InitializeComponent();

        _settingsService = settingsService;
        _startupService = startupService;
        _previewHudCallback = previewHudCallback;

        var current = _settingsService.Current;
        ActivationModeCombo.SelectedIndex = (int)current.ActivationMode;
        TriggerActionCombo.SelectedIndex = (int)current.TriggerAction;
        TriggerModifierCombo.SelectedIndex = (int)current.TriggerModifier;
        HudPositionCombo.SelectedIndex = (int)current.HudPosition;
        CenterPadBehaviorCombo.SelectedIndex = (int)current.CenterPadBehavior;
        OpacitySlider.Value = current.Opacity;
        ScaleSlider.Value = current.Scale;
        ShowGestureHintsCheckBox.IsChecked = current.ShowGestureHints;
        StartWithWindowsCheckBox.IsChecked = _startupService.IsStartupEnabled();

        TouchpadStatusText.Text = isPrecisionTouchpadAvailable
            ? "✓ Precision Touchpad detected — 1:1 physical trackpad surface mapping is active!"
            : "No Precision Touchpad HID detected — automatically falls back to Universal Cursor Mode.";

        UpdateSliderLabels();
    }

    private void PreviewButton_Click(object sender, RoutedEventArgs e)
    {
        ApplyCurrentFormToSettings();
        _previewHudCallback();
    }

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateSliderLabels();
    }

    private void ScaleSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateSliderLabels();
    }

    private void UpdateSliderLabels()
    {
        if (OpacityValueLabel != null)
        {
            OpacityValueLabel.Text = $"{Math.Round(OpacitySlider.Value * 100)}%";
        }

        if (ScaleValueLabel != null)
        {
            ScaleValueLabel.Text = $"{Math.Round(ScaleSlider.Value * 100)}%";
        }
    }

    private void ApplyCurrentFormToSettings()
    {
        var updated = _settingsService.Current.Clone();
        updated.ActivationMode = (ActivationMode)Math.Max(0, ActivationModeCombo.SelectedIndex);
        updated.TriggerAction = (Models.TriggerAction)Math.Max(0, TriggerActionCombo.SelectedIndex);
        updated.TriggerModifier = (TriggerModifier)Math.Max(0, TriggerModifierCombo.SelectedIndex);
        updated.HudPosition = (HudPosition)Math.Max(0, HudPositionCombo.SelectedIndex);
        updated.CenterPadBehavior = (CenterPadBehavior)Math.Max(0, CenterPadBehaviorCombo.SelectedIndex);
        updated.Opacity = OpacitySlider.Value;
        updated.Scale = ScaleSlider.Value;
        updated.ShowGestureHints = ShowGestureHintsCheckBox.IsChecked == true;

        _settingsService.Save(updated);
        _startupService.SetStartupEnabled(StartWithWindowsCheckBox.IsChecked == true);
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        ApplyCurrentFormToSettings();
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
