using System.Windows;
using RFID.Core;

namespace RFID_EXE
{
    public partial class MainWindow : Window
    {
        private readonly RfidViewModel _viewModel;

        public MainWindow()
        {
            InitializeComponent();
            _viewModel = new RfidViewModel();
            _viewModel.SetUiDispatcher(action => Dispatcher.Invoke(action));
            DataContext = _viewModel;
            _viewModel.Start();
        }

        protected override void OnClosed(System.EventArgs e)
        {
            _viewModel.Stop();
            base.OnClosed(e);
        }
    }
}
