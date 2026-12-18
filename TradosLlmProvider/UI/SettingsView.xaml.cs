using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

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
            SynchronizePasswordBox();
        }

        private void OnApiKeyPasswordChanged(object sender, RoutedEventArgs e)
        {
            if (_synchronizingApiKey || _viewModel == null)
            {
                return;
            }

            _viewModel.ApiKey = ApiKeyPasswordBox.Password;
        }

        private void OnImportGlossaryClick(object sender, RoutedEventArgs e)
        {
            if (_viewModel == null)
            {
                return;
            }

            var dialog = new OpenFileDialog
            {
                Filter = _viewModel.GlossaryFileFilter,
                CheckFileExists = true,
                Multiselect = false
            };

            if (dialog.ShowDialog() == true)
            {
                _viewModel.ImportGlossaryFromFile(dialog.FileName);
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
            Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri(
                    IsDarkTheme()
                        ? "/TradosLlmProvider;component/UI/Themes/ThemeDark.xaml"
                        : "/TradosLlmProvider;component/UI/Themes/ThemeLight.xaml",
                    UriKind.Relative)
            });
        }

        private static bool IsDarkTheme()
        {
            if (SystemParameters.HighContrast)
            {
                return true;
            }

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
