using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using NAudio.CoreAudioApi;

namespace AudioShare
{
    public partial class MainWindow : Window
    {
        private readonly AudioRoutingEngine _engine = new();
        private readonly DispatcherTimer _readoutTimer;
        private List<DeviceInfo>? _devices;

        public MainWindow()
        {
            InitializeComponent();

            // Crash recovery: if the app didn't exit cleanly last time the relay
            // device may still be muted.  Restore it before the UI is shown (ADR-0001).
            using var enumerator = new MMDeviceEnumerator();
            var recoveryMsg = MuteStatePersistence.TryRestore(enumerator);
            if (recoveryMsg != null)
            {
                // Defer so the window is visible when we show the message.
                Dispatcher.BeginInvoke(() =>
                {
                    TxtStatus.Text = recoveryMsg;
                    TxtStatus.Foreground = Brushes.Orange;
                });
            }

            _engine.ErrorOccurred += ex =>
            {
                TxtStatus.Text = "Status: error — " + ex.Message;
                TxtStatus.Foreground = Brushes.OrangeRed;
                ResetUi();
            };

            // Live buffer readouts every 250ms (spec §5)
            _readoutTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _readoutTimer.Tick += (_, _) =>
            {
                TxtBufA.Text = _engine.ChannelA != null
                    ? $"Buffer: {_engine.ChannelA.RingBuffer.BufferedMs} ms"
                    : "Buffer: —";
                TxtBufB.Text = _engine.ChannelB != null
                    ? $"Buffer: {_engine.ChannelB.RingBuffer.BufferedMs} ms"
                    : "Buffer: —";
            };
            _readoutTimer.Start();

            LoadDevices();
        }

        private void LoadDevices()
        {
            var devices = DeviceEnumeration.GetOutputDevices();
            _devices = devices;

            void Bind(ComboBox cmb)
            {
                cmb.ItemsSource = devices;
                cmb.DisplayMemberPath = "Name";
                cmb.SelectedValuePath = "Device";
            }
            Bind(CmbSource);
            Bind(CmbA);
            Bind(CmbB);

            // Source = Windows default. A/B must be different endpoints.
            // For Bluetooth headsets, the same physical device (A2DP + Hands-Free)
            // is also blocked because Windows force-switches profiles. Wired
            // endpoints that share a chip (Realtek speakers + headphone jack) are
            // allowed — they play simultaneously without any profile conflict.
            var defaultDevice = DeviceEnumeration.GetDefaultOutputDevice();
            var sourceInfo = defaultDevice != null
                ? devices.FirstOrDefault(d => d.Device.ID == defaultDevice.ID)
                : null;
            defaultDevice?.Dispose();

            CmbSource.SelectedItem = sourceInfo ?? devices.FirstOrDefault();
            var source = CmbSource.SelectedValue as MMDevice;

            CmbA.SelectedItem = devices.FirstOrDefault(d =>
                source == null ||
                (d.Device.ID != source.ID && !DeviceEnumeration.SamePhysicalDevice(d.Device, source)));

            var devA = CmbA.SelectedValue as MMDevice;

            // B is optional: with only two physical outputs there is nothing left
            // to pick, and the source device already plays the original audio.
            CmbB.SelectedItem = devices.FirstOrDefault(d =>
                (source == null ||
                 (d.Device.ID != source.ID && !DeviceEnumeration.SamePhysicalDevice(d.Device, source))) &&
                (devA == null ||
                 (d.Device.ID != devA.ID && !DeviceEnumeration.SamePhysicalDevice(d.Device, devA))));
        }

        private void BtnRefresh_Click(object sender, RoutedEventArgs e)
        {
            LoadDevices();
            TxtStatus.Text = "Status: device list refreshed";
            TxtStatus.Foreground = Brushes.LightGreen;
        }

