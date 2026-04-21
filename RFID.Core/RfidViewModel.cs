using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO.Ports;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;

namespace RFID.Core
{
    public class RfidViewModel : INotifyPropertyChanged
    {
        private readonly SynchronizationContext? _uiContext;
        private Action<Action>? _uiDispatcher;
        private readonly Stopwatch _inventoryTimer = new Stopwatch();
        private CancellationTokenSource? _cts;
        private SerialPort? _gpsSerial;
        private bool _connectionActive;
        private bool _inventoryActive;
        private int _rowCounter;
        private readonly Dictionary<string, TagRow> _rowLookup = new Dictionary<string, TagRow>();

        private string _statusBarText = "未连接";
        private int _tagCount;
        private int _readCount;
        private string _lat = "N/A";
        private string _lon = "N/A";
        private string _epc = "未开始盘存";
        private string _rssi = "未开始盘存";

        private bool _settingsVisible;
        private string _settingQ = "0";
        private bool _settingSelectEnable;
        private string _settingStartAddress = "0";
        private string _settingFilterLength = "4";
        private string _settingFilterValue = "00FF";
        private string _settingPower = "3000";

        public RfidViewModel()
        {
            _uiContext = SynchronizationContext.Current;
            _uiDispatcher = null;

            ConnectCommand = new RelayCommand(_ => OnConnect(), _ => !_connectionActive);
            DisconnectCommand = new RelayCommand(_ => OnDisconnect(), _ => _connectionActive);
            StartInventoryCommand = new RelayCommand(_ => OnStartInventory(), _ => _connectionActive && !_inventoryActive);
            StopInventoryCommand = new RelayCommand(_ => OnStopInventory(), _ => _connectionActive && _inventoryActive);
            ToggleSettingsCommand = new RelayCommand(_ => ToggleSettings(), _ => _connectionActive);
            ApplySettingsCommand = new RelayCommand(_ => ApplySettings(), _ => _connectionActive);
            CancelSettingsCommand = new RelayCommand(_ => CancelSettings(), _ => _connectionActive);
            ClearDataCommand = new RelayCommand(_ => ClearData(), _ => _connectionActive);
        }

        public string GpsPort { get; set; } = "COM3";
        public int GpsBaudRate { get; set; } = 9600;
        public string RfidServerIp { get; set; } = "192.168.1.100";
        public int RfidServerPort { get; set; } = 8080;

        public ObservableCollection<TagRow> Rows { get; } = new ObservableCollection<TagRow>();

        public string StatusBarText { get => _statusBarText; set { _statusBarText = value; OnPropertyChanged(); } }
        public int TagCount { get => _tagCount; set { _tagCount = value; OnPropertyChanged(); } }
        public int ReadCount { get => _readCount; set { _readCount = value; OnPropertyChanged(); } }
        public int ElapsedMs => (int)_inventoryTimer.ElapsedMilliseconds;

        public string Lat { get => _lat; set { _lat = value; OnPropertyChanged(); } }
        public string Lon { get => _lon; set { _lon = value; OnPropertyChanged(); } }
        public string Epc { get => _epc; set { _epc = value; OnPropertyChanged(); } }
        public string Rssi { get => _rssi; set { _rssi = value; OnPropertyChanged(); } }

        public bool SettingsVisible { get => _settingsVisible; set { _settingsVisible = value; OnPropertyChanged(); } }
        public string SettingQ { get => _settingQ; set { _settingQ = value; OnPropertyChanged(); } }
        public bool SettingSelectEnable { get => _settingSelectEnable; set { _settingSelectEnable = value; OnPropertyChanged(); } }
        public string SettingStartAddress { get => _settingStartAddress; set { _settingStartAddress = value; OnPropertyChanged(); } }
        public string SettingFilterLength { get => _settingFilterLength; set { _settingFilterLength = value; OnPropertyChanged(); } }
        public string SettingFilterValue { get => _settingFilterValue; set { _settingFilterValue = value; OnPropertyChanged(); } }
        public string SettingPower { get => _settingPower; set { _settingPower = value; OnPropertyChanged(); } }

        public RelayCommand ConnectCommand { get; }
        public RelayCommand DisconnectCommand { get; }
        public RelayCommand StartInventoryCommand { get; }
        public RelayCommand StopInventoryCommand { get; }
        public RelayCommand ToggleSettingsCommand { get; }
        public RelayCommand ApplySettingsCommand { get; }
        public RelayCommand CancelSettingsCommand { get; }
        public RelayCommand ClearDataCommand { get; }

