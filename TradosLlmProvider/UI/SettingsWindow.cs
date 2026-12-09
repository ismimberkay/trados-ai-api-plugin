using System;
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
            Text = "Trados LLM Provider - Ayarlar";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(780, 720);
            MinimumSize = new Size(760, 620);
            Font = new Font("Segoe UI", 9F);

            _viewModel = new SettingsViewModel(settings, existingApiKey, apiKeyLoader);
            _viewModel.CloseRequested += OnCloseRequested;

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
                _elementHost.Dispose();
            }

            base.Dispose(disposing);
        }

        private void OnCloseRequested(object sender, bool accepted)
        {
            DialogResult = accepted ? DialogResult.OK : DialogResult.Cancel;
            Close();
        }
    }
}