        private void BtnToggle_Click(object sender, RoutedEventArgs e)
        {
            if (_engine.IsRunning)
            {
                _engine.Stop();
                ResetUi();
                return;
            }

            var source = CmbSource.SelectedValue as MMDevice;
            var devA = CmbA.SelectedValue as MMDevice;
            var devB = CmbB.SelectedValue as MMDevice; // optional

            if (source == null || devA == null)
            {
                TxtStatus.Text = "Status: pick a relay device and both earphones (A and B are required)";
                TxtStatus.Foreground = Brushes.Orange;
                return;
            }
            if (devB == null)
            {
                TxtStatus.Text = "Status: Earphone B is required — pick a second earphone for Device B";
                TxtStatus.Foreground = Brushes.Orange;
                return;
            }
            if (source.ID == devA.ID || (devB != null && source.ID == devB.ID))
            {
                TxtStatus.Text = "Status: Master Source cannot also be an output — that re-captures the app's own audio and causes the heartbeat/echo. Pick a different device for A/B.";
                TxtStatus.Foreground = Brushes.OrangeRed;
                return;
            }
            if (devB != null && devA.ID == devB.ID)
            {
                TxtStatus.Text = "Status: Device A and Device B must be different";
                TxtStatus.Foreground = Brushes.Orange;
                return;
            }
            if (DeviceEnumeration.SamePhysicalDevice(source, devA) ||
                (devB != null && DeviceEnumeration.SamePhysicalDevice(source, devB)))
            {
                TxtStatus.Text = "Status: Master Source and an output are Bluetooth endpoints of the same physical device (e.g. Headphones + Hands-Free). Windows switches between those endpoints — pick a separate source (virtual cable).";
                TxtStatus.Foreground = Brushes.OrangeRed;
                return;
            }
            if (devB != null && DeviceEnumeration.SamePhysicalDevice(devA, devB))
            {
                TxtStatus.Text = "Status: Device A and Device B are two endpoints of the same physical device (e.g. Bluetooth Headphones + Hands-Free). Windows switches between them — pick two different devices.";
                TxtStatus.Foreground = Brushes.OrangeRed;
                return;
            }

            try
            {
                _engine.Start(
                    source,
                    devA, (float)(SliderVolA.Value / 100.0), (int)SliderDelayA.Value,
                    devB, (float)(SliderVolB.Value / 100.0), (int)SliderDelayB.Value);

                // Delay sliders are baked into the ring buffer at start; grey them
                // out so the user knows they can't be changed while sharing.
                SliderDelayA.IsEnabled = false;
                SliderDelayB.IsEnabled = false;

                BtnToggle.Content = "■  Stop Audio Sharing";
                var outputs = devB != null
                    ? $"A:'{devA.FriendlyName}' + B:'{devB.FriendlyName}'"
                    : $"A:'{devA.FriendlyName}' (B: none)";
                TxtStatus.Text = $"Status: sharing via '{source.FriendlyName}' (muted) → {outputs}";
                TxtStatus.Foreground = Brushes.LightGreen;

                if (devB != null && DeviceEnumeration.IsBluetooth(devA) && DeviceEnumeration.IsBluetooth(devB))
                {
                    TxtStatus.Text += "  ⚠ both outputs are Bluetooth — some adapters can only stream to one at a time.";
                    TxtStatus.Foreground = Brushes.Orange;
                }
            }
            catch (Exception ex)
            {
                TxtStatus.Text = "Status: failed to start — " + ex.Message;
                TxtStatus.Foreground = Brushes.OrangeRed;
            }
        }

        private void SliderVolA_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TxtVolA != null) TxtVolA.Text = $"{e.NewValue:0}%";
            if (_engine.ChannelA != null) _engine.ChannelA.Volume.Volume = (float)(e.NewValue / 100.0);
        }

        private void SliderVolB_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TxtVolB != null) TxtVolB.Text = $"{e.NewValue:0}%";
            if (_engine.ChannelB != null) _engine.ChannelB.Volume.Volume = (float)(e.NewValue / 100.0);
        }

        private void SliderDelayA_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TxtDelayA != null) TxtDelayA.Text = $"{e.NewValue:0} ms";
        }

        private void SliderDelayB_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TxtDelayB != null) TxtDelayB.Text = $"{e.NewValue:0} ms";
        }

        private void ResetUi()
        {
            BtnToggle.Content = "▶  Start Audio Sharing";
            TxtStatus.Text = "Status: idle";
            TxtStatus.Foreground = Brushes.LightGreen;
            // Re-enable delay sliders so the user can adjust them before next start.
            SliderDelayA.IsEnabled = true;
            SliderDelayB.IsEnabled = true;
        }
    }
}