        public void Start()
        {
            _cts = new CancellationTokenSource();
            StartGpsLoop(_cts.Token);
            StartRfidLoop(_cts.Token);
        }

        public void SetUiDispatcher(Action<Action> dispatcher)
        {
            _uiDispatcher = dispatcher;
        }

        public void Stop()
        {
            _cts?.Cancel();
            if (_gpsSerial?.IsOpen == true)
            {
                _gpsSerial.Close();
            }
        }

        private void OnConnect()
        {
            _connectionActive = true;
            _inventoryActive = false;
            ClearUi();
            StatusBarText = "已连接";
            UpdateCommandStates();
        }

        private void OnDisconnect()
        {
            _connectionActive = false;
            _inventoryActive = false;
            SettingsVisible = false;
            ClearUi();
            StatusBarText = "未连接";
            UpdateCommandStates();
        }

        private void OnStartInventory()
        {
            if (!_connectionActive)
            {
                return;
            }
            _inventoryActive = true;
            _inventoryTimer.Restart();
            StatusBarText = "盘存中...";
            OnPropertyChanged(nameof(ElapsedMs));
            UpdateCommandStates();
        }

        private void OnStopInventory()
        {
            _inventoryActive = false;
            ClearUi();
            _inventoryTimer.Reset();
            StatusBarText = _connectionActive ? "已连接" : "未连接";
            OnPropertyChanged(nameof(ElapsedMs));
            UpdateCommandStates();
        }

        private void ToggleSettings()
        {
            SettingsVisible = !SettingsVisible;
        }

        private void ApplySettings()
        {
            if (int.TryParse(SettingPower, out var powerValue) && _powerCommands.TryGetValue(powerValue, out var command))
            {
                Task.Run(() =>
                {
                    var response = SendRequest(command);
                    var ok = response != null && IsPowerAck(response);
                    RunOnUi(() =>
                    {
                        StatusBarText = ok
                            ? $"功率写入成功: {powerValue}"
                            : $"功率写入失败或无响应: {powerValue}";
                    });
                });
            }
            else
            {
                StatusBarText = "无对应CRC，请提供信令样本";
            }
            SettingsVisible = false;
        }

        private void CancelSettings()
        {
            SettingsVisible = false;
        }

        private void ClearData()
        {
            Rows.Clear();
            _rowCounter = 0;
            _rowLookup.Clear();
            TagCount = 0;
            ReadCount = 0;
            StatusBarText = _connectionActive ? "已连接" : "未连接";
        }

        private void UpdateCommandStates()
        {
            ConnectCommand.RaiseCanExecuteChanged();
            DisconnectCommand.RaiseCanExecuteChanged();
            StartInventoryCommand.RaiseCanExecuteChanged();
            StopInventoryCommand.RaiseCanExecuteChanged();
            ToggleSettingsCommand.RaiseCanExecuteChanged();
            ApplySettingsCommand.RaiseCanExecuteChanged();
            CancelSettingsCommand.RaiseCanExecuteChanged();
            ClearDataCommand.RaiseCanExecuteChanged();
        }

        private void ClearUi()
        {
            Epc = "未开始盘存";
            Rssi = "未开始盘存";
            Lat = "N/A";
            Lon = "N/A";
            Rows.Clear();
            OnPropertyChanged(nameof(Rows));
            _rowCounter = 0;
            _rowLookup.Clear();
            TagCount = 0;
            ReadCount = 0;
            _inventoryTimer.Reset();
            OnPropertyChanged(nameof(ElapsedMs));
        }

        private void StartGpsLoop(CancellationToken token)
        {
            Task.Run(() =>
            {
                try
                {
                    _gpsSerial = new SerialPort(GpsPort, GpsBaudRate)
                    {
                        ReadTimeout = 500,
                        NewLine = "\n"
                    };
                    _gpsSerial.Open();
                }
                catch
                {
                    _gpsSerial = null;
                }

                while (!token.IsCancellationRequested)
                {
                    if (_gpsSerial != null && _gpsSerial.IsOpen)
                    {
                        try
                        {
                            var line = _gpsSerial.ReadLine();
                            if (line.StartsWith("$GNGGA", StringComparison.OrdinalIgnoreCase))
                            {
                                var parts = line.Split(',');
                                if (parts.Length > 5)
                                {
                                    var latValue = ConvertToDegrees(parts[2], parts[3]);
                                    var lonValue = ConvertToDegrees(parts[4], parts[5]);
                                    if (!string.IsNullOrWhiteSpace(latValue))
                                    {
                                        RunOnUi(() => Lat = latValue);
                                    }
                                    if (!string.IsNullOrWhiteSpace(lonValue))
                                    {
                                        RunOnUi(() => Lon = lonValue);
                                    }
                                }
                            }
                        }
                        catch
                        {
                            // Ignore read errors; keep trying.
                        }
                    }
                    Thread.Sleep(50);
                }
            }, token);
        }

