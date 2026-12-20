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
        private const int BaseMinWidth = 680;
        private const int BaseMinHeight = 560;

        private readonly SettingsViewModel _viewModel;
        private readonly SettingsView _settingsView;
        private readonly ElementHost _elementHost;
        private readonly Font _windowFont;
        private bool _minimumSizeScaled;

        public SettingsWindow(ProviderSettings settings, string existingApiKey)
            : this(settings, existingApiKey, (Func<LlmProviderKind, string, string>)null, true, false)
        {
        }

        public SettingsWindow(
            ProviderSettings settings,
            string existingApiKey,
            Func<LlmProviderKind, string> apiKeyLoader)
            : this(
                settings,
                existingApiKey,
                apiKeyLoader != null ? new Func<LlmProviderKind, string, string>((kind, _) => apiKeyLoader(kind)) : null,
                true,
                false)
        {
        }

        internal SettingsWindow(
            ProviderSettings settings,
            string existingApiKey,
            Func<LlmProviderKind, string, string> apiKeyLoader,
            bool useEndpointLoader,
            bool isCredentialPrompt = false)
        {
            _viewModel = new SettingsViewModel(settings, existingApiKey, apiKeyLoader, null, useEndpointLoader, isCredentialPrompt);
            _viewModel.CloseRequested += OnCloseRequested;
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;

            _windowFont = new Font("Segoe UI", 9F);

            SuspendLayout();

            Text = _viewModel.WindowTitle;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = false;
            MaximizeBox = true;
            ShowInTaskbar = false;
            ClientSize = new Size(780, 720);
            MinimumSize = new Size(BaseMinWidth, BaseMinHeight);
            Font = _windowFont;
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;

            _settingsView = new SettingsView
            {
                DataContext = _viewModel
            };

            _elementHost = new ElementHost
            {
                Dock = DockStyle.Fill,
                Child = _settingsView
            };

            Controls.Add(_elementHost);

            ResumeLayout(false);
            PerformLayout();
        }

        public ProviderSettings Settings => _viewModel.ResultSettings;

        public string ApiKey => _viewModel.ResultApiKey;

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            if (!_minimumSizeScaled)
            {
                var scaleX = CurrentAutoScaleDimensions.Width > 0f ? CurrentAutoScaleDimensions.Width / 96f : 1f;
                var scaleY = CurrentAutoScaleDimensions.Height > 0f ? CurrentAutoScaleDimensions.Height / 96f : 1f;
                var scaledMinWidth = (int)Math.Round(BaseMinWidth * scaleX);
                var scaledMinHeight = (int)Math.Round(BaseMinHeight * scaleY);
                MinimumSize = new Size(scaledMinWidth, scaledMinHeight);
                _minimumSizeScaled = true;
            }

            var workingArea = Screen.FromControl(this).WorkingArea;
            var clampedMinWidth = Math.Min(MinimumSize.Width, Math.Max(480, workingArea.Width - 48));
            var clampedMinHeight = Math.Min(MinimumSize.Height, Math.Max(400, workingArea.Height - 48));
            MinimumSize = new Size(clampedMinWidth, clampedMinHeight);

            var targetWidth = Math.Min(Width, Math.Max(MinimumSize.Width, workingArea.Width - 32));
            var targetHeight = Math.Min(Height, Math.Max(MinimumSize.Height, workingArea.Height - 32));
            if (targetWidth != Width || targetHeight != Height)
            {
                Size = new Size(targetWidth, targetHeight);
            }

            var maxLeft = workingArea.Right - Width;
            var maxTop = workingArea.Bottom - Height;
            var clampedLeft = Math.Max(workingArea.Left, Math.Min(Left, maxLeft));
            var clampedTop = Math.Max(workingArea.Top, Math.Min(Top, maxTop));
            if (clampedLeft != Left || clampedTop != Top)
            {
                Location = new Point(clampedLeft, clampedTop);
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                if (!_settingsView.ShouldDeferEscapeToFocusedControl())
                {
                    if (_viewModel.CancelCommand.CanExecute(null))
                    {
                        _viewModel.CancelCommand.Execute(null);
                    }

                    return true;
                }
            }
            else if (keyData == Keys.Enter)
            {
                if (!_settingsView.ShouldDeferEnterToFocusedControl())
                {
                    _settingsView.CommitFocusedControlBinding();
                    if (_viewModel.SaveCommand.CanExecute(null))
                    {
                        _viewModel.SaveCommand.Execute(null);
                    }

                    return true;
                }
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _viewModel.CancelPendingTest();
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _viewModel.CancelPendingTest();
                _viewModel.CloseRequested -= OnCloseRequested;
                _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
                _settingsView.DetachSystemEvents();
                _elementHost.Dispose();
                _windowFont?.Dispose();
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
