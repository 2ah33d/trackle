using System.Windows;
using Trackle.Models;
using Trackle.Services;

namespace Trackle.Views;

public partial class SettingsWindow : Window
{
    private readonly SettingsService _settingsService;
    private readonly StartupService _startupService;

    public SettingsWindow(
        SettingsService settingsService,
        StartupService startupService,
        bool isPrecisionTouchpadAvailable)
    {
        InitializeComponent();

        _settingsService = settingsService;
        _startupService = startupService;

        var current = _settingsService.Current;
        ActivationModeCombo.SelectedIndex = (int)current.ActivationMode;
        TriggerModifierCombo.SelectedIndex = (int)current.TriggerModifier;
        HudPositionCombo.SelectedIndex = (int)current.HudPosition;
        CenterPadBehaviorCombo.SelectedIndex = (int)current.CenterPadBehavior;
        OpacitySlider.Value = current.Opacity;
        ScaleSlider.Value = current.Scale;
        StartWithWindowsCheckBox.IsChecked = _startupService.IsStartupEnabled();

        TouchpadStatusText.Text = isPrecisionTouchpadAvailable
            ? "Precision Touchpad detected — 1:1 absolute surface mapping is ready."
            : "No Precision Touchpad HID detected — automatically falls back to Universal Overlay Mode.";

        UpdateSliderLabels();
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

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        var updated = _settingsService.Current.Clone();
        updated.ActivationMode = (ActivationMode)Math.Max(0, ActivationModeCombo.SelectedIndex);
        updated.TriggerModifier = (TriggerModifier)Math.Max(0, TriggerModifierCombo.SelectedIndex);
        updated.HudPosition = (HudPosition)Math.Max(0, HudPositionCombo.SelectedIndex);
        updated.CenterPadBehavior = (CenterPadBehavior)Math.Max(0, CenterPadBehaviorCombo.SelectedIndex);
        updated.Opacity = OpacitySlider.Value;
        updated.Scale = ScaleSlider.Value;

        _settingsService.Save(updated);
        _startupService.SetStartupEnabled(StartWithWindowsCheckBox.IsChecked == true);

        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}