        private void StartRfidLoop(CancellationToken token)
        {
            Task.Run(() =>
            {
                while (!token.IsCancellationRequested)
                {
                    if (_connectionActive && _inventoryActive)
                    {
                        SendRequest(_cmdInventoryOn);
                        var response = SendRequest(_cmdRead);
                        if (response != null)
                        {
                            var result = ParseRssiAndEpc(response);
                            if (!string.IsNullOrWhiteSpace(result.epc) && result.rssi.HasValue)
                            {
                                RunOnUi(() => UpdateUi(result.epc!, result.rssi.Value));
                            }
                        }
                        SendRequest(_cmdInventoryOff);
                        Thread.Sleep(80);
                        continue;
                    }

                    Thread.Sleep(200);
                }
            }, token);
        }

        private void UpdateUi(string epc, int rssi)
        {
            Epc = epc;
            Rssi = rssi.ToString();
            ReadCount += 1;
            OnPropertyChanged(nameof(ElapsedMs));

            var existing = FindRow(epc);
            if (existing != null)
            {
                existing.Count += 1;
                existing.RSSI = rssi;
                existing.Lon = Lon;
                existing.Lat = Lat;
                existing.Timestamp = DateTime.Now.ToString("HH:mm:ss");
            }
            else
            {
                _rowCounter += 1;
                var newRow = new TagRow
                {
                    Index = _rowCounter,
                    EPC = epc,
                    Count = 1,
                    RSSI = rssi,
                    Lon = Lon,
                    Lat = Lat,
                    Timestamp = DateTime.Now.ToString("HH:mm:ss")
                };
                Rows.Add(newRow);
                _rowLookup[epc] = newRow;
                OnPropertyChanged(nameof(Rows));
                TagCount = Rows.Count;
            }
        }

        private TagRow? FindRow(string epc)
        {
            if (_rowLookup.TryGetValue(epc, out var row))
            {
                return row;
            }
            return null;
        }

        private byte[]? SendRequest(byte[] command)
        {
            try
            {
                using var client = new TcpClient();
                var connectTask = client.ConnectAsync(RfidServerIp, RfidServerPort);
                if (!connectTask.Wait(TimeSpan.FromMilliseconds(1500)))
                {
                    return null;
                }
                using var stream = client.GetStream();
                stream.Write(command, 0, command.Length);
                var buffer = new byte[1024];
                var bytesRead = stream.Read(buffer, 0, buffer.Length);
                if (bytesRead <= 0)
                {
                    return null;
                }
                var result = new byte[bytesRead];
                Array.Copy(buffer, result, bytesRead);
                return result;
            }
            catch
            {
                return null;
            }
        }

        private static (string? epc, int? rssi) ParseRssiAndEpc(byte[] response)
        {
            if (response.Length < 28)
            {
                return (null, null);
            }
            var epc = BitConverter.ToString(response, 14, 12).Replace("-", string.Empty);
            var rssiHex = response[27];
            var rssi = -(256 - rssiHex);
            return (epc, rssi);
        }

        private static string ConvertToDegrees(string rawValue, string direction)
        {
            if (!double.TryParse(rawValue, out var value))
            {
                return string.Empty;
            }

            var degrees = Math.Floor(value / 100d);
            var minutes = value - (degrees * 100d);
            var decimalDegrees = degrees + (minutes / 60d);

            if (direction == "S" || direction == "W")
            {
                decimalDegrees = -decimalDegrees;
            }

            return decimalDegrees.ToString("F8");
        }

