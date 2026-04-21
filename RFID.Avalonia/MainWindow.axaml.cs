using Avalonia.Controls;
using Avalonia.Threading;
using RFID.Core;
using System;

namespace RFID.Avalonia;

public partial class MainWindow : Window
{
    private readonly RfidViewModel _viewModel;

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = new RfidViewModel();
        _viewModel.SetUiDispatcher(action => Dispatcher.UIThread.Post(action));
        if (OperatingSystem.IsLinux())
        {
            _viewModel.GpsPort = "/dev/ttyUSB0";
        }
        DataContext = _viewModel;
        Opened += (_, _) => _viewModel.Start();
        Closed += (_, _) => _viewModel.Stop();
    }
}
