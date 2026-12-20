using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Microsoft.Win32;
using TradosLlmProvider.Clients;

namespace TradosLlmProvider.UI
{
    public partial class SettingsView : UserControl
    {
        private bool _synchronizingApiKey;
        private SettingsViewModel _viewModel;

        public SettingsView()
        {
            InitializeComponent();
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            DataContextChanged += OnDataContextChanged;
            ApplyTheme();
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (_viewModel != null)
            {
                _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            }

            _viewModel = e.NewValue as SettingsViewModel;
            if (_viewModel != null)
            {
                _viewModel.PropertyChanged += OnViewModelPropertyChanged;
                SynchronizePasswordBox();
            }
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            SystemParameters.StaticPropertyChanged -= OnSystemParametersPropertyChanged;
            SystemParameters.StaticPropertyChanged += OnSystemParametersPropertyChanged;
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            ApplyTheme();
            SynchronizePasswordBox();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            DetachSystemEvents();
        }

        internal void DetachSystemEvents()
        {
            SystemParameters.StaticPropertyChanged -= OnSystemParametersPropertyChanged;
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        }

        private void OnSystemParametersPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SystemParameters.HighContrast))
            {
                ApplyTheme();
            }
        }

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.General ||
                e.Category == UserPreferenceCategory.Color ||
                e.Category == UserPreferenceCategory.Accessibility ||
                e.Category == UserPreferenceCategory.VisualStyle)
            {
                Dispatcher.BeginInvoke(new Action(ApplyTheme));
            }
        }

        internal bool ShouldDeferEscapeToFocusedControl()
        {
            return ShouldDeferEscapeToFocusedControl(Keyboard.FocusedElement as DependencyObject);
        }

        internal static bool ShouldDeferEscapeToFocusedControl(DependencyObject focused)
        {
            return IsFocusedInOpenComboBox(focused);
        }

        internal bool ShouldDeferEnterToFocusedControl()
        {
            return ShouldDeferEnterToFocusedControl(Keyboard.FocusedElement as DependencyObject);
        }

        internal static bool ShouldDeferEnterToFocusedControl(DependencyObject focused)
        {
            if (focused == null)
            {
                return false;
            }

            if (focused is TextBox textBox && textBox.AcceptsReturn)
            {
                return true;
            }

            if (focused is Button)
            {
                return true;
            }

            if (focused is TabItem)
            {
                return true;
            }

            return IsFocusedInOpenComboBox(focused);
        }

        private static bool IsFocusedInOpenComboBox(DependencyObject focused)
        {
            if (focused == null)
            {
                return false;
            }

            if (FindAncestor<ComboBoxItem>(focused) != null)
            {
                return true;
            }

            var comboBox = FindAncestor<ComboBox>(focused);
            return comboBox != null && comboBox.IsDropDownOpen;
        }

        internal void CommitFocusedControlBinding()
        {
            var focused = Keyboard.FocusedElement as DependencyObject;
            if (focused is TextBox textBox)
            {
                BindingOperations.GetBindingExpression(textBox, TextBox.TextProperty)?.UpdateSource();
            }

            var comboBox = FindAncestor<ComboBox>(focused);
            if (comboBox != null)
            {
                BindingOperations.GetBindingExpression(comboBox, ComboBox.TextProperty)?.UpdateSource();
            }
        }

        private static T FindAncestor<T>(DependencyObject current) where T : DependencyObject
        {
            var visited = new HashSet<DependencyObject>();
            while (current != null && visited.Add(current))
            {
                if (current is T match)
                {
                    return match;
                }

                if (ItemsControl.ItemsControlFromItemContainer(current) is T owner)
                {
                    return owner;
                }

                if (current is Popup popup && popup.PlacementTarget is T placementTarget)
                {
                    return placementTarget;
                }

                DependencyObject next = null;
                if (current is Visual || current is Visual3D)
                {
                    next = VisualTreeHelper.GetParent(current);
                }

                if (next == null)
                {
                    next = LogicalTreeHelper.GetParent(current);
                }

                if (next == null && current is Popup fallbackPopup)
                {
                    next = fallbackPopup.PlacementTarget ?? fallbackPopup.TemplatedParent;
                }

                if (next == null && current is FrameworkElement element)
                {
                    next = element.TemplatedParent;
                }

                current = next;
            }

            return null;
        }

        private void OnApiKeyPasswordChanged(object sender, RoutedEventArgs e)
        {
            if (_synchronizingApiKey || _viewModel == null)
            {
                return;
            }

            _viewModel.ApiKey = ApiKeyPasswordBox.Password;
        }

        private async void OnImportGlossaryClick(object sender, RoutedEventArgs e)
        {
            if (_viewModel == null || _viewModel.IsBusy)
            {
                return;
            }

            try
            {
                using (var dialog = new System.Windows.Forms.OpenFileDialog
                {
                    Filter = _viewModel.GlossaryFileFilter,
                    CheckFileExists = true,
                    Multiselect = false
                })
                {
                    var hwndSource = PresentationSource.FromVisual(this) as System.Windows.Interop.HwndSource;
                    var ownerControl = hwndSource != null ? System.Windows.Forms.Control.FromChildHandle(hwndSource.Handle) : null;
                    var ownerForm = ownerControl?.FindForm();
                    var result = ownerForm != null ? dialog.ShowDialog(ownerForm) : dialog.ShowDialog();
                    if (result == System.Windows.Forms.DialogResult.OK)
                    {
                        await _viewModel.ImportGlossaryFromFileAsync(dialog.FileName);
                    }
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine(
                    "TradosLlmProvider SettingsView OnImportGlossaryClick failed: " +
                    ex.GetType().Name + ": " + ErrorSanitizer.Sanitize(ex.Message, _viewModel?.ApiKey));
            }
        }

        private void OnViewModelPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SettingsViewModel.ApiKey))
            {
                SynchronizePasswordBox();
            }
        }

        private void SynchronizePasswordBox()
        {
            if (_viewModel == null || ApiKeyPasswordBox == null ||
                string.Equals(ApiKeyPasswordBox.Password, _viewModel.ApiKey, StringComparison.Ordinal))
            {
                return;
            }

            _synchronizingApiKey = true;
            ApiKeyPasswordBox.Password = _viewModel.ApiKey ?? string.Empty;
            _synchronizingApiKey = false;
        }

        private void ApplyTheme()
        {
            Resources.MergedDictionaries.Clear();
            if (SystemParameters.HighContrast)
            {
                Resources.MergedDictionaries.Add(CreateHighContrastDictionary());
                return;
            }

            Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri(
                    IsDarkTheme()
                        ? "/TradosLlmProvider;component/UI/Themes/ThemeDark.xaml"
                        : "/TradosLlmProvider;component/UI/Themes/ThemeLight.xaml",
                    UriKind.Relative)
            });
        }

        private static ResourceDictionary CreateHighContrastDictionary()
        {
            var resources = new ResourceDictionary
            {
                ["WindowBackgroundBrush"] = SystemColors.WindowBrush,
                ["CardBackgroundBrush"] = SystemColors.WindowBrush,
                ["CardBorderBrush"] = SystemColors.WindowTextBrush,
                ["TextPrimaryBrush"] = SystemColors.WindowTextBrush,
                ["TextSecondaryBrush"] = SystemColors.WindowTextBrush,
                ["InputBackgroundBrush"] = SystemColors.WindowBrush,
                ["InputBorderBrush"] = SystemColors.WindowTextBrush,
                ["InputHoverBackgroundBrush"] = SystemColors.WindowBrush,
                ["PopupBackgroundBrush"] = SystemColors.WindowBrush,
                ["ItemHoverBackgroundBrush"] = SystemColors.HighlightBrush,
                ["ItemSelectedBackgroundBrush"] = SystemColors.HighlightBrush,
                ["AccentBrush"] = SystemColors.HighlightBrush,
                ["AccentHoverBrush"] = SystemColors.HighlightBrush,
                ["AccentForegroundBrush"] = SystemColors.HighlightTextBrush,
                ["AccentTextBrush"] = SystemColors.HotTrackBrush,
                ["ErrorBrush"] = SystemColors.HotTrackBrush,
                ["SuccessBackgroundBrush"] = SystemColors.WindowBrush,
                ["SuccessForegroundBrush"] = SystemColors.WindowTextBrush,
                ["SuccessBorderBrush"] = SystemColors.WindowTextBrush,
                ["FailureBackgroundBrush"] = SystemColors.WindowBrush,
                ["FailureForegroundBrush"] = SystemColors.WindowTextBrush,
                ["FailureBorderBrush"] = SystemColors.WindowTextBrush,
                ["NoticeBackgroundBrush"] = SystemColors.WindowBrush,
                ["NoticeForegroundBrush"] = SystemColors.WindowTextBrush,
                ["NoticeBorderBrush"] = SystemColors.WindowTextBrush,
                ["SecondaryButtonBackgroundBrush"] = SystemColors.ControlBrush,
                ["SecondaryButtonForegroundBrush"] = SystemColors.ControlTextBrush,
                ["SecondaryButtonBorderBrush"] = SystemColors.WindowTextBrush,
                ["TabStripBackgroundBrush"] = SystemColors.WindowBrush,
                ["TabSelectedBackgroundBrush"] = SystemColors.HighlightBrush,
                ["TabSelectedForegroundBrush"] = SystemColors.HighlightTextBrush,
                ["TabSelectedIndicatorBrush"] = SystemColors.HighlightTextBrush
            };
            return resources;
        }

        private static bool IsDarkTheme()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    var value = key?.GetValue("AppsUseLightTheme");
                    return value is int lightTheme && lightTheme == 0;
                }
            }
            catch
            {
                return false;
            }
        }
    }
}