        private void RunOnUi(Action action)
        {
            if (_uiDispatcher != null)
            {
                _uiDispatcher(action);
                return;
            }

            if (_uiContext == null)
            {
                action();
                return;
            }

            _uiContext.Post(_ => action(), null);
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        private static readonly byte[] _powerCommandTemplate = new byte[] { 0xFF, 0x00, 0x0B, 0x1F, 0x12, 0x02, 0x01, 0x00, 0x06, 0x01, 0x01, 0x0B, 0xB8, 0x0B, 0xB8, 0x6E, 0xF7 };

        private static bool IsPowerAck(byte[] response)
        {
            return response.Length >= 8
                && response[0] == 0xFF
                && response[1] == 0x00
                && response[2] == 0x00
                && response[3] == 0x1F
                && response[4] == 0x00
                && response[5] == 0x00
                && response[6] == 0xF2
                && response[7] == 0xD2;
        }

        private static byte[] BuildPowerCommand(int powerValue, out bool verified)
        {
            if (_powerCommands.TryGetValue(powerValue, out var known))
            {
                verified = true;
                return known;
            }

            verified = false;
            var command = (byte[])_powerCommandTemplate.Clone();
            var high = (byte)((powerValue >> 8) & 0xFF);
            var low = (byte)(powerValue & 0xFF);
            command[11] = high;
            command[12] = low;
            command[13] = high;
            command[14] = low;
            return command;
        }

        private static readonly Dictionary<int, byte[]> _powerCommands = new Dictionary<int, byte[]>
        {
            { 1000, new byte[] { 0xFF, 0x00, 0x0B, 0x1F, 0x12, 0x02, 0x01, 0x00, 0x06, 0x01, 0x01, 0x03, 0xE8, 0x03, 0xE8, 0xB5, 0xFB } },
            { 1500, new byte[] { 0xFF, 0x00, 0x0B, 0x1F, 0x12, 0x02, 0x01, 0x00, 0x06, 0x01, 0x01, 0x05, 0xDC, 0x05, 0xDC, 0x6F, 0xBE } },
            { 2000, new byte[] { 0xFF, 0x00, 0x0B, 0x1F, 0x12, 0x02, 0x01, 0x00, 0x06, 0x01, 0x01, 0x07, 0xD0, 0x07, 0xD0, 0xCA, 0x5C } },
            { 2200, new byte[] { 0xFF, 0x00, 0x0B, 0x1F, 0x12, 0x02, 0x01, 0x00, 0x06, 0x01, 0x01, 0x08, 0x98, 0x08, 0x98, 0x1C, 0xE6 } },
            { 2500, new byte[] { 0xFF, 0x00, 0x0B, 0x1F, 0x12, 0x02, 0x01, 0x00, 0x06, 0x01, 0x01, 0x09, 0xC4, 0x09, 0xC4, 0xB5, 0xF2 } },
            { 3000, new byte[] { 0xFF, 0x00, 0x0B, 0x1F, 0x12, 0x02, 0x01, 0x00, 0x06, 0x01, 0x01, 0x0B, 0xB8, 0x0B, 0xB8, 0x6E, 0xF7 } },
            { 3300, new byte[] { 0xFF, 0x00, 0x0B, 0x1F, 0x12, 0x02, 0x01, 0x00, 0x06, 0x01, 0x01, 0x0C, 0xE4, 0x0C, 0xE4, 0x6B, 0x45 } }
        };

        private readonly byte[] _cmdInventoryOn = { 0xFF, 0x00, 0x0C, 0x09, 0x0D, 0x01, 0x0B, 0x00, 0x03, 0x01, 0x01, 0x01, 0x00, 0x00, 0x00, 0x64, 0xB2, 0x9E };
        private readonly byte[] _cmdRead = { 0xFF, 0x00, 0x00, 0x0A, 0xCC, 0x96 };
        private readonly byte[] _cmdInventoryOff = { 0x00, 0x00 };
    }

    public class TagRow : INotifyPropertyChanged
    {
        private int _count;
        private int _rssi;
        private string _lon = "N/A";
        private string _lat = "N/A";
        private string _timestamp = "";

        public int Index { get; set; }
        public string EPC { get; set; } = string.Empty;
        public int Count { get => _count; set { _count = value; OnPropertyChanged(); } }
        public int RSSI { get => _rssi; set { _rssi = value; OnPropertyChanged(); } }
        public string Lon { get => _lon; set { _lon = value; OnPropertyChanged(); } }
        public string Lat { get => _lat; set { _lat = value; OnPropertyChanged(); } }
        public string Timestamp { get => _timestamp; set { _timestamp = value; OnPropertyChanged(); } }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    public class RelayCommand : ICommand
    {
        private readonly Action<object?> _execute;
        private readonly Func<object?, bool>? _canExecute;

        public RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null)
        {
            _execute = execute;
            _canExecute = canExecute;
        }

        public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;

        public void Execute(object? parameter)
        {
            _execute(parameter);
        }

        public event EventHandler? CanExecuteChanged;

        public void RaiseCanExecuteChanged()
        {
            CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
