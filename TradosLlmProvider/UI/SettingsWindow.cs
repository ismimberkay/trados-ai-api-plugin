using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using TradosLlmProvider.Configuration;

namespace TradosLlmProvider.UI
{
    public sealed class SettingsWindow : Form
    {
        private readonly SettingsViewModel _viewModel;
        private readonly ElementHost _elementHost;

        public SettingsWindow(ProviderSettings settings, string existingApiKey)
            : this(settings, existingApiKey, null)
        {
        }

        public SettingsWindow(
            ProviderSettings settings,
            string existingApiKey,
            Func<LlmProviderKind, string> apiKeyLoader)
        {
            _viewModel = new SettingsViewModel(settings, existingApiKey, apiKeyLoader);
            _viewModel.CloseRequested += OnCloseRequested;
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;

            Text = _viewModel.WindowTitle;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(780, 720);
            MinimumSize = new Size(760, 620);
            Font = new Font("Segoe UI", 9F);

            _elementHost = new ElementHost
            {
                Dock = DockStyle.Fill,
                Child = new SettingsView
                {
                    DataContext = _viewModel
                }
            };

            Controls.Add(_elementHost);
        }

        public ProviderSettings Settings => _viewModel.ResultSettings;

        public string ApiKey => _viewModel.ResultApiKey;

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _viewModel.CloseRequested -= OnCloseRequested;
                _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
                _elementHost.Dispose();
            }

            base.Dispose(disposing);
        }

        private void OnViewModelPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(SettingsViewModel.WindowTitle))
            {
                Text = _viewModel.WindowTitle;
            }
        }

        private void OnCloseRequested(object sender, bool accepted)
        {
            DialogResult = accepted ? DialogResult.OK : DialogResult.Cancel;
            Close();
        }
    }
}
